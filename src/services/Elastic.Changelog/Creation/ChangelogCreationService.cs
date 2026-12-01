// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.GitHub;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.Inference;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Creation;

/// <summary>
/// Arguments for the CreateChangelog method
/// </summary>
public record CreateChangelogArguments
{
	public string? Title { get; init; }
	public string? Type { get; init; }
	public required IReadOnlyList<ProductArgument> Products { get; init; }
	public string? Subtype { get; init; }
	public string[]? Areas { get; init; }
	public string[]? Prs { get; init; }
	public string? Owner { get; init; }
	public string? Repo { get; init; }
	public string[]? Issues { get; init; }
	public string? Description { get; init; }
	public string? Impact { get; init; }
	public string? Action { get; init; }

	/// <summary>Impact held by an existing entry file, from <c>CHANGELOG_ENTRY_IMPACT</c>. Unlike <see cref="Impact"/> it survives disabled extraction.</summary>
	public string? CiEntryImpact { get; init; }

	/// <summary>Action held by an existing entry file, from <c>CHANGELOG_ENTRY_ACTION</c>. See <see cref="CiEntryImpact"/>.</summary>
	public string? CiEntryAction { get; init; }
	public string? FeatureId { get; init; }
	public bool? Highlight { get; init; }
	public string? Output { get; init; }
	public string? Config { get; init; }
	public bool UsePrNumber { get; init; }
	public bool? StripTitlePrefix { get; init; }
	/// <summary>
	/// Whether to extract release note text from PR/issue descriptions for the entry description. null = use config default.
	/// </summary>
	public bool? ExtractReleaseNotes { get; init; }

	/// <summary>null and true both mean enabled; only explicit false disables extraction.</summary>
	public bool ExtractionDisabled => ExtractReleaseNotes == false;

	/// <summary>
	/// Whether to extract linked issues/PRs from PR/issue body. null = use config default.
	/// </summary>
	public bool? ExtractIssues { get; init; }

	/// <summary>
	/// When true, omit schema reference comments from generated YAML files.
	/// </summary>
	public bool Concise { get; init; }

	/// <summary>
	/// When true, a failure to fetch any PR or issue from GitHub during bulk creation is treated as
	/// an error (non-zero exit) instead of a warning. Use in CI to fail fast when a missing or
	/// unauthorized GITHUB_TOKEN would otherwise silently produce unfiltered, title-less changelogs.
	/// </summary>
	public bool StrictFetch { get; init; }

	public bool IsNote { get; init; }
	public string? NoteName { get; init; }
}

