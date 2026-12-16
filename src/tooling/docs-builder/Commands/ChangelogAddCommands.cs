// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.ComponentModel.DataAnnotations;
using System.IO.Abstractions;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Actions.Core.Services;
using Documentation.Builder.Arguments;
using Elastic.Changelog;
using Elastic.Changelog.AllowlistIdentity;
using Elastic.Changelog.Backfill;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.Caching;
using Elastic.Changelog.Creation;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.GithubRelease;
using Elastic.Changelog.Onboarding;
using Elastic.Changelog.Rendering;
using Elastic.Changelog.Uploading;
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
using Nullean.Argh;
using Nullean.Argh.Documentation;

namespace Documentation.Builder.Commands;

/// <summary>Create changelog entries from pull requests.</summary>
/// <remarks>
/// <c>changelog add &lt;prs&gt;</c> writes one entry per pull request. <c>changelog add report &lt;path&gt;</c> does the same for every pull request in a promotion report.
/// Entries are always named after the pull request number. For items with no pull request use <c>release note</c>.
/// </remarks>
internal sealed class ChangelogAddCommands(
	ILoggerFactory logFactory,
	IDiagnosticsCollector collector,
	IConfigurationContext configurationContext
) : ChangelogCommandBase
{
	private sealed record AddOptions
	{
		public string? Prs { get; init; }
		public string? Report { get; init; }
		public string[]? Issues { get; init; }
		public ProductArgumentList? Products { get; init; }
		public string? Action { get; init; }
		public string[]? Areas { get; init; }
		public bool Concise { get; init; }
		public FileInfo? Config { get; init; }
		public string? Description { get; init; }
		public bool NoExtractReleaseNotes { get; init; }
		public bool NoExtractIssues { get; init; }
		public string? FeatureId { get; init; }
		public bool? Highlight { get; init; }
		public string? Impact { get; init; }
		public string? Owner { get; init; }
		public string? Output { get; init; }
		public string? Repo { get; init; }
		public bool StripTitlePrefix { get; init; }
		public string? Subtype { get; init; }
		public string? Title { get; init; }
		public string? Type { get; init; }
	}

	/// <summary>Create a changelog entry YAML file for each pull request.</summary>
	/// <param name="prs">Pull request URL(s) or number(s) (comma-separated), or a path to a newline-delimited file of them (for example, <c>"https://github.com/owner/repo/pull/123,6789"</c> or <c>./prs.txt</c>). Numbers need --owner and --repo, or the values in <c>changelog.yml</c>. Creates one changelog file per pull request, named after its number. The title is derived from the pull request unless --title is given. When mappings are configured, --areas and --type are derived too. Give either this or --issues.</param>
	/// <param name="products">Optional: Products affected in format "product [lifecycle], ..." (e.g., "cloud-serverless, kibana" or "elasticsearch ga"). Do not include a version or date; that is an error. Use 'release note' for version-listed items. If not specified, products are inferred from the repository or config defaults.</param>
	/// <param name="action">Optional: What users must do to mitigate</param>
	/// <param name="areas">Optional: Area(s) affected (comma-separated or specify multiple times)</param>
	/// <param name="config">Optional: Path to the changelog.yml configuration file. Defaults to 'docs/changelog.yml'</param>
	/// <param name="description">Optional: Additional information about the change (max 600 characters)</param>
	/// <param name="noExtractReleaseNotes">Optional: Turn off extraction of release notes from PR descriptions. By default, matched release note text is used as the changelog description (only if --description is not explicitly provided). The changelog title comes from --title or the PR title, not from the release note section.</param>
	/// <param name="noExtractIssues">Optional: Turn off extraction of linked references. When using a pull request: turns off extraction of linked issues from the PR body (e.g., "Fixes #123"). When using --issues: turns off extraction of linked PRs from the issue body (e.g., "Fixed by #123"). By default, linked references are extracted in both cases.</param>
	/// <param name="featureId">Optional: Feature flag ID</param>
	/// <param name="highlight">Optional: Include in release highlights</param>
	/// <param name="impact">Optional: How the user's environment is affected</param>
	/// <param name="issues">Optional: Issue URL(s) or number(s) (comma-separated), or a path to a newline-delimited file of them, in place of the pull requests. Can be specified multiple times. Creates one changelog file per issue, named after the pull request that fixed it. If --owner and --repo are provided, issue numbers can be used instead of URLs.</param>
	/// <param name="owner">Optional: GitHub repository owner (used when the pull requests or issues are just numbers). Falls back to bundle.owner in changelog.yml when not specified. If that value is also absent, "elastic" is used.</param>
	/// <param name="output">Optional: Output directory for the changelog. Falls back to bundle.directory in changelog.yml when not specified. Defaults to current directory.</param>
	/// <param name="repo">Optional: GitHub repository name (used when the pull requests or issues are just numbers). Falls back to bundle.repo in changelog.yml when not specified.</param>
	/// <param name="stripTitlePrefix">Optional: Remove square brackets and text within them from the beginning of PR titles, and also remove a colon if it follows the closing bracket (e.g., "[Inference API] Title" becomes "Title", "[ES|QL]: Title" becomes "Title", "[Discover][ESQL] Title" becomes "Title")</param>
	/// <param name="subtype">Optional: Subtype for breaking changes (api, behavioral, configuration, etc.)</param>
	/// <param name="title">Optional: A short, user-facing title (max 80 characters). If given, it is used instead of the pull request title. Required when the pull request can not be fetched.</param>
	/// <param name="type">Optional: Type of change (feature, enhancement, bug-fix, breaking-change, etc.). If mappings are configured, type can be derived from the pull request or issue.</param>
	/// <param name="concise">Optional: Omit schema reference comments from generated YAML files. Useful in CI to produce compact output.</param>
	/// <param name="ct">Cancellation token</param>
	[DefaultCommand]
	[NoOptionsInjection]
	public Task<int> Add(
		[Argument] string? prs = null,
		[ArgumentParser(typeof(ProductInfoParser))] ProductArgumentList? products = null,
		string? action = null,
		string[]? areas = null,
		bool concise = false,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		string? description = null,
		bool noExtractReleaseNotes = false,
		bool noExtractIssues = false,
		string? featureId = null,
		bool? highlight = null,
		string? impact = null,
		string[]? issues = null,
		string? owner = null,
		string? output = null,
		string? repo = null,
		bool stripTitlePrefix = false,
		string? subtype = null,
		string? title = null,
		string? type = null,
		CancellationToken ct = default
	) =>
		CreateAsync(
			new AddOptions
			{
				Prs = prs,
				Products = products,
				Action = action,
				Areas = areas,
				Concise = concise,
				Config = config,
				Description = description,
				NoExtractReleaseNotes = noExtractReleaseNotes,
				NoExtractIssues = noExtractIssues,
				FeatureId = featureId,
				Highlight = highlight,
				Impact = impact,
				Issues = issues,
				Owner = owner,
				Output = output,
				Repo = repo,
				StripTitlePrefix = stripTitlePrefix,
				Subtype = subtype,
				Title = title,
				Type = type
			},
			ct
		);

	/// <summary>Create a changelog entry YAML file for each pull request in a promotion report.</summary>
	/// <remarks>Extracts the GitHub pull request URLs from the report and creates one changelog per pull request, as <c>changelog add</c> does for a list of pull requests.</remarks>
	/// <param name="report">URL or file path to a promotion report HTML document.</param>
	/// <param name="products">Optional: Products affected in format "product [lifecycle], ..." (e.g., "cloud-serverless, kibana"). Do not include a version or date; that is an error. If not specified, products are inferred from the repository or config defaults.</param>
	/// <param name="areas">Optional: Area(s) affected (comma-separated or specify multiple times)</param>
	/// <param name="config">Optional: Path to the changelog.yml configuration file. Defaults to 'docs/changelog.yml'</param>
	/// <param name="noExtractReleaseNotes">Optional: Turn off extraction of release notes from PR descriptions.</param>
	/// <param name="noExtractIssues">Optional: Turn off extraction of linked issues from the PR bodies.</param>
	/// <param name="owner">Optional: GitHub repository owner. Falls back to bundle.owner in changelog.yml when not specified. If that value is also absent, "elastic" is used.</param>
	/// <param name="output">Optional: Output directory for the changelogs. Falls back to bundle.directory in changelog.yml when not specified. Defaults to current directory.</param>
	/// <param name="repo">Optional: GitHub repository name. Falls back to bundle.repo in changelog.yml when not specified.</param>
	/// <param name="stripTitlePrefix">Optional: Remove square brackets and text within them from the beginning of PR titles.</param>
	/// <param name="type">Optional: Type of change (feature, enhancement, bug-fix, breaking-change, etc.). If mappings are configured, type can be derived from each pull request.</param>
	/// <param name="concise">Optional: Omit schema reference comments from generated YAML files.</param>
	/// <param name="ct">Cancellation token</param>
	[NoOptionsInjection]
	public Task<int> Report(
		[Argument] string report,
		[ArgumentParser(typeof(ProductInfoParser))] ProductArgumentList? products = null,
		string[]? areas = null,
		bool concise = false,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		bool noExtractReleaseNotes = false,
		bool noExtractIssues = false,
		string? owner = null,
		string? output = null,
		string? repo = null,
		bool stripTitlePrefix = false,
		string? type = null,
		CancellationToken ct = default
	) =>
		CreateAsync(
			new AddOptions
			{
				Report = report,
				Products = products,
				Areas = areas,
				Concise = concise,
				Config = config,
				NoExtractReleaseNotes = noExtractReleaseNotes,
				NoExtractIssues = noExtractIssues,
				Owner = owner,
				Output = output,
				Repo = repo,
				StripTitlePrefix = stripTitlePrefix,
				Type = type
			},
			ct
		);

	private async Task<int> CreateAsync(AddOptions options, CancellationToken ctx)
	{
		await using var serviceInvoker = new ServiceInvoker(collector);

		// Precedence: CLI option > bundle section in changelog.yml > built-in default.
		var bundleLoad = await new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem).LoadChangelogConfiguration(
			collector,
			options.Config?.FullName,
			ctx
		);
		// Unreadable: its errors are reported and the command goes on without a bundle section, as before.
		var bundleConfig = bundleLoad switch
		{
			Loaded<ChangelogConfiguration> loaded => loaded.Value,
			Unreadable<ChangelogConfiguration> => null
		};
#pragma warning disable CS0618
		BundleOutputNaming.ValidateBundleRepo(collector, FileSystem, options.Config?.FullName, bundleConfig?.Bundle?.Repo);
		var resolvedRepo = !string.IsNullOrWhiteSpace(options.Repo) ? options.Repo : bundleConfig?.Bundle?.Repo;
		var resolvedOwner = options.Owner ?? bundleConfig?.Bundle?.Owner ?? "elastic";
#pragma warning restore CS0618
		var resolvedOutput = !string.IsNullOrWhiteSpace(options.Output) ? options.Output : bundleConfig?.Bundle?.Directory;

		var prs = await ResolvePullRequestsAsync(options, ctx);
		var issues = options.Issues is { Length: > 0 } ? await ReadValuesAsync(options.Issues, "issues", ctx) : [];
		if (prs is null || issues is null)
			return await FailAsync(ctx);

		var service = new ChangelogCreationService(
			logFactory,
			configurationContext,
			FileSystem,
			new GitHubPrService(logFactory),
			env: SystemEnvironmentVariables.Instance
		);

		var input = new CreateChangelogArguments
		{
			Title = options.Title,
			Type = options.Type,
			Products = (IReadOnlyList<ProductArgument>?)options.Products ?? [],
			Subtype = options.Subtype,
			Areas = options.Areas ?? [],
			Prs = prs,
			Owner = resolvedOwner,
			Repo = resolvedRepo,
			Issues = issues,
			Description = options.Description,
			Impact = options.Impact,
			Action = options.Action,
			FeatureId = options.FeatureId,
			Highlight = options.Highlight,
			Output = resolvedOutput,
			Config = options.Config?.FullName,
			StripTitlePrefix = options.StripTitlePrefix ? true : null,
			// null = use the configuration default
			ExtractReleaseNotes = options.NoExtractReleaseNotes ? false : null,
			ExtractIssues = options.NoExtractIssues ? false : null,
			Concise = options.Concise
		};

		serviceInvoker.AddCommand(
			service,
			input,
			static async (s, collector, state, ctx) => await s.CreateChangelog(collector, state, ctx)
		);

		return await serviceInvoker.InvokeAsync(ctx);
	}

	private async Task<string[]?> ResolvePullRequestsAsync(AddOptions options, CancellationToken ctx)
	{
		if (!string.IsNullOrWhiteSpace(options.Report))
		{
			var source = options.Report.Trim();
			if (
				!source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
				&& !source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
			)
				source = NormalizePath(source);
			return await new PromotionReportParser(logFactory, FileSystem).ParseReportToPrUrlsAsync(collector, source, ctx);
		}

		return string.IsNullOrWhiteSpace(options.Prs) ? [] : await ReadValuesAsync([options.Prs], "PRs", ctx);
	}

	/// <summary>Expands each value that is a file path into its lines and each other value into its comma-separated items.</summary>
	private async Task<string[]?> ReadValuesAsync(IEnumerable<string> values, string kind, CancellationToken ctx)
	{
		var all = new List<string>();
		foreach (var trimmedValue in values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()))
		{
			var normalizedPath = NormalizePath(trimmedValue);
			if (!FileSystem.File.Exists(normalizedPath))
			{
				all.AddRange(trimmedValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
				continue;
			}

			try
			{
				var lines = await FileSystem.File.ReadAllLinesAsync(normalizedPath, ctx);
				all.AddRange(lines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()));
			}
			catch (Exception ex) when (ex is IOException or SecurityException)
			{
				collector.EmitError(string.Empty, $"Failed to read {kind} from file '{normalizedPath}': {ex.Message}", ex);
				return null;
			}
		}
		return [.. all];
	}

	private async Task<int> FailAsync(CancellationToken ctx)
	{
		_ = collector.StartAsync(ctx);
		await collector.WaitForDrain();
		await collector.StopAsync(ctx);
		return 1;
	}
}
