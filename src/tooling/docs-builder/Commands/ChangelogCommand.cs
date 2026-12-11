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

/// <summary>Create and validate changelog entries.</summary>
internal sealed partial class ChangelogCommands(
	ILoggerFactory logFactory,
	IDiagnosticsCollector collector,
	IConfigurationContext configurationContext,
	ICoreService githubActionsService,
	IEnvironmentVariables environmentVariables
) : ChangelogCommandBase
{
	[GeneratedRegex(@"^( *directory:\s*).+$", RegexOptions.Multiline, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex BundleDirectoryRegex();

	[GeneratedRegex(@"^( *output_directory:\s*).+$", RegexOptions.Multiline, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex BundleOutputDirectoryRegex();

	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogCommands>();

	/// <summary>Create <c>changelog.yml</c> and the changelog/releases directory structure.</summary>
	/// <remarks>
	/// Discovers the docs folder via <c>docset.yml</c>; falls back to creating <c>PATH/docs</c>.
	/// When <c>changelog.yml</c> already exists, updates only the paths specified via <see paramref="changelogDir"/> or <see paramref="bundlesDir"/>.
	/// Seeds <c>bundle.owner</c>, <c>bundle.repo</c>, and <c>bundle.link_allow_repos</c> from the git remote origin when available.
	/// </remarks>
	/// <param name="path">Repository root. Defaults to <c>cwd</c>.</param>
	/// <param name="changelogDir">Changelog entry directory. Defaults to <c>docs/changelog</c>.</param>
	/// <param name="bundlesDir">Bundle output directory. Defaults to <c>docs/releases</c>.</param>
	/// <param name="owner">GitHub owner for seeding bundle defaults. Overrides the value inferred from git remote origin.</param>
	/// <param name="repo">GitHub repository name for seeding bundle defaults. Overrides the value inferred from git remote origin.</param>
	[NoOptionsInjection]
	public Task<int> Init(
		[ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? path = null,
		[ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? changelogDir = null,
		[ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? bundlesDir = null,
		string? owner = null,
		string? repo = null
	)
	{
		var rootPath = path?.FullName ?? Path.GetFullPath(".");
		var rootDir = FileSystem.DirectoryInfo.New(rootPath);

		IDirectoryInfo docsFolder;
		if (Paths.TryFindDocsFolderFromKnownLocationsOnly(FileSystem, rootDir, out var foundDocsFolder, out _))
		{
			docsFolder = foundDocsFolder;
		}
		else
		{
			var docsFolderPath = Path.Join(rootPath, "docs");
			if (!FileSystem.Directory.Exists(docsFolderPath))
			{
				_logger.LogInformation("Creating docs folder at {DocsFolderPath}", docsFolderPath);
				_ = FileSystem.Directory.CreateDirectory(docsFolderPath);
			}

			docsFolder = FileSystem.DirectoryInfo.New(docsFolderPath);
		}

		var configPath = FileSystem.Path.Join(docsFolder.FullName, "changelog.yml");
		var changelogPath = changelogDir?.FullName ?? FileSystem.Path.Join(docsFolder.FullName, "changelog");
		var bundlesPath = bundlesDir?.FullName ?? FileSystem.Path.Join(docsFolder.FullName, "releases");

		var useNonDefaultChangelogDir = changelogDir != null;
		var useNonDefaultBundlesDir = bundlesDir != null;
		var repoRoot = Paths.FindGitRoot(docsFolder)?.FullName ?? docsFolder.FullName;

		// Create changelog.yml from example if it does not exist
		if (!FileSystem.File.Exists(configPath))
		{
			byte[]? templateBytes = null;
			using (var stream = typeof(ChangelogCommands).Assembly.GetManifestResourceStream("Documentation.Builder.changelog.example.yml"))
			{
				if (stream == null)
				{
					// Fallback: try config relative to current directory (for development)
					var localConfigDir = FileSystem.Path.Join(Directory.GetCurrentDirectory(), "config");
					var localConfigPath = FileSystem.Path.Join(localConfigDir, "changelog.example.yml");
					if (FileSystem.File.Exists(localConfigPath))
					{
						templateBytes = FileSystem.File.ReadAllBytes(localConfigPath);
					}
				}
				else
				{
					using var ms = new MemoryStream();
					stream.CopyTo(ms);
					templateBytes = ms.ToArray();
				}
			}

			if (templateBytes == null || templateBytes.Length == 0)
			{
				collector.EmitError(string.Empty, "Could not find changelog.example.yml template. Ensure docs-builder is built correctly.");
				return Task.FromResult(1);
			}

			var content = Encoding.UTF8.GetString(templateBytes);

			// Update bundle.directory and bundle.output_directory when non-default paths are specified
			if (useNonDefaultChangelogDir)
			{
				var directoryValue = GetPathForConfig(repoRoot, changelogPath);
				content = content.Replace("directory: docs/changelog", $"directory: {directoryValue}");
			}

			if (useNonDefaultBundlesDir)
			{
				var outputValue = GetPathForConfig(repoRoot, bundlesPath);
				content = content.Replace("output_directory: docs/releases", $"output_directory: {outputValue}");
			}

			content = ApplyChangelogInitBundleRepoSeed(content, owner, repo, repoRoot);

			try
			{
				FileSystem.File.WriteAllBytes(configPath, Encoding.UTF8.GetBytes(content));
				_logger.LogInformation("Created changelog configuration: {ConfigPath}", configPath);
			}
			catch (IOException ex)
			{
				collector.EmitError(string.Empty, $"Failed to write changelog configuration to '{configPath}': {ex.Message}", ex);
				return Task.FromResult(1);
			}
		}
		else if (useNonDefaultChangelogDir || useNonDefaultBundlesDir)
		{
			try
			{
				var content = FileSystem.File.ReadAllText(configPath);
				// Strip any leading BOM that might be present after reading
				content = ChangelogUtf8Normalization.StripLeadingUtf8BomChar(content);

				if (useNonDefaultChangelogDir)
				{
					var directoryValue = GetPathForConfig(repoRoot, changelogPath);
					content = BundleDirectoryRegex().Replace(content, "$1" + directoryValue);
				}

				if (useNonDefaultBundlesDir)
				{
					var outputValue = GetPathForConfig(repoRoot, bundlesPath);
					content = BundleOutputDirectoryRegex().Replace(content, "$1" + outputValue);
				}

				// Ensure normalized content is written without BOM
				var normalizedContent = ChangelogUtf8Normalization.StripLeadingUtf8BomChar(content);
				FileSystem.File.WriteAllText(configPath, normalizedContent);
				_logger.LogInformation("Updated bundle paths in changelog configuration: {ConfigPath}", configPath);
			}
			catch (IOException ex)
			{
				collector.EmitError(string.Empty, $"Failed to update changelog configuration at '{configPath}': {ex.Message}", ex);
				return Task.FromResult(1);
			}
		}
		else
		{
			_logger.LogInformation("Changelog configuration already exists: {ConfigPath}", configPath);
		}

		// Create docs/changelog and docs/releases if they do not exist
		foreach (var dir in new[] { changelogPath, bundlesPath })
		{
			if (!FileSystem.Directory.Exists(dir))
			{
				try
				{
					_ = FileSystem.Directory.CreateDirectory(dir);
					_logger.LogInformation("Created directory: {Directory}", dir);
				}
				catch (IOException ex)
				{
					collector.EmitError(string.Empty, $"Failed to create directory '{dir}': {ex.Message}", ex);
					return Task.FromResult(1);
				}
			}
			else
			{
				_logger.LogInformation("Directory already exists: {Directory}", dir);
			}
		}

		return Task.FromResult(0);
	}

	/// <summary>Create a new changelog entry YAML file.</summary>
	/// <param name="products">Optional: Products affected in format "product [lifecycle], ..." (e.g., "cloud-serverless, kibana" or "elasticsearch ga"). Do not include a version or date; that is an error. Use 'changelog note' for version-listed items. If not specified, products are inferred from the repository or config defaults.</param>
	/// <param name="action">Optional: What users must do to mitigate</param>
	/// <param name="areas">Optional: Area(s) affected (comma-separated or specify multiple times)</param>
	/// <param name="config">Optional: Path to the changelog.yml configuration file. Defaults to 'docs/changelog.yml'</param>
	/// <param name="description">Optional: Additional information about the change (max 600 characters)</param>
	/// <param name="noExtractReleaseNotes">Optional: Turn off extraction of release notes from PR descriptions. By default, release notes are extracted when using --prs. Matched release note text is used as the changelog description (only if --description is not explicitly provided). The changelog title comes from --title or the PR title, not from the release note section.</param>
	/// <param name="noExtractIssues">Optional: Turn off extraction of linked references. When using --prs: turns off extraction of linked issues from the PR body (e.g., "Fixes #123"). When using --issues: turns off extraction of linked PRs from the issue body (e.g., "Fixed by #123"). By default, linked references are extracted in both cases.</param>
	/// <param name="featureId">Optional: Feature flag ID</param>
	/// <param name="highlight">Optional: Include in release highlights</param>
	/// <param name="impact">Optional: How the user's environment is affected</param>
	/// <param name="issues">Optional: Issue URL(s) or number(s) (comma-separated), or a path to a newline-delimited file containing issue URLs or numbers. Can be specified multiple times. Each occurrence can be either comma-separated issues (e.g., `--issues "https://github.com/owner/repo/issues/123,456"`) or a file path (e.g., `--issues /path/to/file.txt`). If --owner and --repo are provided, issue numbers can be used instead of URLs. If specified, --title can be derived from the issue. Creates one changelog file per issue. Mutually exclusive with --release-version and --report.</param>
	/// <param name="owner">Optional: GitHub repository owner (used when --prs or --issues contains just numbers, or when using --release-version). Falls back to bundle.owner in changelog.yml when not specified. If that value is also absent, "elastic" is used.</param>
	/// <param name="output">Optional: Output directory for the changelog. Falls back to bundle.directory in changelog.yml when not specified. Defaults to current directory.</param>
	/// <param name="pr">Optional: Alias for --prs that accepts a single pull request URL or PR number. Feeds into --prs. Prefer --prs for multiple values.</param>
	/// <param name="prs">Optional: Pull request URL(s) or PR number(s) (comma-separated), or a path to a newline-delimited file containing PR URLs or numbers. Can be specified multiple times. Each occurrence can be either comma-separated PRs (e.g., `--prs "https://github.com/owner/repo/pull/123,6789"`) or a file path (e.g., `--prs /path/to/file.txt`). When specifying PRs directly, provide comma-separated values. When specifying a file path, provide a single value that points to a newline-delimited file. If --owner and --repo are provided, PR numbers can be used instead of URLs. If specified, --title can be derived from the PR. If mappings are configured, --areas and --type can also be derived from the PR. Creates one changelog file per PR. Mutually exclusive with --release-version and --report.</param>
	/// <param name="report">Optional: URL or file path to a promotion report HTML document. Extracts GitHub pull request URLs and creates one changelog per PR (same parsing as `changelog bundle --report`). Mutually exclusive with --prs, --issues, and --release-version.</param>
	/// <param name="repo">Optional: GitHub repository name (used when --prs or --issues contains just numbers, or when using --release-version). Falls back to bundle.repo in changelog.yml when not specified.</param>
	/// <param name="stripTitlePrefix">Optional: When used with --prs or --report, remove square brackets and text within them from the beginning of PR titles, and also remove a colon if it follows the closing bracket (e.g., "[Inference API] Title" becomes "Title", "[ES|QL]: Title" becomes "Title", "[Discover][ESQL] Title" becomes "Title")</param>
	/// <param name="strictFetch">Optional: Treat a failure to fetch any PR or issue from GitHub (with --prs, --issues, or --report) as an error that exits non-zero, instead of a warning. Use in CI so a missing or unauthorized GITHUB_TOKEN fails the run rather than silently producing unfiltered changelogs with missing titles. Files are still written so they can be inspected.</param>
	/// <param name="subtype">Optional: Subtype for breaking changes (api, behavioral, configuration, etc.)</param>
	/// <param name="title">Optional: A short, user-facing title (max 80 characters). Required if neither --prs, --issues, nor --report is specified. If --prs and --title are specified, the latter value is used instead of what exists in the PR.</param>
	/// <param name="type">Optional: Type of change (feature, enhancement, bug-fix, breaking-change, etc.). Required if neither --prs, --issues, nor --report is specified. If mappings are configured, type can be derived from the PR or issue.</param>
	/// <param name="concise">Optional: Omit schema reference comments from generated YAML files. Useful in CI to produce compact output.</param>
	/// <param name="usePrNumber">Optional: Use PR numbers for filenames instead of timestamp-slug. With --prs, --report, or --issues (where PRs are resolved), each changelog filename will be derived from its PR numbers. Requires --prs, --report, or --issues. Mutually exclusive with --use-issue-number.</param>
	/// <param name="useIssueNumber">Optional: Use issue numbers for filenames instead of timestamp-slug. With both --prs (which creates one changelog per specified PR) and --issues (which creates one changelog per specified issue), each changelog filename will be derived from its issues. Requires --prs or --issues. Mutually exclusive with --use-pr-number.</param>
	/// <param name="releaseVersion">Optional: GitHub release tag to fetch PRs from (e.g., "v9.2.0" or "latest"). When specified, creates one changelog per PR in the release notes. Requires --repo (or bundle.repo in changelog.yml). Mutually exclusive with --prs, --issues, and --report. Does not create a bundle; use 'changelog gh-release' for that.</param>
	/// <param name="ctx">Cancellation token</param>
	[NoOptionsInjection]
	public async Task<int> Add(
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
		string? pr = null,
		string[]? prs = null,
		string? report = null,
		string? releaseVersion = null,
		string? repo = null,
		bool stripTitlePrefix = false,
		bool strictFetch = false,
		string? subtype = null,
		string? title = null,
		string? type = null,
		bool usePrNumber = false,
		bool useIssueNumber = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		if (!string.IsNullOrWhiteSpace(pr))
			prs = prs is { Length: > 0 } ? [.. prs, pr] : [pr];

		var hasReport = !string.IsNullOrWhiteSpace(report);
		if (hasReport)
		{
			if (prs is { Length: > 0 })
			{
				collector.EmitError(string.Empty, "--report and --prs cannot be specified together.");
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			if (issues is { Length: > 0 })
			{
				collector.EmitError(string.Empty, "--report and --issues cannot be specified together.");
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}
		}

		// Mutual exclusivity: --release-version cannot be combined with --prs, --issues, or --report
		if (releaseVersion != null)
		{
			if (hasReport)
			{
				collector.EmitError(string.Empty, "--release-version and --report are mutually exclusive.");
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			if (prs is { Length: > 0 })
			{
				collector.EmitError(string.Empty, "--release-version and --prs are mutually exclusive.");
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			if (issues is { Length: > 0 })
			{
				collector.EmitError(string.Empty, "--release-version and --issues are mutually exclusive.");
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}
		}

		// Load changelog config and apply fallbacks for all modes.
		// Precedence: CLI option > bundle section in changelog.yml > built-in default.
		// This applies to --prs, --issues, --release-version, and --report alike.
		var bundleConfig = await new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem).LoadChangelogConfiguration(
			collector,
			config?.FullName,
			ctx
		);
#pragma warning disable CS0618
		BundleOutputNaming.ValidateBundleRepo(collector, FileSystem, config?.FullName, bundleConfig?.Bundle?.Repo);
		var resolvedRepo = !string.IsNullOrWhiteSpace(repo) ? repo : bundleConfig?.Bundle?.Repo;
		var resolvedOwner = owner ?? bundleConfig?.Bundle?.Owner ?? "elastic";
#pragma warning restore CS0618
		var resolvedOutput = !string.IsNullOrWhiteSpace(output) ? output : bundleConfig?.Bundle?.Directory;

		// Resolve stripTitlePrefix: CLI flag true → explicit true; otherwise null (use config default)
		var stripTitlePrefixResolved = stripTitlePrefix ? true : (bool?)null;

		// --release-version mode: delegate entirely to GitHubReleaseChangelogService without creating a bundle
		if (releaseVersion != null)
		{
			if (string.IsNullOrWhiteSpace(resolvedRepo))
			{
				collector.EmitError(
					string.Empty,
					"--release-version requires --repo to be specified (or bundle.repo set in changelog.yml)."
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			var repoArg = resolvedRepo.Contains('/') ? resolvedRepo : $"{resolvedOwner}/{resolvedRepo}";
			IGitHubReleaseService releaseService = new GitHubReleaseService(logFactory);
			IGitHubPrService prService = new GitHubPrService(logFactory);
			var releaseChangelogService = new GitHubReleaseChangelogService(
				logFactory,
				configurationContext,
				FileSystem,
				releaseService,
				prService
			);

			var releaseInput = new CreateChangelogsFromReleaseArguments
			{
				Repository = repoArg,
				Version = releaseVersion,
				Config = config?.FullName,
				Output = resolvedOutput,
				StripTitlePrefix = stripTitlePrefixResolved,
				CreateBundle = false
			};

			serviceInvoker.AddCommand(releaseChangelogService, releaseInput, static async (s, collector, state, ctx) =>
			{
				// CreateBundle = false on this path; bundle_path output is not needed.
				var result = await s.CreateChangelogsFromRelease(collector, state, ctx);
				return result.Success;
			});

			return await serviceInvoker.InvokeAsync(ctx);
		}

		IGitHubPrService githubPrService = new GitHubPrService(logFactory);
		var service = new ChangelogCreationService(
			logFactory,
			configurationContext,
			FileSystem,
			githubPrService,
			env: SystemEnvironmentVariables.Instance
		);

		// Parse PRs: promotion report (--report), or comma-separated values and file paths (--prs)
		string[]? parsedPrs = null;
		if (hasReport)
		{
			var reportSource = report!.Trim();
			if (
				!reportSource.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
				&& !reportSource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
			)
				reportSource = NormalizePath(reportSource);

			var reportParser = new PromotionReportParser(logFactory, FileSystem);
			parsedPrs = await reportParser.ParseReportToPrUrlsAsync(collector, reportSource, ctx);
			if (parsedPrs == null)
			{
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}
		}
		else if (prs is { Length: > 0 })
		{
			var allPrs = new List<string>();
			var validPrs = prs.Where(prValue => !string.IsNullOrWhiteSpace(prValue));
			foreach (var trimmedValue in validPrs.Select(prValue => prValue.Trim()))
			{
				// Try to normalize as a file path to handle ~ and relative paths
				var normalizedPath = NormalizePath(trimmedValue);

				// Check if this is a file path
				if (FileSystem.File.Exists(normalizedPath))
				{
					// Read all lines from the file (newline-delimited)
					try
					{
						var fileLines = await FileSystem.File.ReadAllLinesAsync(normalizedPath, ctx);
						foreach (var line in fileLines)
						{
							if (!string.IsNullOrWhiteSpace(line))
							{
								allPrs.Add(line.Trim());
							}
						}
					}
					catch (Exception ex) when (ex is IOException or SecurityException)
					{
						collector.EmitError(string.Empty, $"Failed to read PRs from file '{normalizedPath}': {ex.Message}", ex);
						return 1;
					}
				}
				else
				{
					// Treat as comma-separated PRs
					var commaSeparatedPrs = trimmedValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
					allPrs.AddRange(commaSeparatedPrs);
				}
			}
			parsedPrs = allPrs.ToArray();
		}

		// null = use config default; explicit false when --no-extract-* passed
		var extractReleaseNotes = noExtractReleaseNotes ? false : (bool?)null;
		var extractIssues = noExtractIssues ? false : (bool?)null;

		// Parse issues: handle both comma-separated values and file paths (mirrors PR parsing)
		string[]? parsedIssues = null;
		if (issues is { Length: > 0 })
		{
			var allIssues = new List<string>();
			var validIssues = issues.Where(i => !string.IsNullOrWhiteSpace(i));
			foreach (var trimmedValue in validIssues.Select(i => i.Trim()))
			{
				var normalizedPath = NormalizePath(trimmedValue);
				if (FileSystem.File.Exists(normalizedPath))
				{
					try
					{
						var fileLines = await FileSystem.File.ReadAllLinesAsync(normalizedPath, ctx);
						foreach (var line in fileLines)
						{
							if (!string.IsNullOrWhiteSpace(line))
								allIssues.Add(line.Trim());
						}
					}
					catch (Exception ex) when (ex is IOException or SecurityException)
					{
						collector.EmitError(string.Empty, $"Failed to read issues from file '{normalizedPath}': {ex.Message}", ex);
						return 1;
					}
				}
				else
				{
					var commaSeparated = trimmedValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
					allIssues.AddRange(commaSeparated);
				}
			}
			parsedIssues = allIssues.ToArray();
		}

		// Use provided products or empty list (service will infer from repo/config if empty)
		var resolvedProducts = (IReadOnlyList<ProductArgument>?)products ?? [];

		// Changelog entries are always keyed by PR number. --use-issue-number was removed.
		if (useIssueNumber)
		{
			collector.EmitError(
				string.Empty,
				"--use-issue-number is no longer supported. Changelog entries are always keyed by PR number. " +
					"For items with no PR use 'changelog note' instead."
			);
			_ = collector.StartAsync(ctx);
			await collector.WaitForDrain();
			await collector.StopAsync(ctx);
			return 1;
		}

		var input = new CreateChangelogArguments
		{
			Title = title,
			Type = type,
			Products = resolvedProducts,
			Subtype = subtype,
			Areas = areas ?? [],
			Prs = parsedPrs,
			Owner = resolvedOwner,
			Repo = resolvedRepo,
			Issues = parsedIssues ?? [],
			Description = description,
			Impact = impact,
			Action = action,
			FeatureId = featureId,
			Highlight = highlight,
			Output = resolvedOutput,
			Config = config?.FullName,
			UsePrNumber = usePrNumber,
			StripTitlePrefix = stripTitlePrefixResolved,
			ExtractReleaseNotes = extractReleaseNotes,
			ExtractIssues = extractIssues,
			Concise = concise,
			StrictFetch = strictFetch
		};

		serviceInvoker.AddCommand(
			service,
			input,
			static async (s, collector, state, ctx) => await s.CreateChangelog(collector, state, ctx)
		);

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>Delete changelog entry files matching a filter.</summary>
	/// <param name="profile">Optional: Profile name from bundle.profiles in config (for example, "elasticsearch-release"). When specified, the second argument is the version or promotion report URL.</param>
	/// <param name="profileArg">Optional: Version number or promotion report URL/path when using a profile (for example, "9.2.0" or "https://buildkite.../promotion-report.html")</param>
	/// <param name="profileReport">Optional: Promotion report, URL list file, or changelog path list file when also providing a version. When provided, the second argument must be a version string and this is the filter source.</param>
	/// <param name="all">Remove all changelogs in the directory. Exactly one filter option must be specified: --all, --products, --prs, --issues, --report, or --files.</param>
	/// <param name="config">Optional: Path to the changelog.yml configuration file. Defaults to 'docs/changelog.yml'</param>
	/// <param name="directory">Optional: Directory containing changelog YAML files. Uses config bundle.directory or defaults to current directory</param>
	/// <param name="dryRun">Print the files that would be removed without deleting them. Valid in both profile and raw mode.</param>
	/// <param name="issues">Filter by issue URLs (comma-separated) or a path to a newline-delimited file containing fully-qualified GitHub issue URLs. Can be specified multiple times.</param>
	/// <param name="files">Filter by changelog YAML paths (comma-separated), or a path to a newline-delimited file containing changelog paths. Can be specified multiple times. Not supported in profile-based commands; pass a path list file as a positional argument instead.</param>
	/// <param name="owner">Optional: GitHub repository owner, which is used when PRs or issues are specified as numbers or when using --release-version. Falls back to bundle.owner in changelog.yml when not specified. If that value is also absent, "elastic" is used.</param>
	/// <param name="products">Filter by products in format "product target lifecycle, ..." (for example, "elasticsearch 9.3.0 ga"). All three parts are required but can be wildcards (*).</param>
	/// <param name="prs">Filter by pull request URLs (comma-separated) or a path to a newline-delimited file containing fully-qualified GitHub PR URLs. Can be specified multiple times.</param>
	/// <param name="releaseVersion">GitHub release tag to use as a filter source (for example, "v9.2.0" or "latest"). Fetches the release, parses PR references from the release notes, and removes changelogs whose PR URLs match — equivalent to passing the PR list using --prs.</param>
	/// <param name="repo">GitHub repository name, which is used when PRs or issues are specified as numbers or when --release-version is used. Falls back to bundle.repo in changelog.yml when not specified. If that value is also absent, the product ID is used.</param>
	/// <param name="report">Optional (option-based mode only): URL or file path to a promotion report. Extracts PR URLs and uses them as the filter. Mutually exclusive with --all, --products, --prs, --release-version, --issues, and --files.</param>
	/// <param name="ctx"></param>
	[CommandIntent(Intent.Destructive | Intent.RequiresConfirmation)]
	[MutationScope(MutationScope.Directory)]
	[NoOptionsInjection]
	public async Task<int> Remove(
		[Argument] string? profile = null,
		[Argument] string? profileArg = null,
		[Argument] string? profileReport = null,
		bool all = false,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		[ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? directory = null,
		[DryRun] bool dryRun = false,
		string[]? issues = null,
		string[]? files = null,
		string? owner = null,
		[ArgumentParser(typeof(ProductInfoParser))] ProductArgumentList? products = null,
		string[]? prs = null,
		string? releaseVersion = null,
		string? repo = null,
		string? report = null,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var service = new ChangelogRemoveService(logFactory, FileSystem, configurationContext);

		var isProfileMode = !string.IsNullOrWhiteSpace(profile);

		// --release-version mode: resolve the release into a PR list and proceed as if --prs was specified
		if (releaseVersion != null)
		{
			if (
				all || (products is { Count: > 0 }) || (prs is { Length: > 0 }) || (issues is { Length: > 0 }) || (files is { Length: > 0 })
			)
			{
				collector.EmitError(
					string.Empty,
					"--release-version is mutually exclusive with --all, --products, --prs, --issues, and --files."
				);
				return 1;
			}

			// Precedence: --repo CLI > bundle.repo config; --owner CLI > bundle.owner config > "elastic"
			var bundleConfig = await new ChangelogConfigurationLoader(
				logFactory,
				configurationContext,
				FileSystem
			).LoadChangelogConfiguration(collector, config?.FullName, ctx);
#pragma warning disable CS0618
			BundleOutputNaming.ValidateBundleRepo(collector, FileSystem, config?.FullName, bundleConfig?.Bundle?.Repo);
			var resolvedRepo = !string.IsNullOrWhiteSpace(repo) ? repo : bundleConfig?.Bundle?.Repo;
			var resolvedOwner = owner ?? bundleConfig?.Bundle?.Owner ?? "elastic";
#pragma warning restore CS0618

			if (string.IsNullOrWhiteSpace(resolvedRepo))
			{
				collector.EmitError(
					string.Empty,
					"--release-version requires --repo to be specified (or bundle.repo set in changelog.yml)."
				);
				return 1;
			}

			IGitHubReleaseService releaseService = new GitHubReleaseService(logFactory);
			IGitHubCommitRangeService commitRangeService = new GitHubCommitRangeService(logFactory);
			var release = await releaseService.FetchReleaseAsync(resolvedOwner, resolvedRepo, releaseVersion, ctx);
			if (release == null)
			{
				collector.EmitError(
					string.Empty,
					$"Failed to fetch release '{releaseVersion}' for {resolvedOwner}/{resolvedRepo}. Ensure the tag exists and credentials are set."
				);
				return 1;
			}

			var previousTagResult = await releaseService.FetchPreviousTagAsync(resolvedOwner, resolvedRepo, release.TagName, ctx);
			if (previousTagResult.Tag == null)
			{
				collector.EmitError(
					string.Empty,
					$"GitHub could not determine the previous release before '{release.TagName}' in {resolvedOwner}/{resolvedRepo}. Cannot derive PR list from commit range."
				);
				return 1;
			}
			var previousTag = previousTagResult.Tag;

			var resolution = await commitRangeService.ResolvePullRequestsAsync(
				collector,
				new CommitRangeArguments { Owner = resolvedOwner, Repo = resolvedRepo, StartRef = previousTag, EndRef = release.TagName },
				ctx
			);
			if (resolution == null)
			{
				collector.EmitError(
					string.Empty,
					$"Failed to resolve PR list from commit range {previousTag}..{release.TagName} for {resolvedOwner}/{resolvedRepo}."
				);
				return 1;
			}

			if (resolution.PullRequests.Count == 0)
			{
				collector.EmitWarning(
					string.Empty,
					$"No PRs found in commit range {previousTag}..{release.TagName} for {resolvedOwner}/{resolvedRepo}. No changelogs will be removed."
				);
				return 0;
			}

			prs = resolution.PullRequests.Select(pr => pr.Url).ToArray();
		}

		var allPrs = ExpandCommaSeparated(prs);
		var allIssues = ExpandCommaSeparated(issues);
		var allFiles = ExpandCommaSeparated(files);

		if (isProfileMode)
		{
			// Profile mode: filter options and --repo/--owner must not be used; all paths and filters come from config
			var forbidden = new List<string>();
			if (all)
				forbidden.Add("--all");
			if (products is { Count: > 0 })
				forbidden.Add("--products");
			if (allPrs.Count > 0)
				forbidden.Add("--prs");
			if (allIssues.Count > 0)
				forbidden.Add("--issues");
			if (allFiles.Count > 0)
				forbidden.Add("--files");
			if (releaseVersion != null)
				forbidden.Add("--release-version");
			if (!string.IsNullOrWhiteSpace(repo))
				forbidden.Add("--repo");
			if (!string.IsNullOrWhiteSpace(owner))
				forbidden.Add("--owner");

			if (forbidden.Count > 0)
			{
				collector.EmitError(
					string.Empty,
					$"When using a profile, the following options are not allowed: {string.Join(", ", forbidden)}. " +
						"All paths and filters are derived from the changelog configuration file."
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			// profileArg is required when profile is specified
			if (string.IsNullOrWhiteSpace(profileArg))
			{
				collector.EmitError(
					string.Empty,
					$"Profile '{profile}' requires a version number or promotion report URL as the second argument"
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}
		}
		else
		{
			// profileReport (3rd positional arg) is only valid in profile mode
			if (!string.IsNullOrWhiteSpace(profileReport))
			{
				collector.EmitError(
					string.Empty,
					"A third positional argument is only valid in profile mode (e.g., 'remove my-profile 2026-02 ./report.html')."
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			// Raw mode: validate product filter parts and apply wildcard shortcut
			if (products is { Count: > 0 })
			{
				foreach (var product in products)
				{
					if (string.IsNullOrWhiteSpace(product.Product))
					{
						collector.EmitError(string.Empty, "--products: product is required (use '*' for wildcard)");
						_ = collector.StartAsync(ctx);
						await collector.WaitForDrain();
						await collector.StopAsync(ctx);
						return 1;
					}

					if (product.Target == null)
					{
						collector.EmitError(
							string.Empty,
							$"--products: target is required for product '{product.Product}' (use '*' for wildcard)"
						);
						_ = collector.StartAsync(ctx);
						await collector.WaitForDrain();
						await collector.StopAsync(ctx);
						return 1;
					}

					if (product.Lifecycle == null)
					{
						collector.EmitError(
							string.Empty,
							$"--products: lifecycle is required for product '{product.Product}' (use '*' for wildcard)"
						);
						_ = collector.StartAsync(ctx);
						await collector.WaitForDrain();
						await collector.StopAsync(ctx);
						return 1;
					}
				}

				// --products * * * is equivalent to --all
				var isAllWildcard = products.Count == 1
					&& products[0].Product == "*"
					&& products[0].Target == "*"
					&& products[0].Lifecycle == "*";

				if (isAllWildcard)
				{
					all = true;
					products = null;
				}
			}
		}

		// In profile mode, directory is derived from the changelog config (not from CLI).
		// In raw mode, pass null when --directory is not specified so ApplyConfigDefaults can consult
		// bundle.directory before falling back to CWD.
		var resolvedDirectory = isProfileMode ? null : directory?.FullName;

		var input = new ChangelogRemoveArguments
		{
			Directory = resolvedDirectory,
			All = all,
			Products = products,
			Prs = allPrs.Count > 0 ? allPrs.ToArray() : null,
			Issues = allIssues.Count > 0 ? allIssues.ToArray() : null,
			Files = allFiles.Count > 0 ? allFiles.ToArray() : null,
			Owner = owner,
			Repo = repo,
			DryRun = dryRun,
			Config = config?.FullName,
			Profile = isProfileMode ? profile : null,
			ProfileArgument = isProfileMode ? profileArg : null,
			ProfileReport = isProfileMode ? profileReport : null,
			Report = !isProfileMode ? report : null
		};

		serviceInvoker.AddCommand(
			service,
			input,
			static async (s, collector, state, ctx) => await s.RemoveChangelogs(collector, state, ctx)
		);

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>
	/// (CI and local) Check a pull request for the release notes. Runs the label check, then the check of the changelog
	/// entry, note and amend files that the PR added or modified, then, when asked, the changelog-file and Impact/Action checks.
	/// Stops at the first failing check. Exits non-zero on any error-level finding; warnings do not block.
	/// </summary>
	/// <remarks>
	/// On GitHub Actions the command reads the pull request from the event payload that <c>GITHUB_EVENT_PATH</c> names.
	/// An option overrides what the payload says. Anywhere else it asks GitHub, which needs <c>GITHUB_TOKEN</c>
	/// unless you pass <c>--pr-labels</c> and <c>--files</c>.
	/// </remarks>
	/// <param name="prNumber">Pull request number to validate.</param>
	/// <param name="config">Path to the changelog configuration file. Defaults to <c>docs/changelog.yml</c>.</param>
	/// <param name="owner">GitHub repository owner. Defaults to the owner inferred from the git remote origin.</param>
	/// <param name="repo">GitHub repository name. Defaults to the repo inferred from the git remote origin.</param>
	/// <param name="prLabels">Comma-separated list of PR labels. Defaults to the labels in the event payload, then to the labels on GitHub. Also validates that <c>type:</c> in an entry matches the label-derived type.</param>
	/// <param name="files">Explicit file list; bypasses GitHub API discovery. Useful for local runs without a token.</param>
	/// <param name="require">Also fail when no changelog entry file references this PR number.</param>
	/// <param name="requireChangelogFile">Fail when the PR has no changelog entry file. This is the changelog-file gate that the shared workflow enables with its <c>require-changelog-file</c> input.</param>
	/// <param name="requireImpactAction">Fail when a breaking-change PR description lacks an Impact and/or Action section.</param>
	/// <param name="stripTitlePrefix">Remove square-bracket prefixes from the PR title when the changelog-file and Impact/Action gates read it.</param>
	/// <param name="headRef">PR head branch ref. Defaults to the event payload, then GitHub. Written to decision metadata when on CI.</param>
	/// <param name="headSha">PR head commit SHA. Defaults to the event payload, then GitHub. Written to decision metadata when on CI.</param>
	/// <param name="isFork">Whether the PR is from a fork. Defaults to the event payload.</param>
	/// <param name="canCommit">Whether the commit strategy allows committing. Defaults to true unless the PR is from a fork that does not allow maintainer edits.</param>
	/// <param name="maintainerCanModify">Whether the fork PR allows maintainer edits. Defaults to the event payload.</param>
	/// <param name="headRepo">Fork repository full name (owner/repo). Defaults to the event payload.</param>
	/// <param name="commentOnSuccess">Keep the release-note outcome comment when the checks pass.</param>
	/// <param name="ct">Cancellation token.</param>
	[NoOptionsInjection]
	public async Task<int> Validate(
		[Argument] int prNumber,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		string? owner = null,
		string? repo = null,
		string? prLabels = null,
		string[]? files = null,
		bool require = false,
		bool requireChangelogFile = false,
		bool requireImpactAction = false,
		bool stripTitlePrefix = false,
		string? headRef = null,
		string? headSha = null,
		bool? isFork = null,
		bool? canCommit = null,
		bool? maintainerCanModify = null,
		string? headRepo = null,
		bool commentOnSuccess = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		// Resolve owner/repo: CLI flag > git remote origin
		var cwd = Directory.GetCurrentDirectory();
		var repoRoot = Paths.FindGitRoot(FileSystem.DirectoryInfo.New(cwd))?.FullName ?? cwd;
		string? gitOwner = null;
		string? gitRepo = null;
		if (GitRemoteConfigurationReader.TryReadOriginUrl(FileSystem, repoRoot, out var originUrl))
			_ = GitHubRemoteParser.TryParseGitHubComOwnerRepo(originUrl, out gitOwner, out gitRepo);
		var resolvedOwner = owner ?? gitOwner ?? "";
		var resolvedRepo = repo ?? gitRepo ?? "";

		// Resolve config: CLI flag > docs/changelog.yml
		var configPath = config?.FullName ?? FileSystem.Path.Join(repoRoot, "docs", "changelog.yml");

		var fileSystem = RunnerTempFileSystem.ForEvaluatePr(environmentVariables);
		IGitHubPrService prService = new GitHubPrService(logFactory);
		var overrides = new PrCheckOverrides
		{
			Labels = prLabels?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
			HeadRef = string.IsNullOrEmpty(headRef) ? null : headRef,
			HeadSha = string.IsNullOrEmpty(headSha) ? null : headSha,
			HeadRepo = headRepo,
			IsFork = isFork,
			CanCommit = canCommit,
			MaintainerCanModify = maintainerCanModify
		};
		var pr = await new PrCheckContextResolver(prService, environmentVariables, new FileSystem()).ResolveAsync(
			prNumber,
			resolvedOwner,
			resolvedRepo,
			overrides,
			ctx
		);

		if (pr.LabelsKnown)
		{
			var labelService = new ChangelogLabelValidationService(
				logFactory,
				configurationContext,
				githubActionsService,
				fileSystem,
				environmentVariables
			);
			var labelArgs = new ValidateLabelsArguments
			{
				Config = configPath,
				PrLabels = pr.Labels,
				PrNumber = prNumber,
				HeadRef = pr.HeadRef,
				HeadSha = pr.HeadSha,
				IsFork = pr.IsFork,
				CanCommit = pr.CanCommit,
				MaintainerCanModify = pr.MaintainerCanModify,
				HeadRepo = pr.HeadRepo,
				ConfigFile = configPath,
				CommentOnSuccess = commentOnSuccess
			};
			serviceInvoker.AddCommand(
				labelService,
				labelArgs,
				static async (s, collector, state, ctx) => await s.ValidateLabels(collector, state, ctx)
			);
		}

		var entryService = new ChangelogEntryValidationService(
			logFactory,
			configurationContext,
			prService,
			fileSystem,
			environmentVariables,
			releaseStatusFetcher: new CdnChangelogFetcher(logFactory, new FileSystem())
		);
		var entryArgs = new ValidateEntriesArguments
		{
			ConfigFile = configPath,
			Owner = resolvedOwner,
			Repo = resolvedRepo,
			PrNumber = prNumber,
			PrLabels = pr.LabelsKnown ? pr.Labels : null,
			Files = files,
			RequireChangelogFile = require,
			HeadRef = pr.HeadRef,
			HeadSha = pr.HeadSha,
			IsFork = pr.IsFork,
			CanCommit = pr.CanCommit,
			MaintainerCanModify = pr.MaintainerCanModify,
			HeadRepo = pr.HeadRepo,
			CommentOnSuccess = commentOnSuccess
		};
		serviceInvoker.AddCommand(
			entryService,
			entryArgs,
			static async (s, collector, state, ctx) => await s.ValidateEntries(collector, state, ctx)
		);

		if (requireChangelogFile || requireImpactAction)
			await AddPrGate(
				serviceInvoker,
				pr,
				new PrGateRequest(
					configPath,
					resolvedOwner,
					resolvedRepo,
					requireChangelogFile,
					requireImpactAction,
					stripTitlePrefix,
					commentOnSuccess
				),
				prService,
				ctx
			);

		return await serviceInvoker.InvokeAsync(ctx);
	}

	private sealed record PrGateRequest(
		string Config,
		string Owner,
		string Repo,
		bool RequireChangelogFile,
		bool RequireImpactAction,
		bool StripTitlePrefix,
		bool CommentOnSuccess
	);

	private async Task AddPrGate(
		ServiceInvoker serviceInvoker,
		PrCheckContext pr,
		PrGateRequest request,
		IGitHubPrService prService,
		Cancel ctx
	)
	{
		if (!pr.LabelsKnown)
		{
			collector.EmitGlobalError(
				"Cannot run the changelog-file and Impact/Action checks: the pull request labels are unknown. Pass --pr-labels or set GITHUB_TOKEN."
			);
			return;
		}

		var fileSystem = RunnerTempFileSystem.ForEvaluatePr(environmentVariables);
		var prBodyFile = environmentVariables.GetEnvironmentVariable("PR_BODY_FILE");
		var prBody = !string.IsNullOrWhiteSpace(prBodyFile)
			? await ChangelogPrBodyReader.ReadAsync(prBodyFile, collector, fileSystem, ctx)
			: environmentVariables.GetEnvironmentVariable("PR_BODY") ?? pr.Body;

		var service = new ChangelogPrEvaluationService(
			logFactory,
			configurationContext,
			prService,
			githubActionsService,
			fileSystem,
			environmentVariables
		);
		var args = new EvaluatePrArguments
		{
			Config = request.Config,
			Owner = request.Owner,
			Repo = request.Repo,
			PrNumber = pr.PrNumber,
			PrTitle = pr.Title,
			PrBody = prBody,
			PrLabels = pr.Labels,
			HeadRef = pr.HeadRef,
			HeadSha = pr.HeadSha,
			EventAction = pr.EventAction,
			TitleChanged = pr.TitleChanged,
			BodyChanged = pr.BodyChanged,
			StripTitlePrefix = request.StripTitlePrefix,
			RequireChangelogFile = request.RequireChangelogFile,
			RequireImpactAction = request.RequireImpactAction,
			IsFork = pr.IsFork,
			CanCommit = pr.CanCommit,
			MaintainerCanModify = pr.MaintainerCanModify,
			HeadRepo = pr.HeadRepo,
			CommentOnSuccess = request.CommentOnSuccess
		};
		serviceInvoker.AddCommand(service, args, static async (s, collector, state, ctx) => await s.EvaluatePr(collector, state, ctx));
	}

	/// <summary>Aggregate changelog entries matching a filter into a single bundle YAML.</summary>
	/// <remarks>
	/// <para><b>Profile-based commands</b> (<c>bundle &lt;profile&gt; &lt;version|report&gt; [report] [--plan]</c>): filters, paths, repo metadata,
	/// description, hide-features, and release-date behaviour come from <c>changelog.yml</c>. <c>--description</c> and
	/// <c>--description-file</c> are allowed in profile-based commands only when neither <c>bundle.description</c> nor
	/// the profile's <c>description</c> is set. Only <c>--plan</c> is otherwise supported
	/// alongside profile positional arguments; other flags documented below as unsupported in profile-based commands must be set in
	/// configuration instead. Config is auto-discovered from <c>./changelog.yml</c> or <c>./docs/changelog.yml</c>. Use
	/// <c>bundle.release_dates</c> or <c>bundle.profiles.&lt;name&gt;.release_dates</c> to control auto-population;
	/// <c>--release-date</c> and <c>--no-release-date</c> require option-based mode.</para>
	/// <para><b>Option-based mode</b> (no profile argument): exactly one filter must be specified —
	/// <c>--all</c>, <c>--input-products</c>, <c>--prs</c>, <c>--issues</c>, <c>--release-version</c>, <c>--report</c>, or <c>--files</c>.</para>
	/// </remarks>
	/// <param name="profile">Profile name from <c>bundle.profiles</c> in config (for example, "elasticsearch-release"). Used as the first positional argument in profile-based commands. The equivalent configuration entry is <c>bundle.profiles.&lt;name&gt;</c>.</param>
	/// <param name="profileArg">Version number or promotion report URL/path when using a profile (for example, "9.2.0" or "https://buildkite.../promotion-report.html"). Required second positional argument in profile-based commands.</param>
	/// <param name="profileReport">Promotion report, URL list file, or changelog path list file when also providing a version. When provided, the second argument must be a version string and this is the filter source (for example, "bundle serverless-release 2026-02 ./report.html"). Optional third positional argument in profile-based commands.</param>
	/// <param name="all">Include all changelogs in the directory. This option is not supported in profile-based commands. The equivalent configuration option is <c>bundle.profiles.&lt;name&gt;.products: "* * *"</c>.</param>
	/// <param name="config">Path to the changelog.yml configuration file. Defaults to 'docs/changelog.yml' in option-based mode. This option is not supported in profile-based commands; configuration is auto-discovered.</param>
	/// <param name="directory">Directory containing changelog YAML files. Uses config <c>bundle.directory</c> or defaults to current directory. This option is not supported in profile-based commands. The equivalent configuration option is <c>bundle.directory</c>.</param>
	/// <param name="description">Bundle description text with placeholder support ({version}, {lifecycle}, {owner}, {repo}). Overrides <c>bundle.description</c> from config. In option-based mode, placeholders require --output-products. In profile-based commands, allowed only when neither <c>bundle.description</c> nor the profile <c>description</c> is set. Mutually exclusive with --description-file.</param>
	/// <param name="descriptionFile">Path to a UTF-8 file whose contents are the bundle description, or <c>-</c> to read from stdin. Same placeholder rules as --description. Mutually exclusive with --description. In profile-based commands, allowed only when neither <c>bundle.description</c> nor the profile <c>description</c> is set.</param>
	/// <param name="hideFeatures">Feature IDs (comma-separated) or a path to a newline-delimited file. Entries with matching feature-id values are hidden when the bundle is rendered. This option is not supported in profile-based commands. The equivalent configuration option is <c>bundle.profiles.&lt;name&gt;.hide_features</c>.</param>
	/// <param name="noReleaseDate">Skip auto-population of release date in the bundle. Mutually exclusive with --release-date. This option is not supported in profile-based commands. The equivalent configuration options are <c>bundle.release_dates: false</c> or <c>bundle.profiles.&lt;name&gt;.release_dates: false</c>.</param>
	/// <param name="releaseDate">Explicit release date for the bundle in YYYY-MM-DD format. Overrides auto-population behaviour. Mutually exclusive with --no-release-date. This option is not supported in profile-based commands; use option-based mode, or set <c>bundle.release_dates</c> in configuration to control auto-population.</param>
	/// <param name="inputProducts">Filter by products in format "product target lifecycle, ..." (for example, "cloud-serverless 2025-12-02 ga, cloud-serverless 2025-12-06 beta"). All three parts are required but can be wildcards (*). A non-wildcard target matches products[].versions (changelog note) or a legacy target; not supported when sourcing from the CDN. This option is not supported in profile-based commands. The equivalent configuration option is <c>bundle.profiles.&lt;name&gt;.products</c>.</param>
	/// <param name="issues">Filter by issue URLs (comma-separated), or a path to a newline-delimited file containing fully-qualified GitHub issue URLs. Can be specified multiple times. This option is not supported in profile-based commands. Pass a promotion report as the second or third positional argument instead, or set <c>source: github_release</c> on the profile.</param>
	/// <param name="output">Output path for the bundled changelog. A .yml/.yaml file is used as-is. A directory, or omitting this option, writes <c>{repo}-{product}-{version}.yaml</c> (from --repo / bundle.repo / git origin, --output-products then --input-products, then --release-version). Warns and writes changelog-bundle.yaml if product or version cannot be resolved, or <c>{product}-{version}.yaml</c> if no repo resolves. Not supported in profile-based commands; the equivalent configuration option is <c>bundle.profiles.&lt;name&gt;.output_directory</c> (directory only; same convention for the file name).</param>
	/// <param name="outputProducts">Explicitly set the products array in the output file in format "product target lifecycle, ...". This option is not supported in profile-based commands. The equivalent configuration option is <c>bundle.profiles.&lt;name&gt;.output_products</c>.</param>
	/// <param name="owner">GitHub repository owner for PR/issue numbers or --release-version. Falls back to <c>bundle.owner</c> or "elastic". This option is not supported in profile-based commands. The equivalent configuration options are <c>bundle.owner</c> or <c>bundle.profiles.&lt;name&gt;.owner</c>.</param>
	/// <param name="branch">Branch whose CDN changelog entry pool (<c>changelog/{org}/{repo}/{branch}/...</c>) is sourced from. Falls back to <c>bundle.branch</c> or "main". This option is not supported in profile-based commands. The equivalent configuration options are <c>bundle.branch</c> or <c>bundle.profiles.&lt;name&gt;.branch</c>.</param>
	/// <param name="prs">Filter by pull request URLs (comma-separated), or a path to a newline-delimited file containing fully-qualified GitHub PR URLs. Can be specified multiple times. This option is not supported in profile-based commands. Pass a promotion report as the second or third positional argument instead, or set <c>source: github_release</c> on the profile.</param>
	/// <param name="files">Filter by changelog YAML paths (comma-separated), or a path to a newline-delimited file containing changelog paths. Can be specified multiple times. When entries are sourced from the CDN, paths are matched to pool entries by file name and do not need to exist locally; with local sourcing (--force-local, --directory, or bundle.use_local_changelogs) the paths must exist on disk. This option is not supported in profile-based commands; pass a path list file as the second or third positional argument instead.</param>
	/// <param name="startGitRef">Start ref (exclusive) of a git commit range to bundle, for example the previously published endpoint ref. Must be provided together with --end-git-ref; the start ref is never inferred. The PR list is derived from the range itself (GitHub compare API + GraphQL associatedPullRequests), each PR's entry is sourced pool-first with PR-metadata fallback, and requires GITHUB_TOKEN. Supported in profile-based commands (for example, 'bundle serverless-release 2026-08-13 --start-git-ref abc123 --end-git-ref def456'); mutually exclusive with all other filter options.</param>
	/// <param name="endGitRef">End ref (inclusive) of the git commit range to bundle — the currently published endpoint ref. Must be provided together with --start-git-ref. Recorded in the bundle output as the <c>git_ref</c> metadata field.</param>
	/// <param name="dryRun">Resolve the commit range and print the run report (resolved PR list with per-PR entry source: pool, inferred, or missing) as Markdown without writing a bundle. Only valid together with --start-git-ref/--end-git-ref. Supported in profile-based commands.</param>
	/// <param name="forceLocal">Force local entry sourcing for this run (equivalent to <c>bundle.use_local_changelogs: true</c> without editing config). Allowed in profile-based commands. Skips automatic inclusion of CDN changelog notes that match output_products.</param>
	/// <param name="repo">GitHub repository name for PR/issue numbers or --release-version. Falls back to <c>bundle.repo</c> or the product ID. This option is not supported in profile-based commands. The equivalent configuration options are <c>bundle.repo</c> or <c>bundle.profiles.&lt;name&gt;.repo</c>.</param>
	/// <param name="report">URL or file path to a promotion report; extracts PR URLs as the filter. This option is not supported in profile-based commands. Pass the report as the second or third positional argument instead.</param>
	/// <param name="releaseVersion">GitHub release tag to use as a filter source (for example, "v9.2.0" or "latest"). Fetches PR references from release notes. This option is not supported in profile-based commands. The equivalent configuration option is <c>bundle.profiles.&lt;name&gt;.source: github_release</c>.</param>
	/// <param name="cacheDir">Directory of the cache that remembers, between runs, which pull request each commit of a range belongs to. Defaults to the application data of docs-builder. Anything unused for 30 days is dropped.</param>
	/// <param name="noCache">Do not read or write the cache of commit ranges.</param>
	/// <param name="plan">Emit GitHub Actions step outputs (<c>needs_network</c>, <c>needs_github_token</c>, <c>output_path</c>, and <c>cdn_url</c> when a product is resolvable) describing network requirements, the resolved output path, and the public CDN URL of the scrubbed bundle, then exit without generating the bundle. Intended for CI actions. Supported in profile-based commands.</param>
	/// <param name="ctx"></param>
	[Hidden(Schema = true)]
	[NoOptionsInjection]
	public async Task<int> Bundle(
		[Argument] string? profile = null,
		[Argument] string? profileArg = null,
		[Argument] string? profileReport = null,
		bool all = false,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		[ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? directory = null,
		string? description = null,
		string? descriptionFile = null,
		string[]? hideFeatures = null,
		bool noReleaseDate = false,
		string? releaseDate = null,
		[ArgumentParser(typeof(ProductInfoParser))] ProductArgumentList? inputProducts = null,
		string? output = null,
		[ArgumentParser(typeof(ProductInfoParser))] ProductArgumentList? outputProducts = null,
		string[]? issues = null,
		string[]? files = null,
		bool forceLocal = false,
		string? owner = null,
		string? branch = null,
		bool plan = false,
		string[]? prs = null,
		string? releaseVersion = null,
		string? repo = null,
		string? report = null,
		string? startGitRef = null,
		string? endGitRef = null,
		bool dryRun = false,
		[ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? cacheDir = null,
		bool noCache = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var cache = ChangelogCache.Create(cacheDir, noCache, _logger);
		var service = new ChangelogBundlingService(logFactory, FileSystem, configurationContext, cache: cache);

		var isProfileMode = !string.IsNullOrWhiteSpace(profile);
		var isGitRefMode = !string.IsNullOrWhiteSpace(startGitRef) || !string.IsNullOrWhiteSpace(endGitRef);

		if (isGitRefMode && (string.IsNullOrWhiteSpace(startGitRef) || string.IsNullOrWhiteSpace(endGitRef)))
		{
			collector.EmitError(
				string.Empty,
				"--start-git-ref and --end-git-ref must be provided together; the start ref is never inferred from previous bundles."
			);
			return 1;
		}

		if (dryRun && !isGitRefMode)
		{
			collector.EmitError(
				string.Empty,
				"--dry-run is only supported when bundling a git commit range (--start-git-ref/--end-git-ref)."
			);
			return 1;
		}

		if (isGitRefMode && releaseVersion != null)
		{
			collector.EmitError(string.Empty, "--start-git-ref/--end-git-ref and --release-version are mutually exclusive.");
			return 1;
		}

		// --release-version mode: resolve the release into a PR list and proceed as if --prs was specified
		if (releaseVersion != null)
		{
			if (
				all
				|| (inputProducts is { Count: > 0 })
				|| (prs is { Length: > 0 })
				|| (issues is { Length: > 0 })
				|| (files is { Length: > 0 })
			)
			{
				collector.EmitError(
					string.Empty,
					"--release-version is mutually exclusive with --all, --input-products, --prs, --issues, and --files."
				);
				return 1;
			}

			if (!plan)
			{
				// Precedence: --repo CLI > bundle.repo config; --owner CLI > bundle.owner config > "elastic"
				var bundleConfig = await new ChangelogConfigurationLoader(
					logFactory,
					configurationContext,
					FileSystem
				).LoadChangelogConfiguration(collector, config?.FullName, ctx);
#pragma warning disable CS0618
				BundleOutputNaming.ValidateBundleRepo(collector, FileSystem, config?.FullName, bundleConfig?.Bundle?.Repo);
				var resolvedRepo = !string.IsNullOrWhiteSpace(repo) ? repo : bundleConfig?.Bundle?.Repo;
				var resolvedOwner = owner ?? bundleConfig?.Bundle?.Owner ?? "elastic";
#pragma warning restore CS0618

				if (string.IsNullOrWhiteSpace(resolvedRepo))
				{
					collector.EmitError(
						string.Empty,
						"--release-version requires --repo to be specified (or bundle.repo set in changelog.yml)."
					);
					return 1;
				}

				IGitHubReleaseService releaseService = new GitHubReleaseService(logFactory);
				IGitHubCommitRangeService commitRangeService = new GitHubCommitRangeService(logFactory, cache: cache);
				var release = await releaseService.FetchReleaseAsync(resolvedOwner, resolvedRepo, releaseVersion, ctx);
				if (release == null)
				{
					collector.EmitError(
						string.Empty,
						$"Failed to fetch release '{releaseVersion}' for {resolvedOwner}/{resolvedRepo}. Ensure the tag exists and credentials are set."
					);
					return 1;
				}

				var previousTagResult = await releaseService.FetchPreviousTagAsync(resolvedOwner, resolvedRepo, release.TagName, ctx);
				if (previousTagResult.Tag == null)
				{
					collector.EmitError(
						string.Empty,
						$"GitHub could not determine the previous release before '{release.TagName}' in {resolvedOwner}/{resolvedRepo}. Cannot derive PR list from commit range."
					);
					return 1;
				}
				var previousTag = previousTagResult.Tag;

				var resolution = await commitRangeService.ResolvePullRequestsAsync(
					collector,
					new CommitRangeArguments
					{
						Owner = resolvedOwner,
						Repo = resolvedRepo,
						StartRef = previousTag,
						EndRef = release.TagName
					},
					ctx
				);
				if (resolution == null)
				{
					collector.EmitError(
						string.Empty,
						$"Failed to resolve PR list from commit range {previousTag}..{release.TagName} for {resolvedOwner}/{resolvedRepo}."
					);
					return 1;
				}

				if (resolution.PullRequests.Count == 0)
				{
					collector.EmitWarning(
						string.Empty,
						$"No PRs found in commit range {previousTag}..{release.TagName} for {resolvedOwner}/{resolvedRepo}. No bundle will be created."
					);
					return 0;
				}

				prs = resolution.PullRequests.Select(pr => pr.Url).ToArray();
			}
		}

		var allPrs = ExpandCommaSeparated(prs);
		var allIssues = ExpandCommaSeparated(issues);
		var allFiles = ExpandCommaSeparated(files);

		// Validate filter/output options against profile mode
		if (isProfileMode)
		{
			var forbidden = new List<string>();
			if (all)
				forbidden.Add("--all");
			if (inputProducts is { Count: > 0 })
				forbidden.Add("--input-products");
			if (outputProducts is { Count: > 0 })
				forbidden.Add("--output-products");
			if (allPrs.Count > 0)
				forbidden.Add("--prs");
			if (allIssues.Count > 0)
				forbidden.Add("--issues");
			if (allFiles.Count > 0)
				forbidden.Add("--files");
			if (!string.IsNullOrWhiteSpace(report))
				forbidden.Add("--report");
			if (!string.IsNullOrWhiteSpace(output))
				forbidden.Add("--output");
			if (!string.IsNullOrWhiteSpace(repo))
				forbidden.Add("--repo");
			if (!string.IsNullOrWhiteSpace(owner))
				forbidden.Add("--owner");
			if (hideFeatures is { Length: > 0 })
				forbidden.Add("--hide-features");
			if (config != null)
				forbidden.Add("--config");
			if (directory != null)
				forbidden.Add("--directory");

			if (forbidden.Count > 0)
			{
				collector.EmitError(
					string.Empty,
					$"When using a profile, the following options are not allowed: {string.Join(", ", forbidden)}. " +
						"All paths and filters are derived from the changelog configuration file."
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}
		}
		else
		{
			// profileReport (3rd positional arg) is only valid in profile mode
			if (!string.IsNullOrWhiteSpace(profileReport))
			{
				collector.EmitError(
					string.Empty,
					"A third positional argument is only valid in profile mode (e.g., 'bundle my-profile 2026-02 ./report.html')."
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			// Raw mode: require exactly one filter option
			var specifiedFilters = new List<string>();
			if (all)
				specifiedFilters.Add("--all");
			if (inputProducts != null && inputProducts.Count > 0)
				specifiedFilters.Add("--input-products");
			if (allPrs.Count > 0)
				specifiedFilters.Add("--prs");
			if (allIssues.Count > 0)
				specifiedFilters.Add("--issues");
			if (allFiles.Count > 0)
				specifiedFilters.Add("--files");
			if (!string.IsNullOrWhiteSpace(report))
				specifiedFilters.Add("--report");
			if (isGitRefMode)
				specifiedFilters.Add("--start-git-ref/--end-git-ref");

			if (specifiedFilters.Count == 0)
			{
				// --plan with no filters and no profile: auto-resolve the release mode from the config.
				// If the config has no profiles → gh-release mode; otherwise the caller must name a profile.
				if (plan)
				{
					var bundleConfigLoader = new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem);
					var bundleConfig = await bundleConfigLoader.LoadChangelogConfiguration(collector, config?.FullName, ctx);

					var profiles = bundleConfig?.Bundle?.Profiles;
					if (profiles is { Count: > 0 })
					{
						var profileNames = string.Join(", ", profiles.Keys);
						collector.EmitError(
							string.Empty,
							$"--plan without a profile: the config has {profiles.Count} profile(s) ({profileNames}). " +
								"Pass the profile name as the first argument (e.g. 'bundle my-profile 9.2.0 --plan')."
						);
						_ = collector.StartAsync(ctx);
						await collector.WaitForDrain();
						await collector.StopAsync(ctx);
						return 1;
					}

					// No profiles → gh-release mode. Resolve the output path the same way gh-release would.
					var ghReleaseOutput = bundleConfig?.Bundle?.OutputDirectory ?? bundleConfig?.Bundle?.Directory;

					await githubActionsService.SetOutputAsync("mode", "gh-release");
					await githubActionsService.SetOutputAsync("needs_network", "true");
					await githubActionsService.SetOutputAsync("needs_github_token", "true");
					if (ghReleaseOutput != null)
						await githubActionsService.SetOutputAsync("output_path", ghReleaseOutput);
					return 0;
				}

				collector.EmitError(
					string.Empty,
					"At least one filter option must be specified: --all, --input-products, --prs, --issues, --report, --files, --start-git-ref/--end-git-ref, or use a profile (e.g., 'bundle elasticsearch-release 9.2.0')"
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}

			if (specifiedFilters.Count > 1)
			{
				collector.EmitError(
					string.Empty,
					$"Multiple filter options cannot be specified together. You specified: {string.Join(", ", specifiedFilters)}. Please use only one filter option: --all, --input-products, --prs, --issues, --report, --files, or --start-git-ref/--end-git-ref"
				);
				_ = collector.StartAsync(ctx);
				await collector.WaitForDrain();
				await collector.StopAsync(ctx);
				return 1;
			}
		}

		// Validate that if inputProducts is provided, all three parts (product, target, lifecycle) are present for each entry
		// They can be wildcards (*) but must be present
		if (inputProducts != null && inputProducts.Count > 0)
		{
			foreach (var product in inputProducts)
			{
				if (string.IsNullOrWhiteSpace(product.Product))
				{
					collector.EmitError(string.Empty, "--input-products: product is required (use '*' for wildcard)");
					_ = collector.StartAsync(ctx);
					await collector.WaitForDrain();
					await collector.StopAsync(ctx);
					return 1;
				}

				// When --input-products is used, target and lifecycle are required (but can be "*")
				// If they're null, it means they weren't provided in the input
				if (product.Target == null)
				{
					collector.EmitError(
						string.Empty,
						$"--input-products: target is required for product '{product.Product}' (use '*' for wildcard)"
					);
					_ = collector.StartAsync(ctx);
					await collector.WaitForDrain();
					await collector.StopAsync(ctx);
					return 1;
				}

				if (product.Lifecycle == null)
				{
					collector.EmitError(
						string.Empty,
						$"--input-products: lifecycle is required for product '{product.Product}' (use '*' for wildcard)"
					);
					_ = collector.StartAsync(ctx);
					await collector.WaitForDrain();
					await collector.StopAsync(ctx);
					return 1;
				}
			}

			// Check if --input-products * * * is specified (equivalent to --all)
			var isAllWildcard = inputProducts.Count == 1
				&& inputProducts[0].Product == "*"
				&& inputProducts[0].Target == "*"
				&& inputProducts[0].Lifecycle == "*";

			if (isAllWildcard)
			{
				all = true;
				inputProducts = null; // Clear inputProducts so service treats it as --all
			}
		}

		// Process and validate output parameter
		string? processedOutput = null;
		if (!string.IsNullOrWhiteSpace(output))
		{
			var outputLower = output.ToLowerInvariant();
			var endsWithYml = outputLower.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);
			var endsWithYaml = outputLower.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);

			if (endsWithYml || endsWithYaml)
			{
				// It's a file path - use as-is
				processedOutput = output;
			}
			else
			{
				// Check if it has a file extension (other than .yml/.yaml)
				var extension = Path.GetExtension(output);
				if (!string.IsNullOrEmpty(extension))
				{
					// Has an extension that's not .yml/.yaml - this is invalid
					collector.EmitError(
						string.Empty,
						$"--output: If a filename is provided, it must end in .yml or .yaml. Found: {extension}"
					);
					_ = collector.StartAsync(ctx);
					await collector.WaitForDrain();
					await collector.StopAsync(ctx);
					return 1;
				}

				// Directory: the service joins the conventional file name (or changelog-bundle.yaml).
				processedOutput = output;
			}
		}

		var descriptionResult = await ResolveBundleDescription(collector, description, descriptionFile, clearDescription: false, ctx);
		if (!descriptionResult.Success)
		{
			_ = collector.StartAsync(ctx);
			await collector.WaitForDrain();
			await collector.StopAsync(ctx);
			return 1;
		}
		var resolvedDescription = descriptionResult.HasPatch ? descriptionResult.Value : null;

		// --plan mode: resolve config/profile metadata and set CI outputs without executing
		if (plan)
		{
			var planInput = new BundleChangelogsArguments
			{
				Output = processedOutput,
				Profile = profile,
				ProfileArgument = profileArg,
				ProfileReport = isProfileMode ? profileReport : null,
				Files = allFiles.Count > 0 ? allFiles.ToArray() : null,
				ForceLocal = forceLocal,
				Directory = directory?.FullName,
				InputProducts = inputProducts,
				OutputProducts = outputProducts,
				Repo = repo,
				ReleaseVersion = releaseVersion,
				Config = config?.FullName,
				Description = resolvedDescription,
				StartGitRef = startGitRef,
				EndGitRef = endGitRef
			};
			var planResult = await service.PlanBundleAsync(collector, planInput, releaseVersion != null, ctx);
			if (planResult == null)
				return 1;

			await githubActionsService.SetOutputAsync("mode", planResult.Mode ?? "bundle");
			await githubActionsService.SetOutputAsync("needs_network", planResult.NeedsNetwork ? "true" : "false");
			await githubActionsService.SetOutputAsync("needs_github_token", planResult.NeedsGithubToken ? "true" : "false");
			if (planResult.OutputPath != null)
				await githubActionsService.SetOutputAsync("output_path", planResult.OutputPath);
			if (planResult.CdnUrl != null)
				await githubActionsService.SetOutputAsync("cdn_url", planResult.CdnUrl);
			return 0;
		}

		// Validate release date flags
		if (noReleaseDate && !string.IsNullOrWhiteSpace(releaseDate))
		{
			collector.EmitError(string.Empty, "--no-release-date and --release-date are mutually exclusive.");
			return 1;
		}

		// Profile mode doesn't support release date CLI flags (use YAML configuration instead)
		if (isProfileMode && (noReleaseDate || !string.IsNullOrWhiteSpace(releaseDate)))
		{
			var forbidden = new List<string>();
			if (noReleaseDate)
				forbidden.Add("--no-release-date");
			if (!string.IsNullOrWhiteSpace(releaseDate))
				forbidden.Add("--release-date");

			collector.EmitError(
				string.Empty,
				$"Profile mode does not support {string.Join(" and ", forbidden)}. " +
					"Use bundle.release_dates or bundle.profiles.<name>.release_dates in changelog.yml instead."
			);
			return 1;
		}

		// Validate release date format if provided
		if (!string.IsNullOrWhiteSpace(releaseDate) && !DateOnly.TryParseExact(releaseDate, "yyyy-MM-dd", out _))
		{
			collector.EmitError(string.Empty, $"Invalid --release-date format '{releaseDate}'. Expected YYYY-MM-DD format.");
			return 1;
		}

		var allFeatureIdsForBundle = ExpandCommaSeparated(hideFeatures);

		var input = new BundleChangelogsArguments
		{
			Directory = directory?.FullName,
			Output = processedOutput,
			All = all,
			InputProducts = inputProducts,
			OutputProducts = outputProducts,
			Prs = allPrs.Count > 0 ? allPrs.ToArray() : null,
			Issues = allIssues.Count > 0 ? allIssues.ToArray() : null,
			Files = allFiles.Count > 0 ? allFiles.ToArray() : null,
			ForceLocal = forceLocal,
			Owner = owner,
			Repo = repo,
			ReleaseVersion = releaseVersion,
			Branch = branch,
			Profile = profile,
			ProfileArgument = profileArg,
			ProfileReport = isProfileMode ? profileReport : null,
			Report = !isProfileMode ? report : null,
			Config = config?.FullName,
			HideFeatures = allFeatureIdsForBundle.Count > 0 ? allFeatureIdsForBundle.ToArray() : null,
			Description = resolvedDescription,
			ReleaseDate = releaseDate,
			SuppressReleaseDate = noReleaseDate,
			StartGitRef = startGitRef,
			EndGitRef = endGitRef,
			DryRun = dryRun
		};

		string? bundlePath = null;
		input = input with { OnBundlePathResolved = path => bundlePath = path };
		serviceInvoker.AddCommand(
			service,
			input,
			static async (s, collector, state, ctx) => await s.BundleChangelogs(collector, state, ctx)
		);

		var exitCode = await serviceInvoker.InvokeAsync(ctx);
		if (cache is not null)
			await cache.SaveAsync(ctx);
		if (bundlePath != null)
			await githubActionsService.SetOutputAsync("bundle_path", bundlePath);
		return exitCode;
	}

	/// <summary>Render one or more changelog bundles to Markdown or AsciiDoc.</summary>
	/// <param name="input">Required: Bundle input(s) in format "bundle-file-path|repo|link-visibility" (use pipe as delimiter). To merge multiple bundles, separate them with commas. Only bundle-file-path is required. link-visibility can be "hide-links" or "keep-links" (default). Use "hide-links" for private repositories; when set, all PR and issue links for each affected entry are hidden (entries may have multiple links via the prs and issues arrays). Paths support tilde (~) expansion and relative paths.</param>
	/// <param name="config">Optional: Path to the changelog.yml configuration file. Defaults to 'docs/changelog.yml'</param>
	/// <param name="fileType">Optional: Output file type. Valid values: "markdown", "asciidoc", or "gfm". Defaults to "markdown"</param>
	/// <param name="hideFeatures">Filter by feature IDs (comma-separated), or a path to a newline-delimited file containing feature IDs. Can be specified multiple times. Entries with matching feature-id values will be commented out in the output.</param>
	/// <param name="output">Optional: Output directory for rendered files. Defaults to current directory</param>
	/// <param name="subsections">Optional: Group entries by area/component in subsections. For breaking changes with a subtype, groups by subtype instead of area. Defaults to false</param>
	/// <param name="dropdowns">Optional: Render separated types (breaking changes, deprecations, known issues, highlights) as MyST dropdowns. When false (default), renders as flattened bulleted lists. Defaults to false</param>
	/// <param name="noDescriptions">Optional: Hide changelog descriptions from output. When enabled, entry titles, PR/issue links, impact, and action sections remain visible. Bundle-level descriptions are unaffected. Defaults to false</param>
	/// <param name="title">Optional: Title to use for section headers in output files. Defaults to version from first bundle</param>
	/// <param name="ctx"></param>
	[Hidden(Schema = true)]
	[NoOptionsInjection]
	public async Task<int> Render(
		string[]? input = null,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		string? fileType = "markdown",
		string[]? hideFeatures = null,
		string? output = null,
		bool subsections = false,
		bool dropdowns = false,
		bool noDescriptions = false,
		string? title = null,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var service = new ChangelogRenderingService(logFactory, FileSystem, configurationContext);

		var allFeatureIds = ExpandCommaSeparated(hideFeatures);

		ChangelogFileType? ft = fileType?.ToLowerInvariant() switch
		{
			"markdown" => ChangelogFileType.Markdown,
			"asciidoc" => ChangelogFileType.Asciidoc,
			"gfm" => ChangelogFileType.Gfm,
			_ => null
		};
		if (ft is null)
		{
			collector.EmitError(string.Empty, $"Invalid file-type '{fileType}'. Valid values are 'markdown', 'asciidoc', or 'gfm'.");
			return 1;
		}

		// Parse each --input value into BundleInput objects
		var bundles = BundleInputParser.ParseAll(input);

		var renderInput = new RenderChangelogsArguments
		{
			Bundles = bundles,
			Output = output,
			Title = title,
			Subsections = subsections,
			Dropdowns = dropdowns,
			HideDescriptions = noDescriptions,
			HideFeatures = allFeatureIds.Count > 0 ? allFeatureIds.ToArray() : null,
			FileType = ft.Value,
			Config = config?.FullName
		};

		serviceInvoker.AddCommand(
			service,
			renderInput,
			static async (s, collector, state, ctx) => await s.RenderChangelogs(collector, state, ctx)
		);

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>Recreate individual changelog YAML files from a bundle using changelog add and changelog note.</summary>
	/// <remarks>
	/// Writes one file per bundle entry through the same writers as <c>changelog add</c> (PR-anchored)
	/// and <c>changelog note</c> (no PR, or products with versions). Filenames follow add and note rules,
	/// not the bundle <c>file.name</c> provenance. Checksums are not reproduced.
	/// Bundles that were scrubbed during <c>changelog upload</c> (public-bucket copies) have their
	/// private PRs and issues removed, so they are less likely to unpack successfully. Prefer the
	/// private-side bundle YAML.
	/// </remarks>
	/// <param name="bundle">Local bundle or amend YAML file to unpack. The file must exist on disk; CDN locators such as /bundle/{product}/{file}.yaml are not accepted. A parent bundle is merged with sibling <c>.amend-*</c> bundles first (same as changelog render). An amend bundle unpacks only that file's <c>entries</c>; <c>exclude-entries</c> are skipped.</param>
	/// <param name="config">Path to changelog.yml. Defaults to docs/changelog.yml. Type and area validation uses this configuration.</param>
	/// <param name="output">Directory for written changelog files. Defaults to bundle.directory in changelog.yml, then the current directory.</param>
	/// <param name="concise">Omit schema reference comments from generated YAML, matching changelog add --concise.</param>
	/// <param name="ct">Cancellation token</param>
	[Hidden(Schema = true)]
	[NoOptionsInjection]
	public async Task<int> Unpack(
		[Argument, Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo bundle,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		string? output = null,
		bool concise = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var bundleConfig = await new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem).LoadChangelogConfiguration(
			collector,
			config?.FullName,
			ctx
		);
		var resolvedOutput = !string.IsNullOrWhiteSpace(output) ? NormalizePath(output) : bundleConfig?.Bundle?.Directory;

		var service = new ChangelogUnpackService(logFactory, FileSystem, configurationContext);
		var input = new UnpackBundleArguments
		{
			BundleFile = bundle.FullName,
			Output = resolvedOutput,
			Config = config?.FullName,
			Concise = concise
		};

		serviceInvoker.AddCommand(service, input, static async (s, c, state, token) => await s.UnpackBundle(c, state, token));
		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>(CI) Evaluate a pull request for changelog generation eligibility and set GitHub Actions outputs.</summary>
	/// <remarks>
	/// Runs pre-flight checks (body-only edit, bot loop, manual edit), applies label rules from
	/// <c>changelog.yml</c>, and resolves the entry type and title. Designed to be called from a
	/// GitHub Actions workflow step.
	/// </remarks>
	/// <param name="config">Path to the changelog.yml configuration file</param>
	/// <param name="owner">GitHub repository owner</param>
	/// <param name="repo">GitHub repository name</param>
	/// <param name="prNumber">Pull request number</param>
	/// <param name="prTitle">Pull request title</param>
	/// <param name="prLabels">Comma-separated PR labels</param>
	/// <param name="headRef">PR head branch ref</param>
	/// <param name="headSha">PR head commit SHA</param>
	/// <param name="eventAction">Optional: GitHub event action (e.g., opened, synchronize, edited). When omitted, body-only-edit and bot-loop checks are skipped.</param>
	/// <param name="titleChanged">Whether the PR title changed (for edited events)</param>
	/// <param name="bodyChanged">Whether the PR body changed (for edited events)</param>
	/// <param name="stripTitlePrefix">Remove square-bracket prefixes from the PR title</param>
	/// <param name="requireChangelogFile">Fail when no changelog entry file exists for the PR</param>
	/// <param name="requireImpactAction">Fail when a breaking-change PR description lacks an Impact and/or Action section</param>
	/// <param name="botName">Bot login name for loop detection</param>
	/// <param name="commentOnSuccess">Also comment when the check passes, saying whether the PR will be part of the release notes</param>
	/// <param name="ctx"></param>
	[Hidden(Schema = true)]
	[NoOptionsInjection]
	public async Task<int> EvaluatePr(
		[FileExtensions(Extensions = "yml,yaml")] FileInfo config,
		string owner,
		string repo,
		int prNumber,
		string prTitle,
		string prLabels,
		string headRef,
		string headSha,
		string? eventAction = null,
		bool titleChanged = false,
		bool bodyChanged = false,
		bool stripTitlePrefix = false,
		bool requireChangelogFile = false,
		bool requireImpactAction = false,
		string botName = "github-actions[bot]",
		bool isFork = false,
		bool canCommit = false,
		bool maintainerCanModify = false,
		string? headRepo = null,
		bool commentOnSuccess = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var fileSystem = RunnerTempFileSystem.ForEvaluatePr(environmentVariables);
		IGitHubPrService prService = new GitHubPrService(logFactory);
		var service = new ChangelogPrEvaluationService(
			logFactory,
			configurationContext,
			prService,
			githubActionsService,
			fileSystem,
			environmentVariables
		);

		var prBodyFile = environmentVariables.GetEnvironmentVariable("PR_BODY_FILE");
		var prBody = !string.IsNullOrWhiteSpace(prBodyFile)
			? await ChangelogPrBodyReader.ReadAsync(prBodyFile, collector, fileSystem, ctx)
			: environmentVariables.GetEnvironmentVariable("PR_BODY");

		var args = new EvaluatePrArguments
		{
			Config = config.FullName,
			Owner = owner,
			Repo = repo,
			PrNumber = prNumber,
			PrTitle = prTitle,
			PrBody = prBody,
			PrLabels = prLabels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
			HeadRef = headRef,
			HeadSha = headSha,
			EventAction = eventAction,
			TitleChanged = titleChanged,
			BodyChanged = bodyChanged,
			StripTitlePrefix = stripTitlePrefix,
			RequireChangelogFile = requireChangelogFile,
			RequireImpactAction = requireImpactAction,
			BotName = botName,
			IsFork = isFork,
			CanCommit = canCommit,
			MaintainerCanModify = maintainerCanModify,
			HeadRepo = headRepo,
			CommentOnSuccess = commentOnSuccess
		};

		serviceInvoker.AddCommand(service, args, static async (s, collector, state, ctx) => await s.EvaluatePr(collector, state, ctx));

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>(CI) Validate PR labels against the changelog config without writing any files or calling the GitHub API.</summary>
	/// <remarks>
	/// A lightweight label-only gate intended for the <c>pull_request</c> event. Resolves
	/// <c>pivot.types</c>, <c>pivot.products</c>, and <c>rules.create</c> skip labels against the PR's
	/// label set and exits non-zero on <c>no-label</c>. Does not perform title resolution, bot-loop
	/// detection, or changelog-file lookup — use <see cref="EvaluatePr"/> when those are needed.
	///
	/// <para>
	/// Outputs: <c>status</c> (ok | no-label | skipped), <c>type</c>, <c>products</c>,
	/// <c>label-table</c> (shown on failure), <c>product-label-table</c> (shown on product failure),
	/// <c>skip-labels</c>.
	/// </para>
	/// </remarks>
	/// <param name="config">Path to the changelog.yml configuration file.</param>
	/// <param name="prLabels">Comma-separated list of PR labels (use <c>${{ join(github.event.pull_request.labels.*.name, ',') }}</c> in actions).</param>
	/// <param name="prNumber">PR number — required for decision metadata written when running on CI.</param>
	/// <param name="headRef">PR head branch ref — written to decision metadata when on CI.</param>
	/// <param name="headSha">PR head commit SHA — written to decision metadata when on CI.</param>
	/// <param name="isFork">Whether the PR is from a fork.</param>
	/// <param name="canCommit">Whether the commit strategy allows committing.</param>
	/// <param name="maintainerCanModify">Whether the fork PR allows maintainer edits.</param>
	/// <param name="headRepo">Fork repository full name (owner/repo).</param>
	/// <param name="commentOnSuccess">Also comment when the check passes, saying whether the PR will be part of the release notes.</param>
	/// <param name="ct">Cancellation token</param>
	[Hidden(Schema = true)]
	[NoOptionsInjection]
	public async Task<int> ValidateLabels(
		[FileExtensions(Extensions = "yml,yaml")] FileInfo config,
		string prLabels,
		int prNumber = 0,
		string headRef = "",
		string headSha = "",
		bool isFork = false,
		bool canCommit = false,
		bool maintainerCanModify = false,
		string? headRepo = null,
		bool commentOnSuccess = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var fileSystem = RunnerTempFileSystem.ForEvaluatePr(environmentVariables);
		var service = new ChangelogLabelValidationService(
			logFactory,
			configurationContext,
			githubActionsService,
			fileSystem,
			environmentVariables
		);

		var args = new ValidateLabelsArguments
		{
			Config = config.FullName,
			PrLabels = prLabels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
			PrNumber = prNumber,
			HeadRef = headRef,
			HeadSha = headSha,
			IsFork = isFork,
			CanCommit = canCommit,
			MaintainerCanModify = maintainerCanModify,
			HeadRepo = headRepo,
			ConfigFile = config.FullName,
			CommentOnSuccess = commentOnSuccess
		};

		serviceInvoker.AddCommand(service, args, static async (s, collector, state, ctx) => await s.ValidateLabels(collector, state, ctx));
		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>(CI) Package changelog artifact for cross-workflow transfer.</summary>
	/// <remarks>
	/// Resolves final status from evaluate-pr + changelog add outcomes, copies generated YAML,
	/// writes metadata.json, and sets GitHub Actions outputs. Always succeeds (exit 0) so the upload step runs.
	///
	/// <para>
	/// The <c>isFork</c>, <c>canCommit</c> and <c>maintainerCanModify</c> parameters are declared
	/// as <c>bool?</c> so the generated CLI emits both <c>--flag</c> and <c>--no-flag</c> pairs
	/// (Argh convention). A plain <c>bool</c> would expose presence-only switches: passing
	/// <c>--can-commit "false"</c> would set <c>canCommit = true</c> (the flag is present) and
	/// silently discard the literal <c>"false"</c> as a stray positional. Callers that forward a
	/// dynamic value (<c>--can-commit "$VAR"</c>) would then misroute fork PRs into the
	/// commit-and-push branch and die on a detached-HEAD push. See elastic/docs-actions#172
	/// for the workflow-side fix.
	/// </para>
	/// </remarks>
	/// <param name="stagingDir">Directory where changelog add wrote the generated YAML</param>
	/// <param name="outputDir">Directory to write the artifact (metadata.json + YAML)</param>
	/// <param name="evaluateStatus">Status output from the evaluate-pr step</param>
	/// <param name="generateOutcome">Outcome of the changelog add step (success/failure)</param>
	/// <param name="prNumber">Pull request number</param>
	/// <param name="headRef">PR head branch ref</param>
	/// <param name="headSha">PR head commit SHA</param>
	/// <param name="isFork">Whether the PR is from a fork (pass --is-fork / --no-is-fork; omit to leave null which is treated as false)</param>
	/// <param name="canCommit">Whether the commit strategy allows committing (pass --can-commit / --no-can-commit; omit to leave null which is treated as false)</param>
	/// <param name="maintainerCanModify">Whether the fork PR allows maintainer edits (pass --maintainer-can-modify / --no-maintainer-can-modify; omit to leave null which is treated as false)</param>
	/// <param name="headRepo">Fork repository full name (owner/repo)</param>
	/// <param name="labelTable">Optional: markdown label table from evaluate-pr</param>
	/// <param name="productLabelTable">Optional: markdown product label table from evaluate-pr</param>
	/// <param name="skipLabels">Optional: comma-separated skip labels from evaluate-pr</param>
	/// <param name="config">Optional: path to changelog.yml</param>
	/// <param name="existingChangelogFilename">Optional: filename of a previously committed changelog for this PR</param>
	[Hidden(Schema = true)]
	[NoOptionsInjection]
	public async Task<int> PrepareArtifact(
		string stagingDir,
		string outputDir,
		string evaluateStatus,
		string generateOutcome,
		int prNumber,
		string headRef,
		string headSha,
		bool? isFork = null,
		bool? canCommit = null,
		bool? maintainerCanModify = null,
		string? headRepo = null,
		string? labelTable = null,
		string? productLabelTable = null,
		string? skipLabels = null,
		string? config = null,
		string? existingChangelogFilename = null,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var fs = RunnerTempFileSystem.ForPrepareArtifact(stagingDir, outputDir);
		var service = new ChangelogPrepareArtifactService(logFactory, configurationContext, githubActionsService, fs);

		var args = new PrepareArtifactArguments
		{
			StagingDir = stagingDir,
			OutputDir = outputDir,
			EvaluateStatus = evaluateStatus,
			GenerateOutcome = generateOutcome,
			PrNumber = prNumber,
			HeadRef = headRef,
			HeadSha = headSha,
			IsFork = isFork,
			HeadRepo = headRepo,
			CanCommit = canCommit,
			MaintainerCanModify = maintainerCanModify,
			LabelTable = labelTable,
			ProductLabelTable = productLabelTable,
			SkipLabels = skipLabels,
			Config = config,
			ExistingChangelogFilename = existingChangelogFilename
		};

		serviceInvoker.AddCommand(service, args, static async (s, collector, state, ctx) => await s.PrepareArtifact(collector, state, ctx));

		return await serviceInvoker.InvokeAsync(ctx);
	}

	private static string GetPathForConfig(string repoPath, string targetPath)
	{
		var relativePath = Path.GetRelativePath(repoPath, targetPath);

		// Prefer relative path when it does not escape the repo (e.g. not ".." or "..\..")
		var useRelative = !relativePath.StartsWith("..", StringComparison.Ordinal)
			&& !Path.IsPathRooted(relativePath)
			&& relativePath != targetPath;

		var pathForConfig = useRelative ? relativePath : targetPath;
		pathForConfig = pathForConfig.Replace('\\', '/');

		// Quote if path contains characters that need escaping in YAML
		if (pathForConfig.Contains(':') || pathForConfig.Contains(' ') || pathForConfig.Contains('#'))
			return $"\"{pathForConfig.Replace("\"", "\\\"")}\"";

		return pathForConfig;
	}

	private string ApplyChangelogInitBundleRepoSeed(string content, string? ownerCli, string? repoCli, string repoRoot)
	{
		string? gitOwner = null;
		string? gitRepo = null;
		if (GitRemoteConfigurationReader.TryReadOriginUrl(FileSystem, repoRoot, out var originUrl))
			_ = GitHubRemoteParser.TryParseGitHubComOwnerRepo(originUrl, out gitOwner, out gitRepo);

		return ChangelogTemplateSeeder.ApplyBundleRepoSeed(content, ownerCli, repoCli, gitOwner, gitRepo);
	}
}
