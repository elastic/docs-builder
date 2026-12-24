// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.IO.Abstractions;
using Actions.Core.Services;
using Elastic.Changelog.Creation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Utilities;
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

/// <summary>Service implementing the changelog validate command.</summary>
public class ChangelogPrEvaluationService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	IGitHubPrService gitHubPrService,
	ICoreService coreService,
	IRunnerTempFileSystem fileSystem,
	IEnvironmentVariables? env = null
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogPrEvaluationService>();
	private readonly IRunnerTempFileSystem _fileSystem = fileSystem;
	private readonly ChangelogConfigurationLoader _configLoader = new(logFactory, configurationContext, fileSystem);
	private readonly GithubDecisionMetadataWriter _metadataWriter = new(logFactory, fileSystem);

	public async Task<bool> EvaluatePr(IDiagnosticsCollector collector, EvaluatePrArguments input, Cancel ctx)
	{
		// Body-only edit check: skip when neither title nor body changed
		if (input is { EventAction: "edited", TitleChanged: false, BodyChanged: false })
		{
			_logger.LogInformation("Skipping: edit with no title or body change");
			return await SetOutputs(PrEvaluationResult.Skipped);
		}

		// A missing file loads the defaults; Unreadable means the configuration is invalid and its errors are already reported.
		if (
			await _configLoader.LoadChangelogConfiguration(collector, input.Config, ctx) is not Loaded<ChangelogConfiguration>
			{
				Value: var config
			}
		)
			return false;

		var changelogDir = config.Bundle?.Directory ?? "docs/changelog";
		var defaultBranch = config.Bundle?.Branch ?? "main";

		// Commit bot loop detection
		if (input.EventAction == "synchronize")
		{
			var commitAuthor = await gitHubPrService.FetchCommitAuthorAsync(input.Owner, input.Repo, input.HeadSha, ctx);
			if (string.Equals(commitAuthor, input.BotName, StringComparison.OrdinalIgnoreCase))
			{
				_logger.LogInformation("Skipping: last commit by bot {BotName}", input.BotName);
				return await SetOutputs(PrEvaluationResult.Skipped);
			}
		}

		// Find existing changelog file for this PR (handles all filename strategies)
		var existingFilename = FindExistingChangelog(changelogDir, input.PrNumber);
		var changelogFilePath = existingFilename != null ? $"{changelogDir}/{existingFilename}" : null;

		// An entry file on the PR outranks the description for Impact and Action. Any author's file is checked the same way.
		ChangelogEntry? breakingEntry = null;
		if (changelogFilePath is not null)
		{
			switch (TryReadEntry(changelogFilePath))
			{
				case Loaded<ChangelogEntry> { Value.Type: ChangelogEntryType.BreakingChange } loaded:
					breakingEntry = loaded.Value;
					break;
				case Loaded<ChangelogEntry>:
					break;
				// Whether the file is a breaking change is unknown, so the Impact and Action rules cannot be applied. The gate fails instead of passing on the description.
				case Unreadable<ChangelogEntry> unreadable:
					return await FailUnreadableEntry(collector, input, unreadable, changelogFilePath, defaultBranch, ctx);
			}
		}

		if (
			breakingEntry != null
			&& await EvaluateEntryImpactAction(
				collector,
				input,
				breakingEntry,
				changelogFilePath!,
				changelogDir,
				existingFilename!,
				defaultBranch,
				ctx
			)
		)
			return false;

		// Manual edit detection (only if a file exists)
		if (changelogFilePath != null)
		{
			var fileAuthor = await gitHubPrService.FetchLastFileCommitAuthorAsync(
				input.Owner,
				input.Repo,
				changelogFilePath,
				input.HeadRef,
				ctx
			);
			if (!string.IsNullOrEmpty(fileAuthor) && !string.Equals(fileAuthor, input.BotName, StringComparison.OrdinalIgnoreCase))
			{
				_logger.LogInformation("Skipping: changelog file {File} manually edited by {Author}", changelogFilePath, fileAuthor);
				// The Impact/Action rules passed above. Record a terminal decision so the comment step clears any earlier failure comment.
				if (breakingEntry != null)
					await WriteDecisionMetadataAsync(
						collector,
						input,
						PrEvaluationResult.ManuallyEdited.ToStringFast(true),
						changelogDir: changelogDir,
						changelogFilename: existingFilename,
						defaultBranch: defaultBranch,
						ctx: ctx
					);
				return await SetOutputs(PrEvaluationResult.ManuallyEdited);
			}
		}

		// Label-based skip check
		var skipLabels = CollectExcludeLabels(config.Rules?.Create);
		if (PrInfoProcessor.AreAllProductsBlocked(input.PrLabels, config.Rules?.Create))
		{
			_logger.LogInformation("Skipping: all products blocked by label rules");
			// Without the opt-in no metadata is written for a skip, exactly as before.
			if (input.CommentOnSuccess)
				await WriteDecisionMetadataAsync(
					collector,
					input,
					PrEvaluationResult.Skipped.ToStringFast(true),
					skipLabels: skipLabels,
					defaultBranch: defaultBranch,
					outcome: new ReleaseNoteOutcome
					{
						Included = false,
						Reason = PrInfoProcessor.DescribeBlockedReason(input.PrLabels, config.Rules?.Create)
					},
					ctx: ctx
				);
			return await SetOutputs(PrEvaluationResult.Skipped, skipLabels: skipLabels);
		}

		// Resolve title from PR title only (release note text is never used as title)
		var prTitle = input.PrTitle;
		if (input.StripTitlePrefix)
			prTitle = ChangelogTextUtilities.StripTitlePrefix(prTitle);

		string? description = null;
		if (config.Extract.ReleaseNotes && !string.IsNullOrWhiteSpace(input.PrBody))
		{
			var releaseNote = ReleaseNotesExtractor.FindReleaseNote(input.PrBody);
			if (releaseNote != null)
			{
				description = releaseNote;
				_logger.LogInformation("Using extracted release note as description (length: {Length} characters)", description.Length);
			}
		}

		// Impact/Action are always parsed when the gate is on, regardless of the release-note extraction toggle.
		string? impact = null;
		string? action = null;
		if ((config.Extract.ReleaseNotes || input.RequireImpactAction) && !string.IsNullOrWhiteSpace(input.PrBody))
		{
			impact = ReleaseNotesExtractor.FindImpact(input.PrBody);
			action = ReleaseNotesExtractor.FindAction(input.PrBody);
		}

		var title = prTitle;

		if (string.IsNullOrWhiteSpace(title))
		{
			_logger.LogWarning("PR has no title after processing");
			collector.EmitError(string.Empty, "PR has no title. Cannot generate a changelog entry.");
			_ = await SetOutputs(PrEvaluationResult.NoTitle);
			return false;
		}

		var resolution = PrLabelResolver.Resolve(input.PrLabels, config);
		var resolvedType = resolution.Type;
		var ambiguousTypeLabels = resolution.AmbiguousTypeLabels;
		var resolvedProducts = resolution.Products;
		var productLabelTable = resolution.ProductLabelTable;
		var areaLabelTable = resolution.AreaLabelTable;

		if (ambiguousTypeLabels != null)
		{
			_logger.LogInformation("Multiple type labels found on PR: {Labels}", ambiguousTypeLabels);
			collector.EmitError(string.Empty, $"Multiple type labels found: {ambiguousTypeLabels}. Remove all but one.");
			_ = await SetOutputs(PrEvaluationResult.NoLabel, skipLabels: skipLabels);
			await WriteDecisionMetadataAsync(
				collector,
				input,
				"no-label",
				ambiguousTypeLabels: ambiguousTypeLabels,
				skipLabels: skipLabels,
				defaultBranch: defaultBranch,
				ctx: ctx
			);
			return false;
		}

		if (resolution.ProductAssignment == ProductAssignment.FromLabels)
			_logger.LogInformation("Mapped PR labels to products: {Products}", resolvedProducts);
		else if (resolution.ProductAssignment == ProductAssignment.SingleConfigured)
			_logger.LogInformation("Single product configured; assigning implicitly: {Products}", resolvedProducts);

		if (resolvedType == null)
		{
			_logger.LogInformation("No type label found on PR");
			var noTypeLabelTable = BuildLabelTable(config.LabelToType);
			var typeLabels = config.LabelToType is { Count: > 0 } ? string.Join(", ", config.LabelToType.Keys) : "(none configured)";
			var skipHint = skipLabels != null ? $" To skip changelog generation add one of: {skipLabels}." : "";
			collector.EmitError(
				string.Empty,
				$"No matching changelog type label found on this PR. Add one of the following labels: {typeLabels}.{skipHint}"
			);
			_ = await SetOutputs(
				PrEvaluationResult.NoLabel,
				title,
				resolvedDescription: description,
				labelTable: noTypeLabelTable,
				productLabelTable: productLabelTable,
				skipLabels: skipLabels,
				areaLabelTable: areaLabelTable
			);
			await WriteDecisionMetadataAsync(
				collector,
				input,
				"no-label",
				labelTable: BuildLabelKeys(config.LabelToType),
				productLabelTable: productLabelTable,
				areaLabelTable: areaLabelTable,
				skipLabels: skipLabels,
				defaultBranch: defaultBranch,
				ctx: ctx
			);
			return false;
		}

		// A product label is required and none matched (several products are configured without defaults, or
		// pivot.required lists products), or pivot.required lists areas and no area label matched. Surface this as a
		// missing-label failure so the contributor sees an actionable hint instead of a hard error later in the workflow.
		if (resolution.MissingProduct || resolution.MissingArea)
		{
			if (resolution.MissingProduct)
			{
				_logger.LogInformation("No matching product label on PR");
				var productLabels = config.LabelToProducts is { Count: > 0 }
					? string.Join(", ", config.LabelToProducts.Keys)
					: "(none configured)";
				collector.EmitError(
					string.Empty,
					$"No matching product label found on this PR. Add one of the following labels: {productLabels}."
				);
			}

			if (resolution.MissingArea)
			{
				_logger.LogInformation("No matching area label on PR");
				collector.EmitError(string.Empty, AreaResolution.MissingAreaLabelMessage("this PR", config));
			}

			var missingProductTable = resolution.MissingProduct ? productLabelTable : null;
			_ = await SetOutputs(
				PrEvaluationResult.NoLabel,
				title,
				resolvedDescription: description,
				productLabelTable: missingProductTable,
				skipLabels: skipLabels,
				areaLabelTable: areaLabelTable
			);
			await WriteDecisionMetadataAsync(
				collector,
				input,
				"no-label",
				productLabelTable: missingProductTable,
				areaLabelTable: areaLabelTable,
				skipLabels: skipLabels,
				defaultBranch: defaultBranch,
				ctx: ctx
			);
			return false;
		}

		// Impact/Action gate: breaking changes must describe who is affected and what to do about it.
		// An entry file already covered Impact and Action above, so the description is only checked when there is none.
		if (input.RequireImpactAction && breakingEntry == null && resolvedType == ChangelogEntryType.BreakingChange.ToStringFast(true))
		{
			var missing = new List<string>();
			if (string.IsNullOrWhiteSpace(impact))
				missing.Add("impact");
			if (string.IsNullOrWhiteSpace(action))
				missing.Add("action");

			if (missing.Count > 0)
			{
				var missingSections = string.Join(",", missing);
				var missingHeadings = string.Join(" and ", missing.Select(m => $"`## {(m == "impact" ? "Impact" : "Action")}`"));
				_logger.LogInformation("Breaking-change PR #{PrNumber} is missing sections: {Sections}", input.PrNumber, missingSections);
				collector.EmitError(
					string.Empty,
					$"Breaking-change PR #{input.PrNumber} is missing {missingHeadings} in the PR description. " +
						"Add the section(s) so the release notes can tell users who is affected and what to do."
				);
				_ = await SetOutputs(
					PrEvaluationResult.MissingImpactAction,
					title,
					resolvedType,
					resolvedDescription: description,
					resolvedProducts: resolvedProducts,
					resolvedImpact: impact,
					resolvedAction: action
				);
				await WriteDecisionMetadataAsync(
					collector,
					input,
					"missing-impact-action",
					missingSections: missingSections,
					defaultBranch: defaultBranch,
					ctx: ctx
				);
				return false;
			}
		}

		// Entry-required gate: fail when the flag is set and no file exists for this PR
		if (input.RequireChangelogFile && existingFilename == null)
		{
			var expectedPath = $"{changelogDir}/{input.PrNumber}.yaml";
			_logger.LogInformation("Missing changelog file for PR #{PrNumber}; require-changelog-file is set", input.PrNumber);
			collector.EmitError(
				string.Empty,
				$"No changelog entry file found for PR #{input.PrNumber}. " + $"Expected: {expectedPath}. " +
					"Add a changelog entry file to the PR or disable the require-changelog-file gate."
			);
			_ = await SetOutputs(PrEvaluationResult.MissingEntry, changelogDir: changelogDir);
			// Resolve products for the missing-entry snippet: prefer label-resolved; fall back to repo lookup.
			var missingEntryProducts = resolvedProducts ?? ResolveProductsFromRepo(input.Repo);
			// Write metadata so the comment step can render a missing-entry body.
			await WriteDecisionMetadataAsync(
				collector,
				input,
				"missing-entry",
				changelogDir: changelogDir,
				defaultBranch: defaultBranch,
				resolvedProducts: missingEntryProducts,
				ctx: ctx
			);
			return false;
		}

		_logger.LogInformation(
			"PR evaluation complete: title={Title}, type={Type}, products={Products}, existingFile={File}",
			title,
			resolvedType,
			resolvedProducts,
			existingFilename
		);
		await WriteDecisionMetadataAsync(
			collector,
			input,
			ProceedStatus,
			changelogDir: changelogDir,
			changelogFilename: existingFilename,
			skipLabels: skipLabels,
			defaultBranch: defaultBranch,
			resolvedType: resolvedType,
			// Only values scraped from the description are echoed. With an entry file, the file is the source.
			impact: existingFilename == null ? impact : null,
			action: existingFilename == null ? action : null,
			outcome: new ReleaseNoteOutcome
			{
				Included = true,
				Type = resolvedType,
				Products = resolvedProducts,
				Areas = ResolveAreas(input.PrLabels, config)
			},
			ctx: ctx
		);
		return await SetOutputs(
			PrEvaluationResult.Success,
			title,
			resolvedType,
			resolvedDescription: description,
			resolvedProducts: resolvedProducts,
			productLabelTable: productLabelTable,
			changelogDir: changelogDir,
			existingFilename: existingFilename,
			resolvedImpact: impact,
			resolvedAction: action,
			// Kept apart from the description-derived values: changelog add discards those when extraction is disabled,
			// but must never lose what the entry file already holds.
			resolvedEntryImpact: breakingEntry?.Impact,
			resolvedEntryAction: breakingEntry?.Action
		);
	}

	/// <summary>
	/// Applies the Impact/Action rules when the PR has a breaking-change changelog entry file. The file outranks the description:
	/// a section in the description must match the file's field exactly, otherwise the PR has two sources and fails.
	/// <see cref="EvaluatePrArguments.RequireImpactAction"/> then enforces that the file sets both fields.
	/// Returns <c>true</c> when the evaluation failed and outputs are already set.
	/// </summary>
	private async Task<bool> EvaluateEntryImpactAction(
		IDiagnosticsCollector collector,
		EvaluatePrArguments input,
		ChangelogEntry entry,
		string entryPath,
		string changelogDir,
		string entryFilename,
		string defaultBranch,
		Cancel ctx
	)
	{
		var breaking = ChangelogEntryType.BreakingChange.ToStringFast(true);
		var bodyImpact = ReleaseNotesExtractor.FindImpact(input.PrBody);
		var bodyAction = ReleaseNotesExtractor.FindAction(input.PrBody);

		var conflicting = new List<string>();
		if (bodyImpact != null && !SameText(bodyImpact, entry.Impact))
			conflicting.Add("impact");
		if (bodyAction != null && !SameText(bodyAction, entry.Action))
			conflicting.Add("action");

		if (conflicting.Count > 0)
		{
			var conflictingSections = string.Join(",", conflicting);
			_logger.LogInformation(
				"PR #{PrNumber}: {Sections} in the description differ from entry file {File}",
				input.PrNumber,
				conflictingSections,
				entryFilename
			);
			var headings = string.Join(" and ", conflicting.Select(c => $"`## {(c == "impact" ? "Impact" : "Action")}`"));
			collector.EmitError(
				string.Empty,
				$"Breaking-change PR #{input.PrNumber} has {headings} in the PR description that differ from the changelog entry file ({entryPath}). " +
					"Keep Impact and Action in one place, or make the description match the entry file exactly."
			);
			_ = await SetOutputs(
				PrEvaluationResult.ConflictingImpactAction,
				resolvedType: breaking,
				changelogDir: changelogDir,
				existingFilename: entryFilename
			);
			await WriteDecisionMetadataAsync(
				collector,
				input,
				"conflicting-impact-action",
				changelogDir: changelogDir,
				changelogFilename: entryFilename,
				defaultBranch: defaultBranch,
				conflictingSections: conflictingSections,
				ctx: ctx
			);
			return true;
		}

		var missing = new List<string>();
		if (string.IsNullOrWhiteSpace(entry.Impact))
			missing.Add("impact");
		if (string.IsNullOrWhiteSpace(entry.Action))
			missing.Add("action");

		if (!input.RequireImpactAction || missing.Count == 0)
			return false;

		var missingSections = string.Join(",", missing);
		_logger.LogInformation("Entry file {File} is missing sections: {Sections}", entryFilename, missingSections);
		collector.EmitError(
			string.Empty,
			$"Breaking-change changelog entry file {entryPath} is missing {string.Join(" and ", missing.Select(m => $"`{m}:`"))}. " +
				"Add the field(s) so the release notes can tell users who is affected and what to do."
		);
		_ = await SetOutputs(
			PrEvaluationResult.MissingImpactAction,
			resolvedType: breaking,
			changelogDir: changelogDir,
			existingFilename: entryFilename
		);
		await WriteDecisionMetadataAsync(
			collector,
			input,
			"missing-impact-action",
			changelogDir: changelogDir,
			changelogFilename: entryFilename,
			defaultBranch: defaultBranch,
			missingSections: missingSections,
			ctx: ctx
		);
		return true;
	}

	private async Task<bool> FailUnreadableEntry(
		IDiagnosticsCollector collector,
		EvaluatePrArguments input,
		Unreadable<ChangelogEntry> unreadable,
		string entryPath,
		string defaultBranch,
		Cancel ctx
	)
	{
		var reason = string.Join(" ", unreadable.Findings.Select(f => f.Message.Split('\n')[0].Trim()));
		var message = $"The changelog entry file {entryPath} could not be read: {reason} "
			+ "Fix the file so it is valid YAML with the entry fields, then push again. Until it can be read, the check cannot tell whether this PR is a breaking change.";
		collector.EmitError(entryPath, message);

		var filename = _fileSystem.Path.GetFileName(entryPath);
		var changelogDir = _fileSystem.Path.GetDirectoryName(entryPath)?.Replace('\\', '/') ?? string.Empty;
		_ = await SetOutputs(PrEvaluationResult.UnreadableEntry, changelogDir: changelogDir, existingFilename: filename);
		await WriteDecisionMetadataAsync(
			collector,
			input,
			PrEvaluationResult.UnreadableEntry.ToStringFast(true),
			changelogDir: changelogDir,
			changelogFilename: filename,
			defaultBranch: defaultBranch,
			entryFindings: [new EntryFinding { File = entryPath, Severity = "Error", Message = message }],
			ctx: ctx
		);
		return false;
	}

	private static bool SameText(string? a, string? b) => string.Equals(Normalize(a), Normalize(b), StringComparison.Ordinal);

	private static string Normalize(string? value) => (value ?? string.Empty).Replace("\r\n", "\n").Trim();

	private LoadResult<ChangelogEntry> TryReadEntry(string entryPath)
	{
		try
		{
			return new Loaded<ChangelogEntry>(ReleaseNotesSerialization.DeserializeEntry(_fileSystem.File.ReadAllText(entryPath)), []);
		}
		catch (Exception ex) when (ex is YamlException or IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "Could not read changelog entry file {File}", entryPath);
			return new Unreadable<ChangelogEntry>([new Diagnostic { Severity = Severity.Warning, File = entryPath, Message = ex.Message }]);
		}
	}

	/// <summary>The changelog validate output value when evaluation succeeds and generation should proceed.</summary>
	internal const string ProceedStatus = "proceed";

	/// <summary>
	/// Writes <see cref="GithubDecisionMetadata"/> when running on CI.
	/// No-ops when <c>GITHUB_ACTIONS</c> is unset or <c>PrNumber</c> is zero (local runs).
	/// Failures are logged as warnings; they never affect the command exit code.
	/// </summary>
	private static string? ResolveAreas(string[] prLabels, ChangelogConfiguration config)
	{
		if (config.LabelToAreas is not { Count: > 0 })
			return null;
		var areas = PrInfoProcessor.MapLabelsToAreas(prLabels, config.LabelToAreas);
		return areas.Count > 0 ? string.Join(", ", areas) : null;
	}

	private async Task WriteDecisionMetadataAsync(
		IDiagnosticsCollector collector,
		EvaluatePrArguments input,
		string status,
		Cancel ctx,
		string? labelTable = null,
		string? productLabelTable = null,
		string? areaLabelTable = null,
		string? skipLabels = null,
		string? changelogDir = null,
		string? changelogFilename = null,
		string? ambiguousTypeLabels = null,
		string? defaultBranch = null,
		string? resolvedProducts = null,
		string? missingSections = null,
		string? conflictingSections = null,
		string? resolvedType = null,
		string? impact = null,
		string? action = null,
		ReleaseNoteOutcome? outcome = null,
		List<EntryFinding>? entryFindings = null
	)
	{
		if (env?.IsRunningOnCI != true || input.PrNumber <= 0)
			return;

		var metadata = new GithubDecisionMetadata
		{
			Gate = ValidationGate.File,
			PrNumber = input.PrNumber,
			HeadRef = input.HeadRef,
			HeadSha = input.HeadSha,
			Status = status,
			IsFork = input.IsFork,
			CanCommit = input.CanCommit,
			MaintainerCanModify = input.MaintainerCanModify,
			HeadRepo = input.HeadRepo,
			LabelTable = labelTable,
			ProductLabelTable = productLabelTable,
			AreaLabelTable = areaLabelTable,
			SkipLabels = skipLabels,
			ChangelogDir = changelogDir,
			ChangelogFilename = changelogFilename,
			AmbiguousTypeLabels = ambiguousTypeLabels,
			DefaultBranch = defaultBranch,
			ResolvedProducts = resolvedProducts,
			MissingSections = missingSections,
			ConflictingSections = conflictingSections,
			ResolvedType = resolvedType,
			Impact = impact,
			Action = action,
			CommentOnSuccess = input.CommentOnSuccess,
			Outcome = input.CommentOnSuccess ? outcome : null,
			EntryFindings = entryFindings
		};
		await _metadataWriter.WriteAsync(collector, metadata, ctx);
	}

	private string? ResolveProductsFromRepo(string repo)
	{
		var matched = configurationContext.Catalog.Products.GetProductsByRepositoryName(repo);
		return matched.Count switch
		{
			0 => null,
			1 => matched[0].Id,
			_ => string.Join(", ", matched.Select(p => p.Id))
		};
	}

	private async Task<bool> SetOutputs(
		PrEvaluationResult status,
		string? resolvedTitle = null,
		string? resolvedType = null,
		string? resolvedDescription = null,
		string? resolvedProducts = null,
		string? labelTable = null,
		string? productLabelTable = null,
		string? changelogDir = null,
		string? existingFilename = null,
		string? skipLabels = null,
		string? resolvedImpact = null,
		string? resolvedAction = null,
		string? resolvedEntryImpact = null,
		string? resolvedEntryAction = null,
		string? areaLabelTable = null
	)
	{
		var statusString = status == PrEvaluationResult.Success ? ProceedStatus : status.ToStringFast(true);

		var shouldGenerate = status == PrEvaluationResult.Success;

		await coreService.SetOutputAsync("status", statusString);
		await coreService.SetOutputAsync("should-generate", shouldGenerate ? "true" : "false");

		// All PR-derived outputs flow through OutputSanitizer to strip
		// control characters and enforce per-field length caps before they
		// cross the GITHUB_OUTPUT boundary. See elastic/docs-eng-team#491.
		if (resolvedTitle != null)
			await coreService.SetOutputAsync("title", OutputSanitizer.SanitizeForOutput(resolvedTitle, OutputSanitizer.TitleMaxLength));
		if (resolvedDescription != null)
			await coreService.SetOutputAsync(
				"description",
				OutputSanitizer.SanitizeForOutput(resolvedDescription, OutputSanitizer.DescriptionMaxLength)
			);
		if (resolvedImpact != null)
			await coreService.SetOutputAsync(
				"impact",
				OutputSanitizer.SanitizeForOutput(resolvedImpact, OutputSanitizer.DescriptionMaxLength)
			);
		if (resolvedAction != null)
			await coreService.SetOutputAsync(
				"action",
				OutputSanitizer.SanitizeForOutput(resolvedAction, OutputSanitizer.DescriptionMaxLength)
			);
		if (!string.IsNullOrWhiteSpace(resolvedEntryImpact))
			await coreService.SetOutputAsync(
				"entry-impact",
				OutputSanitizer.SanitizeForOutput(resolvedEntryImpact, OutputSanitizer.DescriptionMaxLength)
			);
		if (!string.IsNullOrWhiteSpace(resolvedEntryAction))
			await coreService.SetOutputAsync(
				"entry-action",
				OutputSanitizer.SanitizeForOutput(resolvedEntryAction, OutputSanitizer.DescriptionMaxLength)
			);
		if (resolvedType != null)
			await coreService.SetOutputAsync("type", OutputSanitizer.SanitizeForOutput(resolvedType, OutputSanitizer.TypeMaxLength));
		if (resolvedProducts != null)
			await coreService.SetOutputAsync(
				"products",
				OutputSanitizer.SanitizeForOutput(resolvedProducts, OutputSanitizer.LabelsMaxLength)
			);
		if (labelTable != null)
			await coreService.SetOutputAsync(
				"label-table",
				OutputSanitizer.SanitizeForOutput(labelTable, OutputSanitizer.LabelTableMaxLength)
			);
		if (productLabelTable != null)
			await coreService.SetOutputAsync(
				"product-label-table",
				OutputSanitizer.SanitizeForOutput(productLabelTable, OutputSanitizer.LabelTableMaxLength)
			);
		if (areaLabelTable != null)
			await coreService.SetOutputAsync(
				"area-label-table",
				OutputSanitizer.SanitizeForOutput(areaLabelTable, OutputSanitizer.LabelTableMaxLength)
			);
		if (changelogDir != null)
			await coreService.SetOutputAsync(
				"changelog-dir",
				OutputSanitizer.SanitizeForOutput(changelogDir, OutputSanitizer.PathMaxLength)
			);
		if (existingFilename != null)
			await coreService.SetOutputAsync(
				"existing-changelog-filename",
				OutputSanitizer.SanitizeForOutput(existingFilename, OutputSanitizer.PathMaxLength)
			);
		if (skipLabels != null)
			await coreService.SetOutputAsync("skip-labels", OutputSanitizer.SanitizeForOutput(skipLabels, OutputSanitizer.LabelsMaxLength));

		return true;
	}

	/// <summary>
	/// Collects all exclude-mode labels from global and per-product create rules.
	/// Returns a comma-separated string of unique labels, or null when none are configured.
	/// </summary>
	internal static string? CollectExcludeLabels(CreateRules? createRules)
	{
		if (createRules == null)
			return null;

		var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		if (createRules is { Mode: FieldMode.Exclude, Labels.Count: > 0 })
		{
			foreach (var label in createRules.Labels)
				_ = labels.Add(label);
		}

		if (createRules.ByProduct is { Count: > 0 })
		{
			foreach (var (_, productRules) in createRules.ByProduct)
			{
				if (productRules is { Mode: FieldMode.Exclude, Labels.Count: > 0 })
				{
					foreach (var label in productRules.Labels)
						_ = labels.Add(label);
				}
			}
		}

		return labels.Count > 0 ? string.Join(",", labels) : null;
	}

	/// <summary>
	/// Finds an existing changelog file for the given PR in the changelog directory: named for the PR (`<pr>.yaml`, `<pr>.yml`, `<pr>-<name>.yml`) or referencing it in its content.
	/// Returns the filename (not the full path) if found, or null.
	/// </summary>
	internal string? FindExistingChangelog(string changelogDir, int prNumber)
	{
		if (!_fileSystem.Directory.Exists(changelogDir))
			return null;

		foreach (var spelling in ChangelogFileName.Spellings(prNumber.ToString(CultureInfo.InvariantCulture)))
		{
			if (_fileSystem.File.Exists(_fileSystem.Path.Join(changelogDir, spelling)))
				return spelling;
		}

		var yamlFiles = _fileSystem
			.Directory
			.GetFiles(changelogDir, "*.yaml")
			.Concat(_fileSystem.Directory.GetFiles(changelogDir, "*.yml"))
			.ToList();

		// A file named for the PR counts even when its name carries a suffix, as in `<pr>-<name>.yml`.
		var named = yamlFiles.Select(_fileSystem.Path.GetFileName).FirstOrDefault(
			name => ChangelogFileName.Parse(name!) is EntryFile entry && entry.PrNumber == prNumber
		);
		if (named is not null)
			return named;

		var prString = prNumber.ToString(CultureInfo.InvariantCulture);
		foreach (var filePath in yamlFiles)
		{
			var content = _fileSystem.File.ReadAllText(filePath);
			if (ContentReferencesPr(content, prString))
				return _fileSystem.Path.GetFileName(filePath);
		}

		return null;
	}

	internal static bool ContentReferencesPr(string content, string prNumber) =>
		content.Contains($"/pull/{prNumber}", StringComparison.Ordinal)
			|| content.Contains($"- \"{prNumber}\"", StringComparison.Ordinal)
			|| content.Contains($"- '{prNumber}'", StringComparison.Ordinal);

	internal static string BuildLabelTable(IReadOnlyDictionary<string, string>? labelToType) =>
		ChangelogTableRenderers.BuildLabelTable(labelToType);

	internal static string BuildLabelKeys(IReadOnlyDictionary<string, string>? labelToType) =>
		ChangelogTableRenderers.BuildLabelKeys(labelToType);

	internal static string BuildProductLabelTable(IReadOnlyDictionary<string, string>? labelToProducts) =>
		ChangelogTableRenderers.BuildProductLabelTable(labelToProducts);

	internal static string BuildMappingTable(IReadOnlyDictionary<string, string>? mapping, string keyHeader, string valueHeader) =>
		ChangelogTableRenderers.BuildMappingTable(mapping, keyHeader, valueHeader);
}
