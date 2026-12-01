// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text;
using System.Text.RegularExpressions;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.Utilities;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Bundling;

/// <summary>
/// Arguments for the AmendBundle method
/// </summary>
public record AmendBundleArguments
{
	/// <summary>
	/// Path to the parent bundle: a local file, or a CDN locator
	/// <c>/bundle/{product}/{file}.yaml</c>.
	/// </summary>
	public required string BundlePath { get; init; }

	/// <summary>
	/// Paths to changelog YAML files to add to the bundle
	/// </summary>
	public IReadOnlyList<string> AddFiles { get; init; } = [];

	/// <summary>
	/// Paths to changelog YAML files to remove from the effective bundle
	/// </summary>
	public IReadOnlyList<string> RemoveFiles { get; init; } = [];

	/// <summary>
	/// Remove by file name when the bundle checksum does not match the sourced changelog.
	/// </summary>
	public bool Force { get; init; }

	/// <summary>
	/// Force local entry sourcing for this run (CLI <c>--force-local</c>).
	/// </summary>
	public bool ForceLocal { get; init; }

	/// <summary>
	/// Preview changes without writing an amend file.
	/// </summary>
	public bool DryRun { get; init; }

	/// <summary>
	/// Directory or <c>{parent}.amend-N</c> path (same <c>.yaml</c>/<c>.yml</c> extension as the parent)
	/// for the new sidecar. Used only when the parent is a CDN bundle locator; local parents always
	/// write beside the parent file.
	/// </summary>
	public string? Output { get; init; }

	/// <summary>
	/// Bundle intro patch. <see langword="null"/> inherits the parent; empty string clears;
	/// any other value replaces (after placeholder substitution).
	/// </summary>
	public string? Description { get; init; }
}

