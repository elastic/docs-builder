// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Uploading;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;
using SharpYaml;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// Service implementing the <c>changelog validate-entries</c> gate.
/// Validates changelog entry files that a PR added or modified: schema, config membership, PR existence, hygiene.
/// </summary>
public class ChangelogEntryValidationService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	IGitHubPrService gitHubPrService,
	IRunnerTempFileSystem fileSystem,
	IEnvironmentVariables? env = null,
	CdnChangelogFetcher? releaseStatusFetcher = null
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogEntryValidationService>();
	private readonly ChangelogConfigurationLoader _configLoader = new(logFactory, configurationContext, fileSystem);
	private readonly GithubDecisionMetadataWriter _metadataWriter = new(logFactory, fileSystem);
	private readonly PublishedBundleGuard _bundleGuard = new(releaseStatusFetcher, logFactory.CreateLogger<PublishedBundleGuard>());
	private readonly ChangelogAmendValidator _amendValidator = new(
		releaseStatusFetcher,
		logFactory.CreateLogger<ChangelogAmendValidator>()
	);

	/// <summary>
	/// Validates changelog entry files touched by the PR.
	/// Returns true when all entry-level checks pass (warnings do not block).
	/// </summary>
	public async Task<bool> ValidateEntries(IDiagnosticsCollector collector, ValidateEntriesArguments input, Cancel ctx)
	{
		// A missing file loads the defaults; Unreadable means the configuration is invalid and its errors are already reported.
		if (
			await _configLoader.LoadChangelogConfiguration(collector, input.ConfigFile, ctx) is not Loaded<ChangelogConfiguration>
			{
				Value: var config
			}
		)
			return false;

		var changelogDir = config.Bundle?.Directory ?? "docs/changelog";
		var defaultBranch = config.Bundle?.Branch ?? "main";

		// ── Onboarding pre-flight ──────────────────────────────────────────────────────────────
		// Fail fast when the repository is not registered in products.yml — file discovery is
		// pointless if the pipeline cannot run regardless of what the PR contains.
		var matchedProducts = configurationContext.Catalog.Products.GetProductsByRepositoryName(input.Repo);
		if (matchedProducts.Count == 0)
		{
			collector.EmitError(
				string.Empty,
				$"Repository '{input.Repo}' is not registered in products.yml. " +
					"Add a product entry to config/products.yml in elastic/docs-builder before running this check."
			);
			await WriteMetadataAsync(collector, input, "onboarding-required", null, defaultBranch, ctx, ValidationGate.Onboarding);
			return false;
		}

		if (matchedProducts.All(p => !p.Features.ParticipatesInReleaseNotes))
		{
			collector.EmitError(
				string.Empty,
				$"Repository '{input.Repo}' is registered in products.yml but all matching products have release notes disabled. " +
					"Set 'features.release-notes: on-release' on at least one product to enable the changelog pipeline."
			);
			await WriteMetadataAsync(collector, input, "onboarding-required", null, defaultBranch, ctx, ValidationGate.Onboarding);
			return false;
		}

		// ── Resolve label-derived type ─────────────────────────────────────────────────────────
		ChangelogEntryType? labelDerivedType = null;
		if (config.LabelToType is { Count: > 0 })
		{
			var matchingLabels = (input.PrLabels ?? []).Where(l => config.LabelToType.ContainsKey(l)).ToList();
			if (matchingLabels.Count == 1 && config.LabelToType.TryGetValue(matchingLabels[0], out var typeStr))
			{
				if (ChangelogEntryTypeExtensions.TryParse(typeStr, out var t, ignoreCase: true, allowMatchingMetadataAttribute: true))
					labelDerivedType = t;
			}
		}

		// ── Discover files ─────────────────────────────────────────────────────────────────────
		IReadOnlyList<string> changedFiles;
		if (input.Files is { Length: > 0 })
		{
			changedFiles = input.Files;
		}
		else
		{
			var fetchedFiles = await gitHubPrService.FetchChangedFilesAsync(input.Owner, input.Repo, input.PrNumber, ctx);
			if (fetchedFiles is null)
			{
				collector.EmitError(
					string.Empty,
					$"Failed to fetch changed files for PR #{input.PrNumber} from GitHub API. Cannot validate changelog entries."
				);
				return false;
			}
			changedFiles = [.. fetchedFiles];
		}

		var discovered = ClassifyFiles(changedFiles, changelogDir, BundleScanDirectories(config));

		var filesToValidate = discovered.EntriesAndNotes;
		var amendFiles = discovered.Amends;
		var bundleFiles = discovered.Bundles;

		if (filesToValidate.Count == 0 && amendFiles.Count == 0 && bundleFiles.Count == 0)
		{
			_logger.LogInformation("No changelog entry files to validate for PR #{PrNumber}", input.PrNumber);
			// Explicit empty summaries: a later revision that removes the last note or amend must not keep the old summary.
			await WriteMetadataAsync(collector, input, "ok", null, defaultBranch, ctx, summaries: FileSummaries.None);
			return true;
		}

		_logger.LogInformation(
			"Validating {Count} changelog entry or note file(s) and {AmendCount} amend file(s) for PR #{PrNumber}",
			filesToValidate.Count,
			amendFiles.Count,
			input.PrNumber
		);

		// ── Known products ────────────────────────────────────────────────────────────────────
		IReadOnlySet<string>? knownProducts = null;
		var availableProducts = configurationContext.Catalog.Products.Products;
		if (availableProducts is { Count: > 0 })
			knownProducts = new HashSet<string>(availableProducts.Keys.Select(k => k.Replace('_', '-')), StringComparer.OrdinalIgnoreCase);

		// ── Parse files, validate filenames, run field-level rules ───────────────────────────
		var allFindings = new List<EntryFileFinding>();
		var entriesByFile = new Dictionary<string, ChangelogEntryDto?>(StringComparer.OrdinalIgnoreCase);
		var filenamePrNumbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var relPath in filesToValidate)
		{
			// Filename validation (must be <digits>[-<name>].yaml). A note is not tied to a PR, so it has no such rule.
			var isNote = IsNoteFile(relPath);
			if (!isNote)
			{
				allFindings.AddRange(ChangelogEntryValidator.ValidateFilename(relPath));
				if (ChangelogFileName.TryReadPrNumber(relPath, out var fnPrNum))
					filenamePrNumbers[relPath] = fnPrNum;
			}

			var fullPath = fileSystem.Path.GetFullPath(relPath);
			if (!fileSystem.File.Exists(fullPath))
			{
				// File is listed in the PR diff but not present on disk (deleted? wrong cwd?).
				_logger.LogWarning("Changelog file {Path} listed in PR diff but not found on disk; skipping", relPath);
				continue;
			}

			var rawYaml = await fileSystem.File.ReadAllTextAsync(fullPath, ctx);
			ChangelogEntryDto? dto = null;
			try
			{
				var normalized = ReleaseNotesSerialization.NormalizeYaml(rawYaml);
				dto = SharpYaml.YamlSerializer.Deserialize<ChangelogEntryDto>(
					normalized,
					ReleaseNotesSerialization.GetEntryDeserializerOptions(relPath)
				);
				if (dto is not null)
				{
					var fnNum = filenamePrNumbers.TryGetValue(relPath, out var n) ? n : (int?)null;
					var findings = ChangelogEntryValidator.Validate(relPath, dto, config, labelDerivedType, knownProducts, fnNum, isNote);
					allFindings.AddRange(findings);
				}
			}
			catch (YamlException ex)
			{
				allFindings.Add(new EntryFileFinding(relPath, FindingSeverity.Error, $"YAML parse error: {ex.Message}"));
			}

			entriesByFile[relPath] = dto;
		}

		// ── Notes: where each one lands ────────────────────────────────────────────────────────
		var noteSummaries = await SummarizeNotesAsync(entriesByFile, ctx);

		// ── Amends: shape, published parent, immutability ─────────────────────────────────────
		var amendSummaries = new List<AmendSummary>();
		var prAmends = new List<PrAmend>();
		foreach (var amendPath in amendFiles)
		{
			var amendFullPath = fileSystem.Path.GetFullPath(amendPath);
			if (!fileSystem.File.Exists(amendFullPath))
			{
				_logger.LogWarning("Amend file {Path} listed in PR diff but not found on disk; skipping", amendPath);
				continue;
			}

			prAmends.Add(new PrAmend(amendPath, await fileSystem.File.ReadAllTextAsync(amendFullPath, ctx)));
		}

		// Each amend sees the others of the PR: a lower-numbered one counts as part of the bundle for its exclusions.
		foreach (var prAmend in prAmends)
		{
			var amendResult = await _amendValidator.ValidateAsync(
				prAmend.Path,
				prAmend.Content,
				[.. prAmends.Where(other => other != prAmend)],
				ctx
			);
			allFindings.AddRange(amendResult.Findings);
			if (amendResult.Summary is not null)
				amendSummaries.Add(amendResult.Summary);
		}

		// ── One entry file per pull request ───────────────────────────────────────────────────
		allFindings.AddRange(
			new ChangelogFileSet(EntryPathsInDirectory(changelogDir, filesToValidate))
				.Check(changelogDir)
				.Findings
				.Select(f => new EntryFileFinding(string.Empty, FindingSeverity.Error, f.Message))
		);

		// ── Bundles: a published bundle never changes ──────────────────────────────────────────
		foreach (var bundlePath in bundleFiles)
		{
			var bundleFullPath = fileSystem.Path.GetFullPath(bundlePath);
			if (fileSystem.File.Exists(bundleFullPath))
				allFindings.AddRange(
					await _bundleGuard.ValidateAsync(bundlePath, await fileSystem.File.ReadAllTextAsync(bundleFullPath, ctx), ctx)
				);
		}

		// ── Cross-repo PR existence check ────────────────────────────────────────────────────
		// For each filename PR number, derive candidate repos from the entry's products field.
		// Falls back to the submitting repo when products carry no Repository link.
		var fileCheckRepos = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
		foreach (var (relPath, _) in filenamePrNumbers)
		{
			var candidateRepos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (entriesByFile.TryGetValue(relPath, out var dto) && dto?.Products is { Count: > 0 })
			{
				foreach (var ep in dto.Products)
				{
					if (string.IsNullOrWhiteSpace(ep.Product))
						continue;
					var productId = ep.Product.Replace('_', '-').ToLowerInvariant();
					if (availableProducts.TryGetValue(productId, out var product) && !string.IsNullOrWhiteSpace(product.Repository))
					{
						// Repository values are bare names (e.g. "elasticsearch") — qualify with owner.
						var repoRef = product.Repository.Contains('/') ? product.Repository : $"{input.Owner}/{product.Repository}";
						_ = candidateRepos.Add(repoRef);
					}
				}
			}
			if (candidateRepos.Count == 0)
				_ = candidateRepos.Add($"{input.Owner}/{input.Repo}");
			fileCheckRepos[relPath] = candidateRepos;
		}

		// Group PR numbers by repo for batched API calls.
		var repoToNumbers = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
		foreach (var (relPath, repos) in fileCheckRepos)
		{
			if (!filenamePrNumbers.TryGetValue(relPath, out var prNum))
				continue;
			foreach (var repo in repos)
			{
				if (!repoToNumbers.TryGetValue(repo, out var nums))
					repoToNumbers[repo] = nums = [];
				_ = nums.Add(prNum);
			}
		}

		var repoExistenceResults = new Dictionary<string, IReadOnlyDictionary<int, bool>>(StringComparer.OrdinalIgnoreCase);
		foreach (var (ownerRepo, numbers) in repoToNumbers)
		{
			var slash = ownerRepo.IndexOf('/');
			repoExistenceResults[ownerRepo] = await gitHubPrService.CheckPullRequestsExistAsync(
				slash < 0 ? input.Owner : ownerRepo[..slash],
				slash < 0 ? ownerRepo : ownerRepo[(slash + 1)..],
				[.. numbers],
				ctx
			);
		}

		// Emit an error only when every candidate repo definitively reports the PR absent.
		foreach (var (relPath, prNum) in filenamePrNumbers)
		{
			if (!fileCheckRepos.TryGetValue(relPath, out var candidateRepos))
				continue;

			var allDefinitivelyMissing = true;
			var anyChecked = false;
			foreach (var ownerRepo in candidateRepos)
			{
				if (!repoExistenceResults.TryGetValue(ownerRepo, out var repoResults))
					continue;
				if (!repoResults.TryGetValue(prNum, out var exists))
				{
					// Inconclusive: the API did not return a definitive answer for this PR.
					_logger.LogWarning("PR #{PrNum} existence in {Repo} is inconclusive — skipping error", prNum, ownerRepo);
					allDefinitivelyMissing = false;
					continue;
				}
				anyChecked = true;
				if (exists)
				{
					allDefinitivelyMissing = false;
					break;
				}
			}

			if (anyChecked && allDefinitivelyMissing)
			{
				var repos = string.Join(", ", candidateRepos);
				allFindings.Add(new EntryFileFinding(relPath, FindingSeverity.Error, $"PR #{prNum} does not exist in {repos}"));
			}
		}

		// ── Notes and amends: the PR itself should get no entry of its own ──────────────────
		if (SkipLabelsForNotesOnly(changedFiles, discovered, config) is { } skipLabels)
		{
			var problem = await SkipLabelProblemAsync(input, skipLabels, changelogDir, ctx);
			if (problem is not null)
				allFindings.Add(new EntryFileFinding(string.Empty, FindingSeverity.Error, problem));
		}

		// ── Write metadata and return ─────────────────────────────────────────────────────────
		var hasErrors = allFindings.Any(f => f.Severity == FindingSeverity.Error);

		if (hasErrors)
		{
			foreach (var finding in allFindings.Where(f => f.Severity == FindingSeverity.Error))
				collector.EmitError(finding.File, finding.Message);
			foreach (var finding in allFindings.Where(f => f.Severity == FindingSeverity.Warning))
				collector.EmitWarning(finding.File, finding.Message);
		}
		else
		{
			foreach (var finding in allFindings.Where(f => f.Severity == FindingSeverity.Warning))
				collector.EmitWarning(finding.File, finding.Message);
		}

		var entryFindings = allFindings.Count > 0 ? allFindings : null;
		await WriteMetadataAsync(
			collector,
			input,
			hasErrors ? "entries-invalid" : "ok",
			entryFindings,
			defaultBranch,
			ctx,
			summaries: new FileSummaries(noteSummaries, amendSummaries)
		);

		return !hasErrors;
	}

	/// <summary>Filters a list of file paths to changelog entry and note files in the changelog dir (top level only).</summary>
	private static IReadOnlyList<string> FilterChangelogFiles(IEnumerable<string> files, string changelogDir)
	{
		var normalizedDir = changelogDir.TrimEnd('/');
		return files.Where(f =>
		{
			var trimmed = f.TrimStart('/');
			// Must be directly in the changelog dir, not a subdirectory
			if (!trimmed.StartsWith(normalizedDir + "/", StringComparison.OrdinalIgnoreCase))
				return false;
			var remainder = trimmed[(normalizedDir.Length + 1)..];
			// Top-level only — no subdirectories
			if (remainder.Contains('/'))
				return false;
			// Must be yaml
			if (
				!remainder.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
				&& !remainder.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
			)
				return false;
			return true;
		}).ToList();
	}

	/// <summary>
	/// The skip labels that a PR needs when its changed files are only notes and numbered amends (at least one, and no other file).
	/// Its notes and amends change the release notes, but the PR itself should not also get an entry of its own. Null when the PR is not of that kind, or when no skip label is configured, because
	/// the rule cannot be met then. The files are validated whatever the labels are; the rule only asks for the label.
	/// </summary>
	private static string[]? SkipLabelsForNotesOnly(
		IReadOnlyList<string> changedFiles,
		DiscoveredFiles discovered,
		ChangelogConfiguration config
	)
	{
		var notes = discovered.EntriesAndNotes.Count(IsNoteFile);
		var amends = discovered.Amends.Count(IsNumberedAmend);
		var onlyNotesAndAmends = notes + amends > 0 && changedFiles.Count == notes + amends && discovered.EntriesAndNotes.Count == notes;
		if (!onlyNotesAndAmends)
			return null;

		var skipLabels = ChangelogPrEvaluationService.CollectExcludeLabels(config.Rules?.Create)?.Split(
			',',
			StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
		);
		return skipLabels is { Length: > 0 } ? skipLabels : null;
	}

	/// <summary>
	/// What is wrong with a notes-only PR, or null when nothing is: the PR also touches another file, it carries a skip label, or the rule
	/// does not apply. Two things that the file list does not show are read from GitHub, and only here: the removed files, which the list of
	/// changed files leaves out, and the labels, when they were not supplied. The removed files come first, because a PR that removes
	/// another file is outside the rule whatever its labels are. A removed note or numbered amend is still a note or an amend; it is
	/// recognised by its name, since the folder of a removed amend may be gone from the checkout. When GitHub cannot answer, the check is
	/// reported as not done, never as passed.
	/// </summary>
	private async Task<string?> SkipLabelProblemAsync(
		ValidateEntriesArguments input,
		string[] skipLabels,
		string changelogDirectory,
		Cancel ctx
	)
	{
		// An explicit file list is the whole PR as the caller sees it; from GitHub, the removed files are part of the PR too.
		if (input.Files is not { Length: > 0 })
		{
			var removed = await gitHubPrService.FetchRemovedFilesAsync(input.Owner, input.Repo, input.PrNumber, ctx);
			if (removed is null)
			{
				_logger.LogWarning("Could not read the removed files of PR #{PrNumber}", input.PrNumber);
				return "Couldn't read the removed files of this PR from GitHub, so the skip label wasn't checked. Try again in a few minutes.";
			}

			var removedNotesAndAmends = removed.Count(
				path => IsNumberedAmend(path) || (IsNoteFile(path) && FilterChangelogFiles([path], changelogDirectory).Count == 1)
			);
			if (removed.Count != removedNotesAndAmends)
				return null;
		}

		var labels = input.PrLabels;
		if (labels is null)
		{
			var info = await gitHubPrService.FetchPrInfoAsync(
				input.PrNumber.ToString(CultureInfo.InvariantCulture),
				input.Owner,
				input.Repo,
				ctx
			);
			if (info is null)
			{
				_logger.LogWarning("Could not read the labels of PR #{PrNumber}", input.PrNumber);
				return "Couldn't read the labels of this PR from GitHub, so the skip label wasn't checked. Pass --pr-labels with the labels of the PR, or try again.";
			}

			labels = [.. info.Labels];
		}

		return labels.Any(label => skipLabels.Contains(label, StringComparer.OrdinalIgnoreCase))
			? null
			: $"This PR only adds notes or amends. To keep it out of the release notes as a change of its own, add one of these labels: {string.Join(", ", skipLabels.Select(label => $"`{label}`"))}.";
	}

	private static bool IsNumberedAmend(string path) => BundleAmendMerger.GetAmendFileNumber(path) > 0;

	/// <summary>The files this PR changes plus the files already in the changelog directory, so a new file is checked against the ones that are there.</summary>
	private IReadOnlyList<string> EntryPathsInDirectory(string changelogDir, IReadOnlyList<string> changed)
	{
		var directory = fileSystem.Path.GetFullPath(changelogDir);
		if (!fileSystem.Directory.Exists(directory))
			return changed;

		var onDisk = fileSystem
			.Directory
			.GetFiles(directory)
			.Where(ChangelogFileName.HasYamlExtensionOn)
			.Select(file => $"{changelogDir.TrimEnd('/')}/{fileSystem.Path.GetFileName(file)}");
		return [.. changed.Concat(onDisk).Distinct(StringComparer.OrdinalIgnoreCase)];
	}

	private static bool IsNoteFile(string relPath) => ChangelogFileName.Parse(Path.GetFileName(relPath)) is NoteFile;

	private IReadOnlyList<string> BundleScanDirectories(ChangelogConfiguration config) =>
		ChangelogUploadService.CollectBundleScanDirectories(null, config, fileSystem);

	private readonly record struct DiscoveredFiles(
		IReadOnlyList<string> EntriesAndNotes,
		IReadOnlyList<string> Amends,
		IReadOnlyList<string> Bundles
	);

	/// <summary>
	/// Splits the changed files into mutually exclusive groups: amend files that sit directly in a bundle directory, and the entry and
	/// note files in the changelog directory. A file is an amend when its name is amend-shaped (see <see cref="IsAmendShaped"/>), so
	/// that a malformed suffix such as <c>.amend-one</c> reaches the amend validator and is reported instead of dropped. An amend never
	/// goes through the entry rules, even when the bundle and changelog directories are the same. The <c>.amend-notes</c> sidecar is kept
	/// so that it is reported: only the scrubber may write it.
	/// </summary>
	private static DiscoveredFiles ClassifyFiles(IEnumerable<string> files, string changelogDir, IReadOnlyList<string> scanDirectories)
	{
		var bundleDirectories = scanDirectories.Select(NormalizeDirectory).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var amends = new List<string>();
		var bundles = new List<string>();
		var others = new List<string>();
		foreach (var file in files.Select(f => f.TrimStart('/')))
		{
			if (
				IsAmendShaped(file, changelogDir)
				&& bundleDirectories.Contains(NormalizeDirectory(Path.GetDirectoryName(file) ?? string.Empty))
			)
				amends.Add(file);
			else if (IsBundleInBundleDirectory(file, changelogDir, bundleDirectories))
				bundles.Add(file);
			else
				others.Add(file);
		}

		return new DiscoveredFiles(FilterChangelogFiles(others, changelogDir), amends, bundles);
	}

	/// <summary>A YAML file directly in a bundle directory that is not an amend, and not in the changelog directory: a bundle, as far as the name says.</summary>
	private static bool IsBundleInBundleDirectory(string file, string changelogDir, HashSet<string> bundleDirectories)
	{
		var directory = NormalizeDirectory(Path.GetDirectoryName(file) ?? string.Empty);
		return ChangelogFileName.HasYamlExtensionOn(file)
			&& BundleFileName.Parse(file) is BundleFile
			&& bundleDirectories.Contains(directory)
			&& !directory.Equals(NormalizeDirectory(changelogDir), StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Whether a file name is an amend: a well-formed <c>.amend-{N}</c> or <c>.amend-notes</c> sidecar, or a name with a malformed amend
	/// suffix such as <c>.amend-one</c>, which the amend validator then reports. In the changelog directory itself, a name that already
	/// follows the entry convention (<c>{PR number}[-{name}]</c>, for example <c>42-fix.amend-api.yaml</c>) or the note convention
	/// (<c>note-*</c>) stays an entry or a note, because it is a valid name for one. Elsewhere those conventions mean nothing: a bundle
	/// file such as <c>docs/releases/serverless/2026-07-07.amend-one.yaml</c> starts with a date that parses as a PR number.
	/// </summary>
	private static bool IsAmendShaped(string path, string changelogDir)
	{
		var name = Path.GetFileName(path);
		if (BundleAmendMerger.IsAmendFile(name))
			return true;

		if (!name.Contains(".amend-", StringComparison.OrdinalIgnoreCase))
			return false;

		if (!name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
			return false;

		var inChangelogDirectory = NormalizeDirectory(Path.GetDirectoryName(path) ?? string.Empty).Equals(
			NormalizeDirectory(changelogDir),
			StringComparison.OrdinalIgnoreCase
		);
		return !inChangelogDirectory || ChangelogFileName.Parse(name) is OtherFile;
	}

	/// <summary>
	/// One spelling for a directory: separators are <c>/</c>, and <c>.</c> segments and the ends are dropped. The configured root
	/// directory (<c>.</c> or <c>./</c>) and the directory of a root-level path from GitHub (an empty string) are then equal.
	/// </summary>
	private static string NormalizeDirectory(string directory) =>
		string.Join('/', directory.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Where(segment => segment != "."));

	/// <summary>
	/// Summarizes where each note lands. The registry of a product is read once, however many notes and versions of that product
	/// the PR holds.
	/// </summary>
	private async Task<List<NoteSummary>> SummarizeNotesAsync(Dictionary<string, ChangelogEntryDto?> entriesByFile, Cancel ctx)
	{
		var notes = entriesByFile.Where(e => IsNoteFile(e.Key) && e.Value is not null).Select(e => (File: e.Key, Dto: e.Value!)).ToList();
		var statuses = await ReadNoteReleaseStatusesAsync(notes.Select(n => n.Dto), ctx);

		return [
			.. notes.Select(
				note => new NoteSummary
				{
					File = note.File,
					Releases =
					[
						.. (note.Dto.Products ?? []).SelectMany(
							product => (product.Versions ?? []).Select(
								version => new NoteRelease
								{
									Product = product.Product ?? string.Empty,
									Version = version,
									State = statuses.TryGetValue((product.Product ?? string.Empty, version), out var state)
										? state
										: NoteReleaseState.Unknown
								}
							)
						)
					]
				}
			)
		];
	}

	private async Task<Dictionary<(string Product, string Version), NoteReleaseState>> ReadNoteReleaseStatusesAsync(
		IEnumerable<ChangelogEntryDto> notes,
		Cancel ctx
	)
	{
		var states = new Dictionary<(string Product, string Version), NoteReleaseState>();
		var baseUri = ChangelogCdn.ResolveBaseUri(env ?? SystemEnvironmentVariables.Instance);
		if (releaseStatusFetcher is null || baseUri is null)
			return states;

		var versionsByProduct = notes
			.SelectMany(n => n.Products ?? [])
			.Where(p => !string.IsNullOrWhiteSpace(p.Product))
			.GroupBy(p => p.Product!, StringComparer.Ordinal)
			.ToDictionary(
				g => g.Key,
				g => g.SelectMany(p => p.Versions ?? []).Distinct(StringComparer.Ordinal).ToList(),
				StringComparer.Ordinal
			);

		foreach (var (product, versions) in versionsByProduct)
		{
			// A product that no note gives a version for has nothing to look up; the local validation reports the missing versions.
			if (versions.Count == 0)
				continue;

			var statuses = await releaseStatusFetcher.GetVersionStatusesAsync(baseUri, product, versions, ctx);
			foreach (var (version, status) in statuses)
			{
				states[(product, version)] = status switch
				{
					Published => NoteReleaseState.Released,
					NotPublished => NoteReleaseState.Unreleased,
					_ => NoteReleaseState.Unknown
				};
			}
		}

		return states;
	}

	private readonly record struct FileSummaries(List<NoteSummary> Notes, List<AmendSummary> Amends)
	{
		public static FileSummaries None => new([], []);
	}

	private async Task WriteMetadataAsync(
		IDiagnosticsCollector collector,
		ValidateEntriesArguments input,
		string status,
		List<EntryFileFinding>? findings,
		string defaultBranch,
		Cancel ctx,
		ValidationGate gate = ValidationGate.Entries,
		string? resolvedProducts = null,
		FileSummaries? summaries = null
	)
	{
		if (env?.IsRunningOnCI != true || input.PrNumber <= 0)
			return;

		var entryFindings = findings?.Select(
			f => new EntryFinding { File = f.File, Severity = f.Severity.ToString(), Message = f.Message }
		).ToList();

		var metadata = new GithubDecisionMetadata
		{
			Gate = gate,
			PrNumber = input.PrNumber,
			HeadRef = input.HeadRef,
			HeadSha = input.HeadSha,
			Status = status,
			IsFork = input.IsFork,
			CanCommit = input.CanCommit,
			MaintainerCanModify = input.MaintainerCanModify,
			HeadRepo = input.HeadRepo,
			ConfigFile = input.ConfigFile,
			DefaultBranch = defaultBranch,
			EntryFindings = entryFindings,
			ResolvedProducts = resolvedProducts,
			CommentOnSuccess = input.CommentOnSuccess,
			Notes = summaries?.Notes,
			Amends = summaries?.Amends
		};

		await _metadataWriter.WriteAsync(collector, metadata, ctx);
	}
}