/// <summary>
/// Service for creating changelog entries
/// </summary>
public class ChangelogCreationService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	IChangelogFileSystem fileSystem,
	IGitHubPrService? githubPrService = null,
	IEnvironmentVariables? env = null,
	CdnChangelogFetcher? releaseStatusFetcher = null
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogCreationService>();
	private readonly ChangelogConfigurationLoader _configLoader = new(logFactory, configurationContext, fileSystem);
	private readonly CreateChangelogArgumentsValidator _validator = new(
		configurationContext,
		logFactory.CreateLogger<CreateChangelogArgumentsValidator>()
	);
	private readonly PrInfoProcessor _prProcessor = new(githubPrService, logFactory.CreateLogger<PrInfoProcessor>());
	private readonly IssueInfoProcessor _issueProcessor = new(githubPrService, logFactory.CreateLogger<IssueInfoProcessor>());
	private readonly ChangelogFileWriter _fileWriter = new(fileSystem, logFactory.CreateLogger<ChangelogFileWriter>());
	private readonly ProductInferService _productInferService = new(configurationContext.ProductsConfiguration);

	public async Task<bool> CreateChangelog(IDiagnosticsCollector collector, CreateChangelogArguments input, Cancel ctx)
	{
		try
		{
			var cliDescription = input.Description;
			var cliImpact = input.Impact;
			var cliAction = input.Action;
			input = EnrichFromCI(input);

			// Load changelog configuration
			var config = await _configLoader.LoadChangelogConfiguration(collector, input.Config, ctx);
			if (config == null)
			{
				collector.EmitError(string.Empty, "Failed to load changelog configuration");
				return false;
			}

			// Apply config defaults to input (for extract_release_notes, extract_issues)
			input = ApplyConfigDefaults(input, config);

			// When extraction is disabled (by CLI or config), discard any CI-injected description, impact, and action
			// that originated from evaluate-pr's extraction.
			input = DropCiExtractedFieldsWhenDisabled(input, cliDescription, cliImpact, cliAction);

			// CLI-supplied products must not carry versions; fail before any GitHub fetches.
			if (input.Products.Count > 0 && !_validator.ValidateNoVersionTarget(collector, input))
				return false;

			// Multiple PRs: one changelog per PR (--use-pr-number uses PR number as each filename)
			if (input.Prs != null && input.Prs.Length > 1)
				return await CreateChangelogsForMultiplePrsAsync(collector, input, config, ctx);

			// Issues-only flow: derive from GitHub issues when no PRs
			if (input.Issues is { Length: > 0 } && (input.Prs == null || input.Prs.Length == 0))
			{
				// If all required fields are already provided, no GitHub derivation is needed.
				// Create a single changelog file with all issues recorded as metadata.
				var titleProvided = !string.IsNullOrWhiteSpace(input.Title);
				var typeProvided = !string.IsNullOrWhiteSpace(input.Type);
				// A configuration that requires a product label still needs the issue: its labels name the product.
				var productsProvided = input.Products.Count > 0 || !ProductResolution.RequiresProductLabel(config);
				var areasProvided = input.Areas is { Length: > 0 } || !AreaResolution.RequiresAreaLabel(config);
				if (titleProvided && typeProvided && productsProvided && areasProvided)
					return await CreateSingleChangelogAsync(collector, input, config, ctx);

				if (input.Issues.Length > 1)
					return await CreateChangelogsForMultipleIssuesAsync(collector, input, config, ctx);
				return await CreateSingleChangelogFromIssueAsync(collector, input, config, ctx);
			}

			// Single PR or no PR - use existing logic
			return await CreateSingleChangelogAsync(collector, input, config, ctx);
		}
		catch (IOException ioEx)
		{
			collector.EmitError(string.Empty, $"IO error creating changelog: {ioEx.Message}", ioEx);
			return false;
		}
		catch (UnauthorizedAccessException uaEx)
		{
			collector.EmitError(string.Empty, $"Access denied creating changelog: {uaEx.Message}", uaEx);
			return false;
		}
	}

	public async Task<bool> CreateNote(IDiagnosticsCollector collector, CreateChangelogArguments input, Cancel ctx)
	{
		try
		{
			var cliDescription = input.Description;
			var cliImpact = input.Impact;
			var cliAction = input.Action;
			input = EnrichFromCI(input);

			var config = await _configLoader.LoadChangelogConfiguration(collector, input.Config, ctx);
			if (config == null)
			{
				collector.EmitError(string.Empty, "Failed to load changelog configuration");
				return false;
			}

			input = ApplyConfigDefaults(input, config);

			// Mirror CreateChangelog: discard CI-injected description, impact, and action when extraction is disabled
			input = DropCiExtractedFieldsWhenDisabled(input, cliDescription, cliImpact, cliAction);

			// Validate PR citation format (same rule as `add`: numeric refs require --owner/--repo)
			if (input.Prs is { Length: > 1 })
			{
				if (!_validator.ValidateMultiplePrFormat(collector, input.Prs, input.Owner, input.Repo))
					return false;
			}
			else if (!_validator.ValidatePrFormat(collector, input.Prs?.FirstOrDefault(), input.Owner, input.Repo))
				return false;

			// Validate issue citation format
			if (input.Issues is { Length: > 1 })
			{
				if (!_validator.ValidateMultipleIssueFormat(collector, input.Issues, input.Owner, input.Repo))
					return false;
			}
			else if (!_validator.ValidateIssueFormat(collector, input.Issues?.FirstOrDefault(), input.Owner, input.Repo))
				return false;

			if (!_validator.ValidateRequiredFields(collector, input, prFetchFailed: false))
				return false;

			if (!_validator.ValidateNoteProducts(collector, input))
				return false;

			if (!_validator.ValidateAgainstConfiguration(collector, input, config))
				return false;

			var written = await _fileWriter.WriteNoteAsync(input, config, ctx);
			if (written && releaseStatusFetcher is not null)
				await ReportNoteReleaseStatusAsync(collector, input, releaseStatusFetcher, ctx);
			return written;
		}
		catch (IOException ioEx)
		{
			collector.EmitError(string.Empty, $"IO error creating note: {ioEx.Message}", ioEx);
			return false;
		}
		catch (UnauthorizedAccessException uaEx)
		{
			collector.EmitError(string.Empty, $"Access denied creating note: {uaEx.Message}", uaEx);
			return false;
		}
	}

	/// <summary>
	/// Tells the author, per product and version, whether a bundle for that release is published or still to come.
	/// Purely informational: an unreachable registry or a misconfigured CDN URL never fails note creation, but it is reported.
	/// The registry is read once per product, however many versions the note lists.
	/// </summary>
	private static async Task ReportNoteReleaseStatusAsync(
		IDiagnosticsCollector collector,
		CreateChangelogArguments input,
		CdnChangelogFetcher fetcher,
		Cancel ctx
	)
	{
		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
		{
			collector.EmitHint(
				string.Empty,
				$"Couldn't check whether the releases are published: {AmendMessages.BadCdnSetting()} The note is still created."
			);
			return;
		}

		// A product can appear in several --products arguments: group them, so its registry is read once and each release gets one hint.
		var versionsByProduct = input
			.Products
			.Where(p => !string.IsNullOrWhiteSpace(p.Product))
			.GroupBy(p => p.Product!, StringComparer.Ordinal)
			.Select(g => (Product: g.Key, Versions: g.SelectMany(p => p.Versions).Distinct(StringComparer.Ordinal).ToList()))
			.Where(g => g.Versions.Count > 0)
			.ToList();

		// The version names the release; the product is added only when the note covers more than one.
		var withProduct = versionsByProduct.Count > 1;
		foreach (var (product, versions) in versionsByProduct)
		{
			var statuses = await fetcher.GetVersionStatusesAsync(baseUri, product, versions, ctx).ConfigureAwait(false);
			foreach (var (version, status) in statuses)
				collector.EmitHint(string.Empty, DescribeReleaseStatus(withProduct ? $"{product} {version}" : version, status));
		}
	}

	private static string DescribeReleaseStatus(string release, ReleaseStatus status) => status switch
	{
		Published =>
			$"{release} is already released. Once this note is uploaded it's added to the published {release} release notes, unless those were written by hand.",
		NotPublished => $"{release} isn't released yet. The note will be included in its release notes.",
		RegistryUnavailable unavailable =>
			$"Couldn't check whether {release} is released because {unavailable.Reason}. This doesn't stop the note from being created.",
		_ => $"Couldn't check whether {release} is released. This doesn't stop the note from being created."
	};

	/// <summary>
	/// Writes a single changelog from fully populated fields without GitHub fetches or splitting
	/// multi-PR inputs into one file per PR. Used by <c>changelog unpack</c> so a shipped bundle
	/// entry round-trips as one add-shaped file.
	/// </summary>
	public async Task<bool> CreatePreparedChangelog(IDiagnosticsCollector collector, CreateChangelogArguments input, Cancel ctx)
	{
		try
		{
			var config = await _configLoader.LoadChangelogConfiguration(collector, input.Config, ctx);
			if (config == null)
			{
				collector.EmitError(string.Empty, "Failed to load changelog configuration");
				return false;
			}

			input = ApplyConfigDefaults(input, config) with { ExtractReleaseNotes = false, ExtractIssues = false };

			if (input.Prs is { Length: > 1 })
			{
				if (!_validator.ValidateMultiplePrFormat(collector, input.Prs, input.Owner, input.Repo))
					return false;
			}
			else if (!_validator.ValidatePrFormat(collector, input.Prs?.FirstOrDefault(), input.Owner, input.Repo))
				return false;

			if (input.Issues is { Length: > 1 })
			{
				if (!_validator.ValidateMultipleIssueFormat(collector, input.Issues, input.Owner, input.Repo))
					return false;
			}
			else if (!_validator.ValidateIssueFormat(collector, input.Issues?.FirstOrDefault(), input.Owner, input.Repo))
				return false;

			return await WriteValidatedChangelog(collector, input, config, ctx);
		}
		catch (IOException ioEx)
		{
			collector.EmitError(string.Empty, $"IO error creating changelog: {ioEx.Message}", ioEx);
			return false;
		}
		catch (UnauthorizedAccessException uaEx)
		{
			collector.EmitError(string.Empty, $"Access denied creating changelog: {uaEx.Message}", uaEx);
			return false;
		}
	}

	internal static CreateChangelogArguments ApplyConfigDefaults(CreateChangelogArguments input, ChangelogConfiguration config) =>
		// Filename strategy is always Pr now; UsePrNumber is kept for backward compat but is effectively always true.
		input with
		{
			ExtractReleaseNotes = input.ExtractReleaseNotes ?? config.Extract.ReleaseNotes,
			ExtractIssues = input.ExtractIssues ?? config.Extract.Issues,
			StripTitlePrefix = input.StripTitlePrefix ?? config.Extract.StripTitlePrefix,
			UsePrNumber = true
		};

	/// <summary>
	/// Infers products from configuration defaults or repository name.
	/// </summary>
	private IReadOnlyList<ProductArgument>? InferProducts(ProductsConfig? productsConfig, string? repoName)
	{
		// First, try config defaults
		if (productsConfig?.Default is { Count: > 0 })
		{
			var products = productsConfig
				.Default
				.Select(d => new ProductArgument { Product = d.Product, Lifecycle = d.Lifecycle })
				.ToList();
			_logger.LogInformation(
				"Using default products from config: {Products}",
				string.Join(", ", products.Select(p => $"{p.Product} ({p.Lifecycle})"))
			);
			return products;
		}

		// Second, try inference from the --repo argument (or bundle.repo from config)
		if (repoName == null)
		{
			_logger.LogDebug("Could not infer product: no repo name available");
			return null;
		}

		var candidates = _productInferService.InferProductsFromRepository(repoName);
		if (candidates.Count == 0)
		{
			_logger.LogDebug("Could not infer product from repository '{Repo}'", repoName);
			return null;
		}

		// When the repo maps to multiple products (e.g., elastic/cloud → cloud-hosted/cloud-serverless/cloud-enterprise),
		// intersect with products.available to narrow to one. If still ambiguous, don't infer — ask the user.
		if (candidates.Count > 1 && productsConfig?.Available is { Count: > 0 })
		{
			var available = productsConfig.Available.ToHashSet(StringComparer.OrdinalIgnoreCase);
			candidates = candidates.Where(p => available.Contains(p.Id)).ToList();
		}

		if (candidates.Count != 1)
		{
			_logger.LogDebug(
				"Ambiguous product inference for '{Repo}': {Count} candidates ({Ids}) — specify --products explicitly",
				repoName,
				candidates.Count,
				string.Join(", ", candidates.Select(p => p.Id))
			);
			return null;
		}

		var product = candidates[0];
		_logger.LogInformation("Inferred product '{ProductId}' from repository '{Repo}'", product.Id, repoName);
		return [new ProductArgument { Product = product.Id, Lifecycle = "ga" }];
	}

	private async Task<bool> CreateChangelogsForMultiplePrsAsync(
		IDiagnosticsCollector collector,
		CreateChangelogArguments input,
		ChangelogConfiguration config,
		Cancel ctx
	)
	{
		if (input.Prs == null || input.Prs.Length == 0)
			return false;

		// Validate PR format
		if (!_validator.ValidateMultiplePrFormat(collector, input.Prs, input.Owner, input.Repo))
			return false;

		var successCount = 0;
		var skippedCount = 0;
		var fetchFailedAndWritten = 0;

		foreach (var prTrimmed in input.Prs.Select(pr => pr.Trim()).Where(prTrimmed => !string.IsNullOrWhiteSpace(prTrimmed)))
		{
			// Check PR for blockers
			var (shouldSkip, prInfo) = await _prProcessor.CheckPrForBlockersAsync(
				collector,
				prTrimmed,
				input.Owner,
				input.Repo,
				input.Products,
				config,
				ctx
			);

			if (shouldSkip)
			{
				skippedCount++;
				continue;
			}

			// Create a copy of input for this PR
			var prInput = CreateInputForSinglePr(input, prTrimmed);

			// Process this PR (treat as single PR); the loop owns fetch-failure reporting
			var result = await CreateSingleChangelogAsync(collector, prInput, config, ctx, reportFetchFailure: false);
			if (!result)
				continue;

			successCount++;
			// A null prInfo here means the GitHub fetch failed: this PR bypasses rules.create
			// label filtering and is written without a derived title/type. Only count it when a
			// file was actually written so the summary does not claim creation after a later error.
			if (prInfo == null)
				fetchFailedAndWritten++;
		}

		ReportBulkFetchFailures(collector, fetchFailedAndWritten, input.Prs.Length, input.StrictFetch, "pull request");

		if (successCount == 0 && skippedCount == 0)
			return false;

		if (successCount > 0)
		{
			_logger.LogInformation(
				"Processed {SuccessCount} PR(s) successfully, skipped {SkippedCount} PR(s), {FetchFailedCount} PR(s) could not be fetched",
				successCount,
				skippedCount,
				fetchFailedAndWritten
			);
		}

		return successCount > 0 || skippedCount > 0;
	}

	private async Task<bool> CreateSingleChangelogAsync(
		IDiagnosticsCollector collector,
		CreateChangelogArguments input,
		ChangelogConfiguration config,
		Cancel ctx,
		bool reportFetchFailure = true
	)
	{
		// Get the PR URL if Prs is provided (for single PR processing)
		var prUrl = input.Prs is { Length: > 0 } ? input.Prs[0] : null;
		var prFetchFailed = false;

		// Validate PR format
		if (!_validator.ValidatePrFormat(collector, prUrl, input.Owner, input.Repo))
			return false;

		// Fetch PR info when any derivable field is still missing (title, type, or products),
		// when a breaking change could still pick up Impact and Action from the PR description,
		// or when pivot.required lists areas and none was given: the PR labels name the area.
		var needsDerivation = string.IsNullOrWhiteSpace(input.Title)
			|| string.IsNullOrWhiteSpace(input.Type)
			|| input.Products.Count == 0
			|| IsAreaMissing(input, config)
			|| NeedsImpactActionFromPr(input);
		if (!string.IsNullOrWhiteSpace(prUrl) && needsDerivation)
		{
			var prResult = await _prProcessor.ProcessPrAsync(collector, input, config, prUrl, ctx);

			if (prResult.ShouldSkip)
				return true;

			prFetchFailed = prResult.FetchFailed;

			if (reportFetchFailure && prFetchFailed && input.StrictFetch)
				EmitStrictFetchError(collector, "pull request", prUrl);

			if (prResult.DerivedFields != null)
				input = ApplyDerivedFields(input, prResult.DerivedFields);
			else if (!prFetchFailed)
				return false;
		}
		else if (!string.IsNullOrWhiteSpace(prUrl))
			_logger.LogInformation("All required fields already provided, skipping PR API fetch for {PrUrl}", prUrl);

		return await WriteValidatedChangelog(collector, input, config, ctx, prFetchFailed);
	}

	// pivot.required lists areas: by now the labels of the PR or issue have filled input.Areas, or --areas did.
	private static bool IsAreaMissing(CreateChangelogArguments input, ChangelogConfiguration config) =>
		AreaResolution.RequiresAreaLabel(config) && input.Areas is not { Length: > 0 };

	private async Task<bool> WriteValidatedChangelog(
		IDiagnosticsCollector collector,
		CreateChangelogArguments input,
		ChangelogConfiguration config,
		Cancel ctx,
		bool prFetchFailed = false
	)
	{
		if (input.Products.Count == 0)
		{
			// Two or more mapped products and no default: a pull request must name its product with a label.
			if (!prFetchFailed && input.Prs is { Length: > 0 } && ProductResolution.RequiresProductLabel(config))
			{
				collector.EmitError(
					string.Empty,
					ProductResolution.MissingProductLabelMessage($"PR {input.Prs[0]}", config) + " Or pass --products."
				);
				return false;
			}

			var inferredProducts = InferProducts(config.ProductsConfiguration, input.Repo);
			if (inferredProducts != null)
				input = input with { Products = inferredProducts };
		}

		if (!prFetchFailed && input.Prs is { Length: > 0 } && IsAreaMissing(input, config))
		{
			collector.EmitError(string.Empty, AreaResolution.MissingAreaLabelMessage($"PR {input.Prs[0]}", config) + " Or pass --areas.");
			return false;
		}

		if (!_validator.ValidateRequiredFields(collector, input, prFetchFailed))
			return false;

		if (!_validator.ValidateNoVersionTarget(collector, input))
			return false;

		if (!_validator.ValidateAgainstConfiguration(collector, input, config))
			return false;

		return await _fileWriter.WriteChangelogAsync(
			collector,
			input,
			config,
			string.IsNullOrWhiteSpace(input.Title),
			string.IsNullOrWhiteSpace(input.Type),
			ctx
		);
	}

	private async Task<bool> CreateChangelogsForMultipleIssuesAsync(
		IDiagnosticsCollector collector,
		CreateChangelogArguments input,
		ChangelogConfiguration config,
		Cancel ctx
	)
	{
		if (input.Issues == null || input.Issues.Length == 0)
			return false;

		if (!_validator.ValidateMultipleIssueFormat(collector, input.Issues, input.Owner, input.Repo))
			return false;

		var successCount = 0;
		var skippedCount = 0;
		var fetchFailedAndWritten = 0;

		foreach (var issueUrl in input.Issues.Select(i => i.Trim()).Where(i => !string.IsNullOrWhiteSpace(i)))
		{
			var (shouldSkip, issueInfo) = await _issueProcessor.CheckIssueForBlockersAsync(
				collector,
				issueUrl,
				input.Owner,
				input.Repo,
				input.Products,
				config,
				ctx
			);

			if (shouldSkip)
			{
				skippedCount++;
				continue;
			}

			var issueInput = input with { Issues = [issueUrl] };
			var result = await CreateSingleChangelogFromIssueAsync(collector, issueInput, config, ctx, reportFetchFailure: false);
			if (!result)
				continue;

			successCount++;
			// A null issueInfo means the GitHub fetch failed: the entry bypasses rules.create
			// filtering and is written without a derived title/type. Only count it when a file
			// was actually written so the summary does not claim creation after a later error.
			if (issueInfo == null)
				fetchFailedAndWritten++;
		}

		ReportBulkFetchFailures(collector, fetchFailedAndWritten, input.Issues.Length, input.StrictFetch, "issue");

		if (successCount == 0 && skippedCount == 0)
			return false;

		if (successCount > 0)
		{
			_logger.LogInformation(
				"Processed {SuccessCount} issue(s) successfully, skipped {SkippedCount} issue(s), {FetchFailedCount} issue(s) could not be fetched",
				successCount,
				skippedCount,
				fetchFailedAndWritten
			);
		}

		return successCount > 0 || skippedCount > 0;
	}

	private async Task<bool> CreateSingleChangelogFromIssueAsync(
		IDiagnosticsCollector collector,
		CreateChangelogArguments input,
		ChangelogConfiguration config,
		Cancel ctx,
		bool reportFetchFailure = true
	)
	{
		var issueUrl = input.Issues is { Length: > 0 } ? input.Issues[0] : null;

		if (!_validator.ValidateIssueFormat(collector, issueUrl, input.Owner, input.Repo))
			return false;

		var issueResult = await _issueProcessor.ProcessIssueAsync(collector, input, config, issueUrl!, ctx);

		if (issueResult.ShouldSkip)
			return true;

		if (reportFetchFailure && issueResult.FetchFailed && input.StrictFetch)
			EmitStrictFetchError(collector, "issue", issueUrl);

		if (issueResult.DerivedFields != null)
			input = ApplyDerivedFields(input, issueResult.DerivedFields);
		else if (!issueResult.FetchFailed)
			return false;

		// If still no products, fall back to products.default or repo name inference
		if (input.Products.Count == 0)
		{
			// Two or more mapped products and no default: an issue must name its product with a label.
			if (!issueResult.FetchFailed && ProductResolution.RequiresProductLabel(config))
			{
				collector.EmitError(
					string.Empty,
					ProductResolution.MissingProductLabelMessage($"issue {issueUrl}", config) + " Or pass --products."
				);
				return false;
			}

			var inferredProducts = InferProducts(config.ProductsConfiguration, input.Repo);
			if (inferredProducts != null)
				input = input with { Products = inferredProducts };
		}

		if (!issueResult.FetchFailed && IsAreaMissing(input, config))
		{
			collector.EmitError(string.Empty, AreaResolution.MissingAreaLabelMessage($"issue {issueUrl}", config) + " Or pass --areas.");
			return false;
		}

		if (!_validator.ValidateRequiredFields(collector, input, issueResult.FetchFailed, fromIssue: true))
			return false;

		// Entries must not carry version targets; applicability comes from the origin branch
		if (!_validator.ValidateNoVersionTarget(collector, input))
			return false;

		if (!_validator.ValidateAgainstConfiguration(collector, input, config))
			return false;

		return await _fileWriter.WriteChangelogAsync(
			collector,
			input,
			config,
			string.IsNullOrWhiteSpace(input.Title),
			string.IsNullOrWhiteSpace(input.Type),
			ctx
		);
	}

	/// <summary>Emits a single aggregate diagnostic (an error under strict mode) when items could not be fetched from GitHub during bulk creation.</summary>
	private static void ReportBulkFetchFailures(
		IDiagnosticsCollector collector,
		int fetchFailedCount,
		int total,
		bool strict,
		string itemKind
	)
	{
		if (fetchFailedCount <= 0)
			return;

		var message = $"{fetchFailedCount} of {total} {itemKind}(s) could not be fetched from GitHub. "
			+ $"Their changelogs were created without rules.create label filtering and may be missing title or type, "
			+ $"which will cause 'changelog bundle' to fail. Verify GITHUB_TOKEN is set and can access the referenced "
			+ $"repositories, then delete the generated changelog files and re-run.";

		if (strict)
			collector.EmitError(string.Empty, message);
		else
			collector.EmitWarning(string.Empty, message);
	}

	private static void EmitStrictFetchError(IDiagnosticsCollector collector, string itemKind, string? url) =>
		collector.EmitError(
			string.Empty,
			$"Could not fetch {itemKind} '{url}' from GitHub and --strict-fetch is set. " +
				"Verify GITHUB_TOKEN is set and can access the repository, then re-run."
		);

	// An env var that is declared but empty (as GitHub Actions passes unset outputs) must not serialize as `impact: ''`.
	private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

	private CreateChangelogArguments DropCiExtractedFieldsWhenDisabled(
		CreateChangelogArguments input,
		string? cliDescription,
		string? cliImpact,
		string? cliAction
	)
	{
		if (input.ExtractionDisabled)
		{
			var clearDescription = string.IsNullOrWhiteSpace(cliDescription) && !string.IsNullOrWhiteSpace(input.Description);
			var clearImpact = string.IsNullOrWhiteSpace(cliImpact) && !string.IsNullOrWhiteSpace(input.Impact);
			var clearAction = string.IsNullOrWhiteSpace(cliAction) && !string.IsNullOrWhiteSpace(input.Action);
			if (clearDescription || clearImpact || clearAction)
			{
				_logger.LogInformation("Clearing CI-provided description, impact, and action because release note extraction is disabled");
				input = input with
				{
					Description = clearDescription ? null : input.Description,
					Impact = clearImpact ? null : input.Impact,
					Action = clearAction ? null : input.Action
				};
			}
		}

		// Values that the PR's existing entry file already holds are not extracted from anywhere, so disabling extraction keeps them.
		return input with
		{
			Impact = string.IsNullOrWhiteSpace(input.Impact) ? NullIfBlank(input.CiEntryImpact) : input.Impact,
			Action = string.IsNullOrWhiteSpace(input.Action) ? NullIfBlank(input.CiEntryAction) : input.Action
		};
	}

	/// <summary>
	/// A breaking change with extraction enabled and a missing Impact or Action still needs the PR description,
	/// even when title, type, and products were all supplied.
	/// </summary>
	private static bool NeedsImpactActionFromPr(CreateChangelogArguments input) =>
		(input.ExtractReleaseNotes ?? false)
			&& string.Equals(input.Type, ChangelogEntryType.BreakingChange.ToStringFast(true), StringComparison.OrdinalIgnoreCase)
			&& (string.IsNullOrWhiteSpace(input.Impact) || string.IsNullOrWhiteSpace(input.Action));

	private static CreateChangelogArguments CreateInputForSinglePr(CreateChangelogArguments input, string prUrl) =>
		input with { Prs = [prUrl] };

	private static CreateChangelogArguments ApplyDerivedFields(CreateChangelogArguments input, DerivedPrFields derived) =>
		input with
		{
			Title = derived.Title != null && string.IsNullOrWhiteSpace(input.Title) ? derived.Title : input.Title,
			Type = derived.Type != null && string.IsNullOrWhiteSpace(input.Type) ? derived.Type : input.Type,
			Description = derived.Description != null && string.IsNullOrWhiteSpace(input.Description)
				? derived.Description
				: input.Description,
			Impact = derived.Impact != null && string.IsNullOrWhiteSpace(input.Impact) ? derived.Impact : input.Impact,
			Action = derived.Action != null && string.IsNullOrWhiteSpace(input.Action) ? derived.Action : input.Action,
			Areas = derived.Areas != null && (input.Areas == null || input.Areas.Length == 0) ? derived.Areas : input.Areas,
			Products = derived.Products is { Count: > 0 } && input.Products.Count == 0 ? derived.Products : input.Products,
			Highlight = derived.Highlight ?? input.Highlight,
			FeatureId = derived.FeatureId != null && string.IsNullOrWhiteSpace(input.FeatureId) ? derived.FeatureId : input.FeatureId,
			Issues = derived.Issues != null && (input.Issues == null || input.Issues.Length == 0) ? derived.Issues : input.Issues,
			Prs = derived.Prs != null && (input.Prs == null || input.Prs.Length == 0) ? derived.Prs : input.Prs
		};

	/// <summary>
	/// In CI, fills missing arguments from well-known CHANGELOG_* environment variables
	/// set by the evaluate-pr step. CLI arguments always take precedence.
	/// </summary>
	internal CreateChangelogArguments EnrichFromCI(CreateChangelogArguments input)
	{
		if (env is not { IsRunningOnCI: true })
			return input;

		var prNumber = env.GetEnvironmentVariable("CHANGELOG_PR_NUMBER");
		var ciTitle = env.GetEnvironmentVariable("CHANGELOG_TITLE");
		var ciDescription = env.GetEnvironmentVariable("CHANGELOG_DESCRIPTION");
		var ciImpact = env.GetEnvironmentVariable("CHANGELOG_IMPACT");
		var ciAction = env.GetEnvironmentVariable("CHANGELOG_ACTION");
		var ciEntryImpact = env.GetEnvironmentVariable("CHANGELOG_ENTRY_IMPACT");
		var ciEntryAction = env.GetEnvironmentVariable("CHANGELOG_ENTRY_ACTION");
		var ciType = env.GetEnvironmentVariable("CHANGELOG_TYPE");
		var ciOwner = env.GetEnvironmentVariable("CHANGELOG_OWNER");
		var ciRepo = env.GetEnvironmentVariable("CHANGELOG_REPO");
		var ciProducts = env.GetEnvironmentVariable("CHANGELOG_PRODUCTS");

		var hasCiData = !string.IsNullOrEmpty(prNumber) || !string.IsNullOrEmpty(ciTitle);
		if (!hasCiData)
			return input;

		_logger.LogInformation("CI environment detected, enriching arguments from CHANGELOG_* env vars");

		var enrichedPrs = input.Prs is { Length: > 0 } ? input.Prs : !string.IsNullOrEmpty(prNumber) ? [prNumber] : input.Prs;

		var enrichedProducts = input.Products.Count > 0 ? input.Products : ProductArgument.ParseProductSpecs(ciProducts);

		var enrichedDescription = !string.IsNullOrWhiteSpace(input.Description)
			? input.Description
			: input.ExtractionDisabled ? null : ciDescription;

		return input with
		{
			Prs = enrichedPrs,
			Title = !string.IsNullOrWhiteSpace(input.Title) ? input.Title : ciTitle,
			Description = enrichedDescription,
			Impact = !string.IsNullOrWhiteSpace(input.Impact) ? input.Impact : input.ExtractionDisabled ? null : ciImpact,
			Action = !string.IsNullOrWhiteSpace(input.Action) ? input.Action : input.ExtractionDisabled ? null : ciAction,
			CiEntryImpact = ciEntryImpact,
			CiEntryAction = ciEntryAction,
			Type = !string.IsNullOrWhiteSpace(input.Type) ? input.Type : ciType,
			Owner = input.Owner ?? ciOwner,
			Repo = !string.IsNullOrWhiteSpace(input.Repo) ? input.Repo : ciRepo,
			Products = enrichedProducts
		};
	}
}