/// <summary>
/// Service for amending changelog bundles with additional entries
/// </summary>
public class ChangelogBundleAmendService(
	ILoggerFactory logFactory,
	IChangelogFileSystem fileSystem,
	IConfigurationContext? configurationContext = null,
	CdnChangelogEntryFetcher? entryFetcher = null,
	CdnChangelogFetcher? bundleFetcher = null
) : IService
{
	/// <summary>
	/// UTF-8 encoding without BOM for writing YAML files.
	/// </summary>
	private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogBundleAmendService>();
	private readonly IChangelogFileSystem _fileSystem = fileSystem;
	private readonly CdnChangelogEntryFetcher _entryFetcher = entryFetcher ?? new CdnChangelogEntryFetcher(logFactory);
	private readonly CdnChangelogFetcher _bundleFetcher = bundleFetcher ?? new CdnChangelogFetcher(logFactory, fileSystem);
	private readonly ChangelogConfigurationLoader? _configLoader = configurationContext != null
		? new ChangelogConfigurationLoader(logFactory, configurationContext, fileSystem)
		: null;

	/// <summary>
	/// Amends a bundle with additional or excluded changelog entries, creating a new immutable amend file.
	/// </summary>
	public async Task<bool> AmendBundle(IDiagnosticsCollector collector, AmendBundleArguments input, Cancel ctx)
	{
		try
		{
			if (input.AddFiles.Count == 0 && input.RemoveFiles.Count == 0 && input.Description is null)
			{
				collector.EmitError(string.Empty, BundleDescriptionInput.AmendRequiresChange);
				return false;
			}

			var parent = await ResolveParentAsync(input.BundlePath, collector, ctx);
			if (parent is null)
				return false;

			var releasedParent = await EnsureParentReleasedAsync(parent, input.BundlePath, collector, ctx);
			if (releasedParent is null)
				return false;
			parent = releasedParent;

			ChangelogConfiguration? changelogConfig = null;
			if (_configLoader != null)
			{
				changelogConfig = await _configLoader.LoadChangelogConfiguration(collector, null, ctx);
				if (changelogConfig is null)
					return false;
			}

			var writeDirectory = ResolveWriteDirectory(parent, input, changelogConfig, collector, out var requestedAmendFileName);
			var (amendsOk, existingAmends) = await LoadExistingAmendBundlesAsync(parent, writeDirectory, collector, ctx);
			if (!amendsOk)
				return false;
			var nextAmendNumber = existingAmends.NextNumber;

			var parentBundle = parent.Bundle;
			var useLocalChangelogs = (changelogConfig?.Bundle?.UseLocalChangelogs ?? false) || input.ForceLocal;
#pragma warning disable CS0618
			var authoringRepo = ChangelogRepoOwnerResolver.NormalizeRepo(
				changelogConfig?.Bundle?.Repo ?? (parentBundle.Products.Count > 0 ? parentBundle.Products[0].Repo : null)
			);
#pragma warning restore CS0618
			var useCdn = ChangelogEntrySourcing.ShouldSourceFromCdn(authoringRepo, useLocalChangelogs: useLocalChangelogs);

			IReadOnlyDictionary<string, string>? cdnContents = null;
			if (useCdn && (input.AddFiles.Count > 0 || input.RemoveFiles.Count > 0))
			{
				var fetched = await FetchCdnContentsAsync(
					collector,
					new CdnAmendSourceRequest(
						parentBundle,
						changelogConfig,
						authoringRepo!,
						input.AddFiles,
						input.RemoveFiles,
						input.Force
					),
					ctx
				);
				if (fetched is null)
					return false;
				cdnContents = fetched;
			}

			var addSources = await SourceInputFilesAsync(
				collector,
				input.AddFiles,
				"--add",
				useCdn,
				cdnContents,
				requireContent: true,
				force: false,
				ctx
			);
			if (addSources is null)
				return false;

			var removeSources = await SourceInputFilesAsync(
				collector,
				input.RemoveFiles,
				"--remove",
				useCdn,
				cdnContents,
				requireContent: false,
				force: input.Force,
				ctx
			);
			if (removeSources is null)
				return false;

			// Each product tree has its own history, so the bundle looks different in each: an entry that one tree's amend removed is still in
			// another's. The checks below look at every tree.
			var treeViews = existingAmends
				.Trees
				.Select(
					t => new TreeView(
						t.Product,
						BundleAmendMerger.MergeEntries(parentBundle.Entries, t.All),
						BundleAmendMerger.CollectAppliedExclusionKeys(t.All)
					)
				)
				.ToList();
			var exclusionContext = new ExclusionContext(
				treeViews,
				NotesOnlyFileNames(parentBundle, existingAmends.Trees),
				input.Force,
				AmendMessages.VersionOf(parentBundle.Products, parent.FileName)
			);

			var excludeEntries = new List<BundledEntry>();
			foreach (var removeSource in removeSources)
			{
				var exclusion = BuildExclusionEntry(collector, removeSource, exclusionContext);
				if (exclusion == null)
					return false;
				if (exclusion is RemoveExclusionResult.Skip)
					continue;

				foreach (var entry in ((RemoveExclusionResult.Add)exclusion).Entries)
				{
					excludeEntries.Add(entry);
					_ = exclusionContext.Queued.Add(BundleAmendMerger.BuildExclusionKey(entry));
				}
			}

			// An entry removed in this run is no longer in the bundle once the amend applies, so a renamed copy is not a duplicate of it.
			var duplicateScope = treeViews
				.SelectMany(v => v.Effective)
				.Where(e => !excludeEntries.Any(x => BundleAmendMerger.EntryMatchesExclusion(e, x)))
				.ToList();
			var entries = new List<BundledEntry>();
			if (addSources.Count > 0)
			{
				foreach (var addSource in addSources)
				{
					var entry = LoadChangelogContent(collector, addSource);
					if (entry == null)
						return false;
					if (
						!ValidateAddedEntry(
							collector,
							addSource,
							entry,
							new AddedEntryContext(
								parentBundle,
								duplicateScope,
								entries,
								changelogConfig,
								KnownProductIds(),
								exclusionContext.Version
							)
						)
					)
						return false;
					entries.Add(entry);
				}
			}

			if (excludeEntries.Count == 0 && entries.Count == 0 && input.Description is null)
			{
				collector.EmitWarning(string.Empty, "No changes to apply; amend file was not created.");
				return true;
			}

			string? amendDescription = null;
			if (input.Description is not null)
			{
				if (input.Description.Length == 0)
					amendDescription = string.Empty;
				else
				{
					var firstProduct = parentBundle.Products.Count > 0 ? parentBundle.Products[0] : null;
					try
					{
						amendDescription = BundleDescriptionSubstitution.SubstitutePlaceholders(
							input.Description,
							firstProduct?.Target,
							firstProduct?.Lifecycle?.ToStringFast(true),
							firstProduct?.Owner ?? "elastic",
							firstProduct?.Repo ?? firstProduct?.ProductId,
							validateResolvable: true
						);
					}
					catch (InvalidOperationException ex)
					{
						collector.EmitError(string.Empty, $"The description has a placeholder that can't be filled in: {ex.Message}");
						return false;
					}
				}
			}

			var amendFileName = $"{parent.BaseName}.amend-{nextAmendNumber}{parent.Extension}";
			if (
				!string.IsNullOrWhiteSpace(requestedAmendFileName)
				&& !string.Equals(requestedAmendFileName, amendFileName, StringComparison.OrdinalIgnoreCase)
			)
			{
				collector.EmitError(
					input.Output ?? string.Empty,
					$"'{requestedAmendFileName}' isn't the next free amend name for this release. Use '{amendFileName}', or give --output a folder instead."
				);
				return false;
			}

			var amendFilePath = _fileSystem.Path.Join(writeDirectory, amendFileName);

			if (input.DryRun)
			{
				_logger.LogInformation(
					"Dry run: would exclude {ExcludeCount} and add {AddCount} entries at {AmendFilePath} (description patch: {HasDescriptionPatch})",
					excludeEntries.Count,
					entries.Count,
					amendFilePath,
					input.Description is not null
				);
				return true;
			}

			_logger.LogInformation(
				"Creating amend file: {AmendFilePath} (exclude={ExcludeCount}, add={AddCount}, description patch: {HasDescriptionPatch})",
				amendFilePath,
				excludeEntries.Count,
				entries.Count,
				input.Description is not null
			);

			// Copy the parent's complete products (target, repo, owner) so the amend is self-contained:
			// upload destination discovery, the registry's per-product target, and :version:-filtered
			// CDN fetches all derive from a bundle file's own products.
			var amendBundle = AmendDocumentBuilder.Build(parentBundle.Products, entries, excludeEntries, description: amendDescription);

			var yaml = ReleaseNotesSerialization.SerializeBundle(amendBundle);

			var outputDir = _fileSystem.Path.GetDirectoryName(amendFilePath);
			if (!string.IsNullOrWhiteSpace(outputDir) && !_fileSystem.Directory.Exists(outputDir))
				_ = _fileSystem.Directory.CreateDirectory(outputDir);

			var normalizedYaml = ChangelogUtf8Normalization.StripLeadingUtf8BomChar(yaml);
			await _fileSystem.File.WriteAllTextAsync(amendFilePath, normalizedYaml, Utf8NoBom, ctx);
			_logger.LogInformation(
				"{Message} ({AmendFilePath})",
				AmendMessages.Created(amendFileName, entries.Count, excludeEntries.Count),
				amendFilePath
			);

			return true;
		}
		catch (IOException ioEx)
		{
			collector.EmitError(string.Empty, $"Couldn't write the amend file: {ioEx.Message}", ioEx);
			return false;
		}
		catch (UnauthorizedAccessException uaEx)
		{
			collector.EmitError(string.Empty, $"Couldn't write the amend file because access was denied: {uaEx.Message}", uaEx);
			return false;
		}
	}

	private readonly record struct CdnAmendSourceRequest(
		Bundle ParentBundle,
		ChangelogConfiguration? ChangelogConfig,
		string AuthoringRepo,
		IReadOnlyList<string> AddPaths,
		IReadOnlyList<string> RemovePaths,
		bool ForceRemove
	);

	private readonly record struct CdnPoolLocation(Uri BaseUri, string Owner, string Repo, string Branch);

	private async Task<IReadOnlyDictionary<string, string>?> FetchCdnContentsAsync(
		IDiagnosticsCollector collector,
		CdnAmendSourceRequest request,
		Cancel ctx
	)
	{
		var parentOwner = request.ParentBundle.Products.Count > 0 ? request.ParentBundle.Products[0].Owner : null;
#pragma warning disable CS0618
		var owner = ChangelogRepoOwnerResolver.ResolveOwner(
			request.ChangelogConfig?.Bundle?.Owner,
			request.ChangelogConfig?.Bundle?.Repo,
			parentOwner
		)
#pragma warning restore CS0618
			?? ChangelogEntrySourcing.DefaultOwner;
		var configuredBranch = request.ChangelogConfig?.Bundle?.Branch;
		var branch = string.IsNullOrWhiteSpace(configuredBranch) ? ChangelogEntrySourcing.DefaultBranch : configuredBranch;

		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
		{
			collector.EmitError(string.Empty, AmendMessages.BadCdnSetting());
			return null;
		}

		var pool = new CdnPoolLocation(baseUri, owner, request.AuthoringRepo, branch);
		var contents = new Dictionary<string, string>(StringComparer.Ordinal);
		var addNames = DistinctFileNames(request.AddPaths);
		if (addNames.Count > 0)
		{
			var adds = await FetchNamedRequiredAsync(collector, pool, addNames, canForce: false, ctx).ConfigureAwait(false);
			if (adds is null)
				return null;
			foreach (var entry in adds)
				contents[entry.FileName] = entry.Content;
		}

		var removeNames = DistinctFileNames(request.RemovePaths);
		if (removeNames.Count == 0)
			return contents;

		if (!request.ForceRemove)
		{
			var removes = await FetchNamedRequiredAsync(collector, pool, removeNames, canForce: true, ctx).ConfigureAwait(false);
			if (removes is null)
				return null;
			foreach (var entry in removes)
				contents[entry.FileName] = entry.Content;
			return contents;
		}

		foreach (var name in removeNames)
		{
			if (contents.ContainsKey(name))
				continue;

			var (result, notFound, permanent) = await FetchOneNamedAsync(pool, name, ctx).ConfigureAwait(false);
			if (result is not null)
			{
				foreach (var entry in result)
					contents[entry.FileName] = entry.Content;
				continue;
			}

			if (notFound)
				continue;

			collector.EmitError(string.Empty, AmendMessages.EntryFetchFailed(name, canRetry: !permanent));
			return null;
		}

		return contents;
	}

	private async Task<IReadOnlyList<CdnChangelogEntry>?> FetchNamedRequiredAsync(
		IDiagnosticsCollector collector,
		CdnPoolLocation pool,
		IReadOnlyList<string> names,
		bool canForce,
		Cancel ctx
	)
	{
		var entries = new List<CdnChangelogEntry>(names.Count);
		var failed = false;
		foreach (var name in names)
		{
			var (result, notFound, permanent) = await FetchOneNamedAsync(pool, name, ctx).ConfigureAwait(false);
			if (result is not null)
			{
				entries.AddRange(result);
				continue;
			}

			failed = true;
			collector.EmitError(
				string.Empty,
				notFound ? AmendMessages.NotPublishedYet(name, canForce) : AmendMessages.EntryFetchFailed(name, canRetry: !permanent)
			);
		}

		return failed ? null : entries;
	}

	/// <summary>Fetches one entry. The fetcher's own text (URL, HTTP status, its advice about --directory) goes to the log; the caller words the error.</summary>
	private async Task<(IReadOnlyList<CdnChangelogEntry>? Entries, bool NotFound, bool Permanent)> FetchOneNamedAsync(
		CdnPoolLocation pool,
		string name,
		Cancel ctx
	)
	{
		var captured = new List<string>();
		var result = await _entryFetcher.FetchNamedAsync(
			pool.BaseUri,
			pool.Owner,
			pool.Repo,
			pool.Branch,
			[name],
			captured.Add,
			ctx
		).ConfigureAwait(false);
		foreach (var message in captured)
			_logger.LogDebug("Could not fetch the changelog entry {FileName}: {Message}", name, message);

		return (result, result is null && captured.Count > 0 && captured.TrueForAll(
			IsNamedFetchNotFound
		), result is null && captured.Exists(IsPermanentFetchFailure));
	}

	private List<string> DistinctFileNames(IReadOnlyList<string> paths) =>
		paths
			.Select(p => _fileSystem.Path.GetFileName(p))
			.Where(n => !string.IsNullOrWhiteSpace(n))
			.Distinct(StringComparer.Ordinal)
			.ToList();

	/// <summary>A failure that a retry cannot fix: a pool or file name that isn't valid, or a client error such as 403 (not a timeout or a rate limit, which pass).</summary>
	private static bool IsPermanentFetchFailure(string message) =>
		message.Contains("Invalid changelog pool", StringComparison.Ordinal)
			|| message.Contains("is not a valid file name", StringComparison.Ordinal)
			|| Regex.IsMatch(
				message,
				@"status code does not indicate success: (?!408|429)4\d\d",
				RegexOptions.None,
				RegexTimeouts.MatchTimeout
			);

	private static bool IsNamedFetchNotFound(string message) => message.Contains("404 Not Found", StringComparison.Ordinal);

	private async Task<IReadOnlyList<SourcedChangelog>?> SourceInputFilesAsync(
		IDiagnosticsCollector collector,
		IReadOnlyList<string> files,
		string optionName,
		bool useCdn,
		IReadOnlyDictionary<string, string>? cdnContents,
		bool requireContent,
		bool force,
		Cancel ctx
	)
	{
		if (files.Count == 0)
			return [];

		var sourced = new List<SourcedChangelog>();
		foreach (var file in files)
		{
			var fileName = _fileSystem.Path.GetFileName(file);
			if (useCdn)
			{
				if (cdnContents is not null && cdnContents.TryGetValue(fileName, out var cdnYaml))
				{
					sourced.Add(new SourcedChangelog(fileName, cdnYaml, file));
					continue;
				}

				if (!requireContent && force)
				{
					sourced.Add(new SourcedChangelog(fileName, Content: null, file));
					continue;
				}

				collector.EmitError(file, AmendMessages.NotPublishedYet(fileName, canForce: !requireContent));
				return null;
			}

			if (_fileSystem.File.Exists(file))
			{
				var content = await _fileSystem.File.ReadAllTextAsync(file, ctx).ConfigureAwait(false);
				sourced.Add(new SourcedChangelog(fileName, content, file));
				continue;
			}

			if (!requireContent && force)
			{
				sourced.Add(new SourcedChangelog(fileName, Content: null, file));
				continue;
			}

			var currentDir = _fileSystem.Directory.GetCurrentDirectory();
			collector.EmitError(
				file,
				$"File does not exist. Current directory: {currentDir}. " +
					$"Tip: Repeat {optionName} for each file, or use comma-separated values (e.g., {optionName} \"file1.yaml,file2.yaml\"). " +
					"Paths support tilde (~) expansion and can be relative or absolute. " +
					"When sourcing from the CDN, paths are matched by file name and do not need to exist locally."
			);
			return null;
		}

		return sourced;
	}

	private async Task<ResolvedParent?> ResolveParentAsync(string bundlePath, IDiagnosticsCollector collector, Cancel ctx)
	{
		// Locator syntax is checked before local existence: a bare `bundle/{product}/{file}.yaml`
		// path is documented as a CDN locator even without a leading slash, so it must win over an
		// on-disk file that happens to live at that same relative path. Prefix a local path with
		// `./` to force local resolution when it would otherwise match the locator shape.
		if (ChangelogKeys.TryParseBundleLocator(bundlePath, out var product, out var fileName))
			return await ResolveCdnParentAsync(bundlePath, product, fileName, collector, ctx).ConfigureAwait(false);

		if (_fileSystem.File.Exists(bundlePath))
			return await ResolveLocalParentAsync(bundlePath, collector, ctx).ConfigureAwait(false);

		var currentDir = _fileSystem.Directory.GetCurrentDirectory();
		collector.EmitError(
			bundlePath,
			$"'{bundlePath}' doesn't exist (current folder: {currentDir}). " +
				"Pass the path to a release notes file, or a published one like /bundle/kibana/9.3.0.yaml."
		);
		return null;
	}

	private async Task<ResolvedParent?> ResolveLocalParentAsync(string bundlePath, IDiagnosticsCollector collector, Cancel ctx)
	{
		if (BundleAmendMerger.IsAmendFile(bundlePath))
		{
			collector.EmitError(
				bundlePath,
				$"'{Path.GetFileName(bundlePath)}' is an amend. Pass the release notes file it amends instead, for example 9.3.0.yaml."
			);
			return null;
		}

		if (!HasYamlExtension(bundlePath))
		{
			collector.EmitError(bundlePath, "The release notes file must be a .yaml or .yml file.");
			return null;
		}

		// The [Existing, RejectSymbolicLinks, FileExtensions] argument attributes only apply to
		// FileInfo parameters; bundlePath is a plain string here because it may also be a CDN
		// locator, so symlink rejection for the local-parent branch is enforced explicitly.
		if (_fileSystem.FileInfo.New(bundlePath).LinkTarget != null)
		{
			collector.EmitError(bundlePath, "The release notes file can't be a symbolic link. Pass the real file.");
			return null;
		}

		var (ok, bundle) = await TryDeserializeParentBundleAsync(bundlePath, collector, ctx).ConfigureAwait(false);
		if (!ok || bundle is null)
			return null;

		var fileName = _fileSystem.Path.GetFileName(bundlePath);
		return new ResolvedParent
		{
			Bundle = bundle,
			FileName = fileName,
			BaseName = _fileSystem.Path.GetFileNameWithoutExtension(fileName),
			Extension = _fileSystem.Path.GetExtension(fileName),
			IsCdn = false,
			LocalPath = bundlePath
		};
	}

	private async Task<ResolvedParent?> ResolveCdnParentAsync(
		string bundlePath,
		string product,
		string fileName,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		if (BundleAmendMerger.IsAmendFile(fileName))
		{
			collector.EmitError(
				bundlePath,
				$"'{Path.GetFileName(bundlePath)}' is an amend. Pass the release notes file it amends instead, for example 9.3.0.yaml."
			);
			return null;
		}

		if (!HasYamlExtension(fileName))
		{
			collector.EmitError(
				bundlePath,
				"A published release notes file must end in .yaml or .yml, for example /bundle/kibana/9.3.0.yaml."
			);
			return null;
		}

		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
		{
			collector.EmitError(string.Empty, AmendMessages.BadCdnSetting());
			return null;
		}

		var fatal = false;
		var fetched = await _bundleFetcher.FetchNamedBundleAsync(
			baseUri,
			product,
			fileName,
			msg =>
			{
				fatal = true;
				collector.EmitError(bundlePath, msg);
			},
			ctx
		).ConfigureAwait(false);

		if (fatal || fetched is null)
			return null;

		try
		{
			var bundle = ReleaseNotesSerialization.DeserializeBundle(fetched.Value.Content);
			return new ResolvedParent
			{
				Bundle = bundle,
				FileName = fetched.Value.FileName,
				BaseName = _fileSystem.Path.GetFileNameWithoutExtension(fetched.Value.FileName),
				Extension = _fileSystem.Path.GetExtension(fetched.Value.FileName),
				IsCdn = true,
				CdnProduct = product,
				PublishedAmends = [new TreeAmends(product, [.. fetched.Value.AmendSidecars.Select(a => (a.FileName, a.Content))])]
			};
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			_logger.LogDebug(ex, "Could not parse a changelog bundle");
			collector.EmitError(bundlePath, $"Couldn't read '{Path.GetFileName(bundlePath)}': it isn't valid YAML.");
			return null;
		}
	}

	private string ResolveWriteDirectory(
		ResolvedParent parent,
		AmendBundleArguments input,
		ChangelogConfiguration? changelogConfig,
		IDiagnosticsCollector collector,
		out string? requestedAmendFileName
	)
	{
		requestedAmendFileName = null;
		if (!parent.IsCdn)
		{
			if (!string.IsNullOrWhiteSpace(input.Output))
			{
				collector.EmitWarning(input.Output, "--output is ignored when you pass a local file; the amend is created next to it.");
			}

			return _fileSystem.Path.GetDirectoryName(parent.LocalPath) ?? string.Empty;
		}

		if (!string.IsNullOrWhiteSpace(input.Output))
		{
			if (HasYamlExtension(input.Output))
			{
				requestedAmendFileName = _fileSystem.Path.GetFileName(input.Output);
				var directory = _fileSystem.Path.GetDirectoryName(input.Output);
				return string.IsNullOrWhiteSpace(directory) ? _fileSystem.Directory.GetCurrentDirectory() : directory;
			}

			return input.Output;
		}

		if (!string.IsNullOrWhiteSpace(changelogConfig?.Bundle?.OutputDirectory))
			return changelogConfig.Bundle.OutputDirectory;

		return _fileSystem.Directory.GetCurrentDirectory();
	}

	/// <summary>The amends of one product tree: the published ones with the local ones next to the parent, in the order they apply.</summary>
	private sealed record TreeHistory(string Product, List<Bundle> All, List<Bundle> Numbered);

	private sealed record ExistingAmends(IReadOnlyList<TreeHistory> Trees, int NextNumber)
	{
		public static ExistingAmends None { get; } = new([], 0);
	}

	/// <summary>
	/// Loads the amends that exist for the parent, per product tree: the published ones and the ones next to the parent on disk, which
	/// apply to every tree because the upload writes one file to all of them. The next amend number follows the highest number in any
	/// tree, also in a tree that lists amends without the parent. A local amend that differs from the published amend of the same name
	/// is an error: the local copy would silently stand in for the published one. The <c>.amend-notes</c> sidecar is the scrubber's, built
	/// for each tree, so a local copy of it is not compared.
	/// </summary>
	private async Task<(bool Ok, ExistingAmends Amends)> LoadExistingAmendBundlesAsync(
		ResolvedParent parent,
		string writeDirectory,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		var local = new Dictionary<string, (string Path, Bundle Bundle)>(StringComparer.OrdinalIgnoreCase);
		var siblingParentPath = parent.IsCdn ? _fileSystem.Path.Join(writeDirectory, parent.FileName) : parent.LocalPath!;
		foreach (var amendPath in DiscoverAmendFiles(_fileSystem, siblingParentPath))
		{
			// The scrubber builds the notes sidecar for each tree and the registry lists it, so a copy on disk is not read at all
			// there: a stale one that is unreadable or not valid YAML must not stop the command.
			if (parent.PublishedAmends.Count > 0 && BundleAmendMerger.IsNotesAmendFile(_fileSystem.Path.GetFileName(amendPath)))
				continue;

			try
			{
				var content = await TryReadAllTextAsync(amendPath, collector, ctx);
				if (content is null)
					return (false, ExistingAmends.None);

				local[_fileSystem.Path.GetFileName(amendPath)] = (amendPath, ReleaseNotesSerialization.DeserializeBundle(content));
			}
			catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))
			{
				_logger.LogDebug(ex, "Could not parse a changelog bundle");
				collector.EmitError(amendPath, $"Couldn't read '{Path.GetFileName(amendPath)}': it isn't valid YAML.");
				return (false, ExistingAmends.None);
			}
		}

		// Without a published amend there is one history: the local amends next to the parent.
		var published = parent.PublishedAmends.Count > 0 ? parent.PublishedAmends : [new TreeAmends(string.Empty, [])];
		var trees = new List<TreeHistory>();
		// A local amend takes its number whichever products it declares: the file is there, whether or not a published tree lists it.
		var allNames = new HashSet<string>(parent.ReservedAmendNames.Concat(local.Keys), StringComparer.OrdinalIgnoreCase);
		foreach (var tree in published)
		{
			var byFileName = new Dictionary<string, Bundle>(StringComparer.OrdinalIgnoreCase);
			foreach (var (fileName, content) in tree.Amends)
			{
				if (!TryDeserializeAmend(fileName, content, collector, out var bundle) || bundle is null)
					return (false, ExistingAmends.None);
				byFileName[fileName] = bundle;
			}

			foreach (var (fileName, (amendPath, localBundle)) in local)
			{
				// The upload writes a local amend only to the products it declares; a legacy file that declares none goes to every product.
				var applies = AppliesToTree(localBundle, tree.Product);
				if (BundleAmendMerger.IsNotesAmendFile(fileName))
				{
					// The scrubber's file, built for each tree: a copy on disk says nothing about a tree that lists none, so it is used only
					// when there is no registry to ask.
					if (applies && string.IsNullOrEmpty(tree.Product) && !byFileName.ContainsKey(fileName))
						byFileName[fileName] = localBundle;
					continue;
				}

				if (
					byFileName.TryGetValue(fileName, out var publishedCopy)
					&& AmendFingerprint.Compute(publishedCopy) != AmendFingerprint.Compute(localBundle)
				)
				{
					collector.EmitError(amendPath, AmendMessages.LocalAmendOutOfDate(fileName));
					return (false, ExistingAmends.None);
				}

				// The name is compared with every tree's copy above, but joins only the history of a tree it is uploaded to.
				if (applies)
					byFileName[fileName] = localBundle;
			}

			var orderedNames = byFileName.Keys.OrderBy(BundleAmendMerger.GetAmendMergeOrder).ToList();
			allNames.UnionWith(orderedNames);
			trees.Add(new TreeHistory(
				tree.Product,
				[.. orderedNames.Select(name => byFileName[name])],
				[.. orderedNames.Where(name => !BundleAmendMerger.IsNotesAmendFile(name)).Select(name => byFileName[name])]
			));
		}

		var highest = allNames.Select(BundleAmendMerger.GetAmendFileNumber).DefaultIfEmpty(0).Max();
		if (highest == int.MaxValue)
		{
			collector.EmitError(
				string.Empty,
				AmendMessages.AmendNumbersUsedUp(AmendMessages.VersionOf(parent.Bundle.Products, parent.FileName))
			);
			return (false, ExistingAmends.None);
		}

		return (true, new ExistingAmends(trees, highest + 1));
	}

	/// <summary>Reads a file; a file that can't be opened is reported as that, not as invalid YAML.</summary>
	private async Task<string?> TryReadAllTextAsync(string path, IDiagnosticsCollector collector, Cancel ctx)
	{
		try
		{
			return await _fileSystem.File.ReadAllTextAsync(path, ctx);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogDebug(ex, "Could not read {Path}", path);
			collector.EmitError(path, AmendMessages.UnreadableFile(Path.GetFileName(path)));
			return null;
		}
	}

	private static bool AppliesToTree(Bundle amend, string product) =>
		string.IsNullOrEmpty(product)
			|| amend.Products.Count == 0
			|| amend.Products.Any(p => string.Equals(p.ProductId, product, StringComparison.Ordinal));

	private bool TryDeserializeAmend(string fileName, string content, IDiagnosticsCollector collector, out Bundle? bundle)
	{
		try
		{
			bundle = ReleaseNotesSerialization.DeserializeBundle(content);
			return true;
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))
		{
			_logger.LogDebug(ex, "Could not parse a changelog bundle");
			collector.EmitError(fileName, $"Couldn't read '{fileName}': it isn't valid YAML.");
			bundle = null;
			return false;
		}
	}

	private static bool HasYamlExtension(string path)
	{
		var extension = Path.GetExtension(path);
		return extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)
			|| extension.Equals(".yml", StringComparison.OrdinalIgnoreCase);
	}

	private sealed record ResolvedParent
	{
		public required Bundle Bundle { get; init; }
		public required string FileName { get; init; }
		public required string BaseName { get; init; }
		public required string Extension { get; init; }
		public required bool IsCdn { get; init; }
		public string? LocalPath { get; init; }
		public string? CdnProduct { get; init; }
		/// <summary>The published amends of each product tree that the amend is uploaded to. Each tree has its own history, so they stay apart.</summary>
		public IReadOnlyList<TreeAmends> PublishedAmends { get; init; } = [];

		/// <summary>Amend names that a product tree lists without the parent. The upload still writes there, so their numbers are taken.</summary>
		public IReadOnlyList<string> ReservedAmendNames { get; init; } = [];
	}

	private sealed record TreeAmends(string Product, IReadOnlyList<(string FileName, string Content)> Amends);

	/// <summary>One product tree as the amend will find it: its entries, and the exclusions its numbered amends already applied.</summary>
	private sealed record TreeView(string Product, IReadOnlyList<BundledEntry> Effective, HashSet<string> AppliedKeys);

	private readonly record struct ExclusionContext(
		IReadOnlyList<TreeView> Trees,
		HashSet<string> NotesOnlyFileNames,
		bool Force,
		string Version
	)
	{
		/// <summary>The exclusions this run has queued, which apply to every tree.</summary>
		public HashSet<string> Queued { get; } = [with(StringComparer.OrdinalIgnoreCase)];
	}

	/// <summary>
	/// File names of entries that only the scrubber-owned <c>.amend-notes</c> sidecar brings into the bundle, in a tree where no numbered
	/// amend or parent has them.
	/// </summary>
	private static HashSet<string> NotesOnlyFileNames(Bundle parent, IReadOnlyList<TreeHistory> trees)
	{
		static IEnumerable<string> Names(IEnumerable<BundledEntry> entries) =>
			entries.Select(e => BundleAmendMerger.NormalizeFileName(e.File?.Name)).OfType<string>();

		// Per tree: an entry that a numbered amend of another tree has is still in this tree through the sidecar alone.
		var notesOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var tree in trees)
		{
			var numbered = Names(BundleAmendMerger.MergeEntries(parent.Entries, tree.Numbered)).ToHashSet(StringComparer.OrdinalIgnoreCase);
			notesOnly.UnionWith(Names(BundleAmendMerger.MergeEntries(parent.Entries, tree.All)).Where(name => !numbered.Contains(name)));
		}

		return notesOnly;
	}

	/// <summary>
	/// Whether an exclusion is already in force: this run has queued it, or no tree has the entry any more and some tree's amend excluded
	/// it. An earlier exclusion does not count while a tree has the entry, because a later amend can have added it back.
	/// </summary>
	private static bool IsAlreadyRemoved(ExclusionContext context, BundledEntry exclusion)
	{
		var key = BundleAmendMerger.BuildExclusionKey(exclusion);
		if (context.Queued.Contains(key))
			return true;

		var anyTreeHasIt = context.Trees.Any(t => t.Effective.Any(e => BundleAmendMerger.EntryMatchesExclusion(e, exclusion)));
		return !anyTreeHasIt && context.Trees.Any(t => t.AppliedKeys.Contains(key));
	}

	private RemoveExclusionResult? BuildExclusionEntry(IDiagnosticsCollector collector, SourcedChangelog source, ExclusionContext context)
	{
		var effectiveEntries = context.Trees.SelectMany(t => t.Effective).ToList();
		var force = context.Force;
		var fileName = source.FileName;

		// The renderer applies .amend-notes after the numbered amends, so an exclusion cannot take such an entry out of the release.
		if (context.NotesOnlyFileNames.Contains(fileName))
		{
			collector.EmitError(source.DisplayPath, AmendMessages.NotesOnlyRemoval(fileName, context.Version));
			return null;
		}

		var fileChecksum = source.Content is null ? string.Empty : ChangelogBundlingService.ComputeSha1(source.Content);
		var strictExclusion = new BundledEntry { File = new BundledFile { Name = fileName, Checksum = fileChecksum } };
		var nameOnlyExclusion = new BundledEntry { File = new BundledFile { Name = fileName, Checksum = string.Empty } };
		var nameMatches = effectiveEntries.Where(entry => BundleAmendMerger.EntryMatchesExclusion(entry, nameOnlyExclusion)).ToList();

		if (nameMatches.Count == 0)
		{
			// No tree has the file any more: an earlier amend removed it, or it was never in the release.
			if (!string.IsNullOrEmpty(fileChecksum) && IsAlreadyRemoved(context, strictExclusion))
			{
				collector.EmitWarning(source.DisplayPath, $"'{fileName}' is already removed by an earlier amend, so it is skipped.");
				return RemoveExclusionResult.Skip.Instance;
			}

			collector.EmitError(
				source.DisplayPath,
				$"'{fileName}' isn't in the {context.Version} release notes, so there is nothing to remove. Check the file name."
			);
			return null;
		}

		// Trees can hold different versions of the file. A removal has to cover each of them, so none stays behind.
		// A tree holds an entry for its own product: an entry of another product is in the tree's file but not in its release notes, so it is
		// not a version of the file there.
		var versions = context
			.Trees
			.SelectMany(
				t => t.Effective.Where(e => BundleAmendMerger.EntryMatchesExclusion(e, nameOnlyExclusion) && BelongsToTree(e, t.Product))
			)
			.Select(e => e.File?.Checksum ?? string.Empty)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();
		if (versions.Count == 0)
			versions = [.. nameMatches.Select(e => e.File?.Checksum ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase)];
		var holdsGivenVersion = !string.IsNullOrEmpty(fileChecksum) && versions.Contains(fileChecksum, StringComparer.OrdinalIgnoreCase);
		if (!force && (!holdsGivenVersion || versions.Count > 1))
		{
			collector.EmitError(
				source.DisplayPath,
				holdsGivenVersion
					? AmendMessages.SeveralVersionsInRelease(fileName, context.Version)
					: $"'{fileName}' is in the {context.Version} release notes, but its content has changed since. Use --force to remove it by file name anyway."
			);
			return null;
		}

		var checksums = holdsGivenVersion && versions.Count == 1 ? [fileChecksum] : versions;
		var exclusions = checksums
			.Select(checksum => new BundledEntry { File = new BundledFile { Name = fileName, Checksum = checksum } })
			.Where(candidate => !IsAlreadyRemoved(context, candidate))
			.ToList();
		if (exclusions.Count == 0)
		{
			collector.EmitWarning(source.DisplayPath, $"'{fileName}' is already removed by an earlier amend, so it is skipped.");
			return RemoveExclusionResult.Skip.Instance;
		}

		return new RemoveExclusionResult.Add(exclusions);
	}

	private static bool BelongsToTree(BundledEntry entry, string product) =>
		string.IsNullOrEmpty(product)
			|| entry.Products is not { Count: > 0 }
			|| entry.Products.Any(p => string.Equals(p.ProductId, product, StringComparison.Ordinal));

	private abstract record RemoveExclusionResult
	{
		public sealed record Add(IReadOnlyList<BundledEntry> Entries) : RemoveExclusionResult;

		public sealed record Skip : RemoveExclusionResult
		{
			public static readonly Skip Instance = new();
			private Skip() { }
		}
	}

	private async Task<(bool Ok, Bundle? Bundle)> TryDeserializeParentBundleAsync(
		string bundlePath,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		var text = await TryReadAllTextAsync(bundlePath, collector, ctx);
		if (text is null)
			return (false, null);

		try
		{
			var bundle = ReleaseNotesSerialization.DeserializeBundle(text);
			return (true, bundle);
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			_logger.LogDebug(ex, "Could not parse a changelog bundle");
			collector.EmitError(bundlePath, $"Couldn't read '{Path.GetFileName(bundlePath)}': it isn't valid YAML.");
			return (false, null);
		}
	}

	/// <summary>
	/// Confirms that the parent is released and returns it with every amend sidecar that is already published for it, in every
	/// product tree the amend will be uploaded to (each product of the parent bundle). The registry response that proves the release
	/// also lists the sidecars, so the two can never disagree. The sidecars count for the duplicate check and for the next amend number,
	/// so a checkout that holds only the parent cannot repeat an entry, or reuse a number that another product's tree already has.
	/// A CDN parent comes with the sidecars of its own tree; the other products of the parent are checked here.
	/// </summary>
	private async Task<ResolvedParent?> EnsureParentReleasedAsync(
		ResolvedParent parent,
		string bundlePath,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		var products = parent
			.Bundle
			.Products
			.Select(p => p.ProductId)
			.Where(id => !string.IsNullOrWhiteSpace(id))
			.Distinct(StringComparer.Ordinal)
			.ToList();
		var toCheck = parent.IsCdn
			? products.Where(p => !string.Equals(p, parent.CdnProduct, StringComparison.Ordinal)).ToList()
			: products;
		if (parent.IsCdn && toCheck.Count == 0)
			return parent;

		if (products.Count == 0)
		{
			collector.EmitError(
				bundlePath,
				"This release notes file doesn't say which products it covers, so we can't check whether it is released."
			);
			return null;
		}

		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
		{
			collector.EmitError(string.Empty, AmendMessages.BadCdnSetting());
			return null;
		}

		var lookup = await LookUpProductsAsync(parent.FileName, toCheck, baseUri, ctx);
		if (!ReportReleaseLookup(parent, bundlePath, lookup, collector))
			return null;

		return await WithPublishedAmendsAsync(
			parent,
			new PublishedAmendsRequest(baseUri, lookup.Published, lookup.NotPublished, bundlePath),
			collector,
			ctx
		);
	}

	private sealed record ProductLookup(List<Published> Published, List<NotPublished> NotPublished, List<RegistryUnavailable> Unavailable);

	private async Task<ProductLookup> LookUpProductsAsync(string parentFileName, IReadOnlyList<string> products, Uri baseUri, Cancel ctx)
	{
		var lookup = new ProductLookup([], [], []);
		foreach (var product in products)
		{
			switch (await _bundleFetcher.GetBundleStatusAsync(baseUri, product, parentFileName, ctx).ConfigureAwait(false))
			{
				case Published published:
					lookup.Published.Add(published);
					break;
				case RegistryUnavailable registryUnavailable:
					lookup.Unavailable.Add(registryUnavailable);
					break;
				case NotPublished notPublished:
					lookup.NotPublished.Add(notPublished);
					break;
			}
		}

		return lookup;
	}

	private static bool ReportReleaseLookup(ResolvedParent parent, string bundlePath, ProductLookup lookup, IDiagnosticsCollector collector)
	{
		var version = AmendMessages.VersionOf(parent.Bundle.Products, parent.FileName);

		// A local parent must be released in at least one product tree.
		if (!parent.IsCdn && lookup.Published.Count == 0)
		{
			if (lookup.Unavailable.Count > 0)
			{
				collector.EmitError(bundlePath, AmendMessages.ReleaseUnknown(version, lookup.Unavailable));
			}
			else
			{
				collector.EmitError(bundlePath, AmendMessages.NotReleased(version, parent.FileName));
			}

			return false;
		}

		// The amend is uploaded to every product tree: one that cannot be read may hold an amend whose number would be reused.
		if (lookup.Unavailable.Count > 0)
		{
			collector.EmitError(bundlePath, AmendMessages.ExistingAmendsUnknown(version, lookup.Unavailable));
			return false;
		}

		if (lookup.NotPublished.Count > 0)
		{
			collector.EmitWarning(
				bundlePath,
				AmendMessages.NotReleasedForProducts(parent.Bundle.Products, parent.FileName, lookup.NotPublished.Select(n => n.Product))
			);
		}

		return true;
	}

	private IReadOnlySet<string>? KnownProductIds() =>
		configurationContext?.ProductsConfiguration.Products is { Count: > 0 } products
			? products.Keys.Select(k => k.Replace('_', '-')).ToHashSet(StringComparer.OrdinalIgnoreCase)
			: null;

	private readonly record struct PublishedAmendsRequest(
		Uri BaseUri,
		IReadOnlyList<Published> Published,
		IReadOnlyList<NotPublished> Orphans,
		string BundlePath
	);

	/// <summary>
	/// Downloads the published amends listed for the parent in every product tree, next to the CDN parent's own, and keeps each tree's
	/// amends apart: each tree has its own history. A numbered amend that exists in two trees under one name must be the same amend,
	/// because the upload writes one file to every tree; a different one would be overwritten. The <c>.amend-notes</c> sidecar is
	/// built by the changelog scrubber for each tree on its own, so it may differ between trees and is not compared. The amends that a
	/// tree lists without the parent are not downloaded; their names only reserve their numbers.
	/// </summary>
	private async Task<ResolvedParent?> WithPublishedAmendsAsync(
		ResolvedParent parent,
		PublishedAmendsRequest request,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		var numbered = new Dictionary<string, PublishedAmend>(StringComparer.OrdinalIgnoreCase);
		var trees = new List<TreeAmends>();
		foreach (var own in parent.PublishedAmends)
		{
			foreach (var (fileName, content) in own.Amends.Where(a => !BundleAmendMerger.IsNotesAmendFile(a.FileName)))
			{
				if (!TryAddPublishedAmend(numbered, new PublishedAmend(fileName, content, own.Product), request.BundlePath, collector))
					return null;
			}

			trees.Add(own);
		}

		foreach (var published in request.Published)
		{
			var downloaded = new List<(string FileName, string Content)>();
			foreach (var file in published.Amends)
			{
				var errors = new List<string>();
				var fetched = await _bundleFetcher.FetchPublishedFileAsync(
					request.BaseUri,
					published.Product,
					file,
					errors.Add,
					ctx
				).ConfigureAwait(false);
				if (fetched is null)
				{
					_logger.LogWarning(
						"Could not download the published amend {File} for product {Product}: {Errors}",
						file.File,
						published.Product,
						string.Join(" ", errors)
					);
					collector.EmitError(
						request.BundlePath,
						AmendMessages.ExistingAmendsUnknown(
							AmendMessages.VersionOf(parent.Bundle.Products, parent.FileName),
							[new RegistryUnavailable(published.Product, "the release notes service didn't respond")]
						)
					);
					return null;
				}

				if (
					!BundleAmendMerger.IsNotesAmendFile(fetched.Value.FileName)
					&& !TryAddPublishedAmend(
						numbered,
						new PublishedAmend(fetched.Value.FileName, fetched.Value.Content, published.Product),
						request.BundlePath,
						collector
					)
				)
					return null;

				downloaded.Add((fetched.Value.FileName, fetched.Value.Content));
			}

			trees.Add(new TreeAmends(published.Product, downloaded));
		}

		return parent with
		{
			PublishedAmends = trees,
			ReservedAmendNames = [.. request.Orphans.SelectMany(o => o.Amends.Select(a => a.File))]
		};
	}

	private readonly record struct PublishedAmend(string FileName, string Content, string Product);

	private bool TryAddPublishedAmend(
		Dictionary<string, PublishedAmend> collected,
		PublishedAmend amend,
		string bundlePath,
		IDiagnosticsCollector collector
	)
	{
		string fingerprint;
		try
		{
			fingerprint = AmendFingerprint.Compute(ReleaseNotesSerialization.DeserializeBundle(amend.Content));
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))
		{
			_logger.LogDebug(ex, "Could not parse a changelog bundle");
			collector.EmitError(bundlePath, $"Couldn't read the published amend '{amend.FileName}': it isn't valid YAML.");
			return false;
		}

		if (!collected.TryGetValue(amend.FileName, out var existing))
		{
			collected[amend.FileName] = amend;
			return true;
		}

		if (AmendFingerprint.Compute(ReleaseNotesSerialization.DeserializeBundle(existing.Content)) == fingerprint)
			return true;

		collector.EmitError(bundlePath, AmendMessages.PublishedAmendsDiffer(amend.FileName, existing.Product, amend.Product));
		return false;
	}

	private readonly record struct AddedEntryContext(
		Bundle ParentBundle,
		IReadOnlyList<BundledEntry> EffectiveEntries,
		IReadOnlyList<BundledEntry> AlreadyAdded,
		ChangelogConfiguration? Config,
		IReadOnlySet<string>? KnownProducts,
		string Version
	);

	private static bool ValidateAddedEntry(
		IDiagnosticsCollector collector,
		SourcedChangelog source,
		BundledEntry entry,
		AddedEntryContext context
	)
	{
		var valid = ValidateEntryFields(collector, source, context);

		var parentProducts = context.ParentBundle.Products.Select(p => p.ProductId).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var entryProducts = (entry.Products ?? []).Select(p => p.ProductId).ToList();
		if (parentProducts.Count > 0 && !entryProducts.Any(parentProducts.Contains))
		{
			collector.EmitError(
				source.DisplayPath,
				AmendMessages.EntryForAnotherProduct(
					$"'{source.FileName}'",
					entryProducts,
					parentProducts.OrderBy(p => p, StringComparer.Ordinal)
				)
			);
			valid = false;
		}

		var checksum = entry.File?.Checksum;
		var duplicateOf = string.IsNullOrWhiteSpace(checksum)
			? null
			: context
				.EffectiveEntries
				.Concat(context.AlreadyAdded)
				.FirstOrDefault(e => string.Equals(e.File?.Checksum, checksum, StringComparison.OrdinalIgnoreCase));
		if (duplicateOf is not null)
		{
			collector.EmitError(
				source.DisplayPath,
				AmendMessages.AlreadyInRelease(source.FileName, context.Version, duplicateOf.File?.Name)
			);
			valid = false;
		}

		return valid;
	}

	private static bool ValidateEntryFields(IDiagnosticsCollector collector, SourcedChangelog source, AddedEntryContext context)
	{
		if (context.Config is null || source.Content is null)
			return true;

		// A note has no PR number in its name and lists versions; an entry file starts with its PR number.
		var isNote = source.FileName.StartsWith("note-", StringComparison.OrdinalIgnoreCase);
		int? filenamePrNumber = !isNote && ChangelogEntryValidator.TryParseFilenameAsPrNumber(source.FileName, out var prNumber)
			? prNumber
			: null;

		var dto = SharpYaml.YamlSerializer.Deserialize<ChangelogEntryDto>(
			ReleaseNotesSerialization.NormalizeYaml(source.Content),
			ReleaseNotesSerialization.GetEntryDeserializerOptions(source.DisplayPath)
		);
		if (dto is null)
			return true;

		var valid = true;
		foreach (var finding in ChangelogEntryValidator.Validate(
			source.DisplayPath,
			dto,
			context.Config,
			labelDerivedType: null,
			knownProducts: context.KnownProducts,
			filenamePrNumber: filenamePrNumber,
			isNote: isNote
		))
		{
			if (finding.Severity == FindingSeverity.Error)
			{
				collector.EmitError(source.DisplayPath, finding.Message);
				valid = false;
			}
			else
				collector.EmitWarning(source.DisplayPath, finding.Message);
		}

		return valid;
	}

	private BundledEntry? LoadChangelogContent(IDiagnosticsCollector collector, SourcedChangelog source)
	{
		try
		{
			if (source.Content is null)
			{
				collector.EmitError(source.DisplayPath, $"Couldn't read the content of '{source.FileName}', so it can't be added.");
				return null;
			}

			var checksum = ChangelogBundlingService.ComputeSha1(source.Content);
			var normalizedYaml = ReleaseNotesSerialization.NormalizeYaml(source.Content);
			var entry = ReleaseNotesSerialization.DeserializeEntry(normalizedYaml);

			return new BundledEntry
			{
				File = new BundledFile { Name = source.FileName, Checksum = checksum },
				Type = entry.Type,
				Title = entry.Title,
				Products = entry.Products,
				Description = entry.Description,
				Impact = entry.Impact,
				Action = entry.Action,
				FeatureId = entry.FeatureId,
				Highlight = entry.Highlight,
				Subtype = entry.Subtype,
				Areas = entry.Areas,
				Prs = entry.Prs,
				Issues = entry.Issues
			};
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			_logger.LogDebug(ex, "Could not parse a changelog bundle");
			collector.EmitError(source.DisplayPath, $"Couldn't read '{source.FileName}': it isn't valid YAML.");
			return null;
		}
	}

	private readonly record struct SourcedChangelog(string FileName, string? Content, string DisplayPath);

	/// <summary>
	/// Discovers amend files for a bundle. Only sidecars sharing the parent's exact <c>.yaml</c>/<c>.yml</c>
	/// extension are returned, per the <c>{parent}.amend-N</c> naming convention — a sibling amend file
	/// with the opposite extension belongs to a different (same-stem) bundle and must not be merged in.
	/// </summary>
	public static IReadOnlyList<string> DiscoverAmendFiles(IFileSystem fileSystem, string bundlePath)
	{
		var directory = fileSystem.Path.GetDirectoryName(bundlePath) ?? string.Empty;
		var baseName = fileSystem.Path.GetFileNameWithoutExtension(bundlePath);
		var extension = fileSystem.Path.GetExtension(bundlePath);
		var bundleFileName = fileSystem.Path.GetFileName(bundlePath);

		if (!fileSystem.Directory.Exists(directory))
			return [];

		var amendFiles = fileSystem
			.Directory
			.GetFiles(directory, $"{baseName}.amend-*.y*ml")
			.Where(file => string.Equals(fileSystem.Path.GetExtension(file), extension, StringComparison.OrdinalIgnoreCase))
			// Same naming rule as BundleLoader: only .amend-{N} and .amend-notes sidecars of exactly this bundle.
			// The glob alone also matches e.g. .amend-draft and the sidecars of another bundle (bundle.amend-draft.amend-1).
			.Where(
				file => string.Equals(
					BundleAmendMerger.GetParentBundlePath(fileSystem.Path.GetFileName(file)),
					bundleFileName,
					StringComparison.OrdinalIgnoreCase
				)
			)
			.OrderBy(BundleAmendMerger.GetAmendMergeOrder)
			.ToList();

		return amendFiles;
	}
}
