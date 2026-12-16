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
using Documentation.Builder.Commands;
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

namespace Documentation.Builder.Commands.ReleaseAutomation;

/// <summary>Everything about a release: bundles, notes, amends and the release notes sites.</summary>
internal sealed class ReleaseCommands(
	ILoggerFactory logFactory,
	IDiagnosticsCollector collector,
	IConfigurationContext configurationContext,
	ICoreService githubActionsService
) : ChangelogCommandBase
{
	/// <summary>Create changelog entries from the PRs referenced in a GitHub release.</summary>
	/// <param name="repo">GitHub repository in owner/repo format (e.g., "elastic/elasticsearch" or just "elasticsearch")</param>
	/// <param name="version">Release tag to fetch (e.g., "v9.0.0", "9.0.0"), or "latest"</param>
	/// <param name="config">Optional: Path to the changelog.yml configuration file. Defaults to 'docs/changelog.yml'</param>
	/// <param name="description">Optional: Bundle description text with placeholder support. Supports VERSION, LIFECYCLE, OWNER, and REPO placeholders. Overrides bundle.description from config.</param>
	/// <param name="output">Optional: Output directory for changelog files. Falls back to bundle.directory in changelog.yml when not specified. Defaults to './changelogs'</param>
	/// <param name="releaseDate">Optional: Explicit release date for the bundle in YYYY-MM-DD format. Overrides GitHub release published date.</param>
	/// <param name="stripTitlePrefix">Optional: Remove square brackets and text within them from the beginning of PR titles (e.g., "[Inference API] Title" becomes "Title")</param>
	/// <param name="warnOnTypeMismatch">Optional: Warn when the type inferred from release notes section headers doesn't match the type derived from PR labels. Defaults to true</param>
	/// <param name="ctx"></param>
	[NoOptionsInjection]
	public async Task<int> Adhoc(
		[Argument] string repo,
		[Argument] string version,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		string? description = null,
		string? output = null,
		string? releaseDate = null,
		bool stripTitlePrefix = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		// --output CLI > bundle.output_directory > bundle.directory > ./changelogs (service default)
		var bundleLoad = await new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem).LoadChangelogConfiguration(
			collector,
			config?.FullName,
			ctx
		);
		// Unreadable: its errors are reported and the command goes on without a bundle section, as before.
		var bundleConfig = bundleLoad switch
		{
			Loaded<ChangelogConfiguration> loaded => loaded.Value,
			Unreadable<ChangelogConfiguration> => null
		};
		var resolvedOutput = !string.IsNullOrWhiteSpace(output)
			? output
			: (bundleConfig?.Bundle?.OutputDirectory ?? bundleConfig?.Bundle?.Directory);

		// Validate bundle.repo if set — mismatch with running repo is a hard error.
#pragma warning disable CS0618
		BundleOutputNaming.ValidateBundleRepo(collector, FileSystem, config?.FullName, bundleConfig?.Bundle?.Repo);
#pragma warning restore CS0618

		// Repo precedence: positional arg > bundle.repo > GITHUB_REPOSITORY env var > git remote origin
#pragma warning disable CS0618
		var resolvedRepo = BundleOutputNaming.ResolveRepo(FileSystem, config?.FullName, repo, bundleConfig?.Bundle?.Repo);
#pragma warning restore CS0618
		if (string.IsNullOrWhiteSpace(resolvedRepo))
		{
			collector.EmitError(
				string.Empty,
				"release adhoc could not determine the repository. Pass <repo> as owner/repo, for example elastic/elasticsearch."
			);
			_ = collector.StartAsync(ctx);
			await collector.WaitForDrain();
			await collector.StopAsync(ctx);
			return 1;
		}

		IGitHubReleaseService releaseService = new GitHubReleaseService(logFactory);
		IGitHubPrService prService = new GitHubPrService(logFactory);
		var service = new GitHubReleaseChangelogService(logFactory, configurationContext, FileSystem, releaseService, prService);

		// Validate release date format if provided
		if (!string.IsNullOrWhiteSpace(releaseDate) && !DateOnly.TryParseExact(releaseDate, "yyyy-MM-dd", out _))
		{
			collector.EmitError(string.Empty, $"Invalid --release-date format '{releaseDate}'. Expected YYYY-MM-DD format.");
			return 1;
		}

		// Resolve stripTitlePrefix: CLI flag true → explicit true; otherwise null (use config default)
		var stripTitlePrefixResolved = stripTitlePrefix ? true : (bool?)null;

		var input = new CreateChangelogsFromReleaseArguments
		{
			Repository = resolvedRepo,
			Version = version,
			Config = config?.FullName,
			Output = resolvedOutput,
			StripTitlePrefix = stripTitlePrefixResolved,
			Description = description,
			ReleaseDate = releaseDate
		};

		string? bundlePath = null;
		serviceInvoker.AddCommand(service, input, async (s, collector, state, ctx) =>
		{
			var result = await s.CreateChangelogsFromRelease(collector, state, ctx);
			bundlePath = result.BundlePath;
			return result.Success;
		});

		var exitCode = await serviceInvoker.InvokeAsync(ctx);
		if (bundlePath != null)
			await githubActionsService.SetOutputAsync("bundle_path", bundlePath);
		return exitCode;
	}

	/// <summary>Create a <c>note-*.yml</c> changelog fragment for items that have no associated PR.</summary>
	/// <remarks>
	/// Use this command for version-listed changelogs that are not tied to a specific pull request — for example, a
	/// known issue or a security advisory. Every product listed must include at least one concrete version
	/// (not a wildcard); <c>--prs</c> and <c>--issues</c> are still accepted as
	/// optional citations but do not affect the output filename.
	/// </remarks>
	/// <param name="name">Explicit slug for the note filename. Defaults to a slug derived from the title.</param>
	/// <param name="products">Products in format "product versions [lifecycle], ..." (for example, "elasticsearch 9.2.0|9.3.0 ga"). At least one concrete version is required for each product.</param>
	/// <param name="action">Optional action text.</param>
	/// <param name="areas">Optional area tags.</param>
	/// <param name="concise">Omit schema reference comments from the generated YAML.</param>
	/// <param name="config">Path to the changelog.yml configuration file.</param>
	/// <param name="description">Entry description.</param>
	/// <param name="noExtractReleaseNotes">Skip extracting release note text from PR/issue descriptions.</param>
	/// <param name="noExtractIssues">Skip extracting linked issues/PRs from PR/issue body.</param>
	/// <param name="featureId">Optional feature ID.</param>
	/// <param name="highlight">Mark the entry as a highlight.</param>
	/// <param name="impact">Optional impact text.</param>
	/// <param name="issues">Optional issue URLs (cited but not used as anchor).</param>
	/// <param name="owner">GitHub owner. Falls back to <c>bundle.owner</c> or "elastic".</param>
	/// <param name="output">Output directory.</param>
	/// <param name="prs">Optional PR URLs (cited but not used as anchor).</param>
	/// <param name="repo">GitHub repository name.</param>
	/// <param name="stripTitlePrefix">Strip a repo-name prefix from the title.</param>
	/// <param name="subtype">Entry subtype.</param>
	/// <param name="title">Entry title (required).</param>
	/// <param name="type">Entry type (required).</param>
	/// <param name="ct"></param>
	[NoOptionsInjection]
	public async Task<int> Note(
		string? name = null,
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
		string[]? prs = null,
		string? repo = null,
		bool stripTitlePrefix = false,
		string? subtype = null,
		string? title = null,
		string? type = null,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var bundleLoad = await new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem).LoadChangelogConfiguration(
			collector,
			config?.FullName,
			ctx
		);
		// Unreadable: its errors are reported and the command goes on without a bundle section, as before.
		var bundleConfig = bundleLoad switch
		{
			Loaded<ChangelogConfiguration> loaded => loaded.Value,
			Unreadable<ChangelogConfiguration> => null
		};
#pragma warning disable CS0618
		BundleOutputNaming.ValidateBundleRepo(collector, FileSystem, config?.FullName, bundleConfig?.Bundle?.Repo);
		var resolvedRepo = !string.IsNullOrWhiteSpace(repo) ? repo : bundleConfig?.Bundle?.Repo;
		var resolvedOwner = owner ?? bundleConfig?.Bundle?.Owner ?? "elastic";
#pragma warning restore CS0618
		var resolvedOutput = !string.IsNullOrWhiteSpace(output) ? output : bundleConfig?.Bundle?.Directory;
		var stripTitlePrefixResolved = stripTitlePrefix ? true : (bool?)null;
		var extractReleaseNotes = noExtractReleaseNotes ? false : (bool?)null;
		var extractIssues = noExtractIssues ? false : (bool?)null;

		string[]? parsedPrs = null;
		if (prs is { Length: > 0 })
		{
			var allPrs = new List<string>();
			foreach (var trimmedValue in prs.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()))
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
								allPrs.Add(line.Trim());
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
					allPrs.AddRange(trimmedValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
				}
			}
			parsedPrs = allPrs.ToArray();
		}

		string[]? parsedIssues = null;
		if (issues is { Length: > 0 })
		{
			var allIssues = new List<string>();
			foreach (var trimmedValue in issues.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()))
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
					allIssues.AddRange(trimmedValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
				}
			}
			parsedIssues = allIssues.ToArray();
		}

		var resolvedProducts = (IReadOnlyList<ProductArgument>?)products ?? [];

		IGitHubPrService githubPrService = new GitHubPrService(logFactory);
		var service = new ChangelogCreationService(
			logFactory,
			configurationContext,
			FileSystem,
			githubPrService,
			env: SystemEnvironmentVariables.Instance,
			releaseStatusFetcher: new CdnChangelogFetcher(logFactory, FileSystem)
		);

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
			StripTitlePrefix = stripTitlePrefixResolved,
			ExtractReleaseNotes = extractReleaseNotes,
			ExtractIssues = extractIssues,
			Concise = concise,
			NoteName = name
		};

		serviceInvoker.AddCommand(service, input, static async (s, collector, state, ctx) => await s.CreateNote(collector, state, ctx));

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>Append or exclude changelog entries, or replace the bundle intro description, without modifying the parent file.</summary>
	/// <remarks>
	/// Creates an immutable <c>.amend-N</c> sidecar using the same <c>.yaml</c> or <c>.yml</c> extension
	/// as the parent. The parent may be a local file (the sidecar is written next to it) or a CDN locator
	/// <c>/bundle/{product}/{file}.yaml</c> (the sidecar is written under <c>--output</c>,
	/// <c>bundle.output_directory</c>, or the current directory).
	/// Upload the sidecar separately with <c>changelog ci upload bundle</c>.
	/// </remarks>
	/// <param name="bundlePath">Required: Local path to the parent bundle, or a CDN locator <c>/bundle/{product}/{file}.yaml</c> (leading slash optional; an absolute http(s) URL with that path is also accepted). Locator syntax takes precedence: prefix with <c>./</c> to force local resolution of a relative path that would otherwise match the locator shape. Local paths support tilde (~) expansion and must be a <c>.yml</c>/<c>.yaml</c> file that exists on disk.</param>
	/// <param name="add">Optional: Changelog YAML paths to add. Repeat <c>--add</c> or pass a comma-separated list in one value (for example, <c>--add "file1.yaml,file2.yaml"</c>). Supports tilde (~) expansion and relative paths. When entries are sourced from the CDN (the default when bundle.repo or the parent bundle's repo resolves), paths are matched by file name and do not need to exist locally; with local sourcing (--force-local or bundle.use_local_changelogs) the paths must exist on disk.</param>
	/// <param name="remove">Optional: Changelog YAML paths to exclude from the effective bundle. Repeat <c>--remove</c> or pass a comma-separated list in one value. Supports tilde (~) expansion and relative paths. When entries are sourced from the CDN, paths are matched by file name and do not need to exist locally; with local sourcing the paths must exist on disk unless <c>--force</c> is used to exclude by file name.</param>
	/// <param name="force">Optional: When removing, match by file name even if the bundle checksum differs from the sourced changelog, or when no YAML can be sourced (inferred git-ref entries).</param>
	/// <param name="forceLocal">Optional: Force local entry sourcing for this run (equivalent to <c>bundle.use_local_changelogs: true</c> without editing config).</param>
	/// <param name="dryRun">Optional: Preview changes without writing an amend file.</param>
	/// <param name="output">Optional: Where to write the new sidecar when the parent is a CDN locator. A directory, or a <c>.yaml</c>/<c>.yml</c> path whose file name must be <c>{parent}.amend-N</c> plus the same extension as the parent for the next unused N. Falls back to <c>bundle.output_directory</c> in changelog.yml, then the current directory. Ignored for a local parent.</param>
	/// <param name="description">Optional: Replace the parent bundle's intro description. Supports {version}, {lifecycle}, {owner}, and {repo} from the parent products. Mutually exclusive with --description-file and --clear-description. May be used without --add/--remove.</param>
	/// <param name="descriptionFile">Optional: Path to a UTF-8 file whose contents replace the parent intro, or <c>-</c> to read from stdin. Same placeholders as --description. Mutually exclusive with --description and --clear-description.</param>
	/// <param name="clearDescription">Optional: Remove the effective bundle intro. Mutually exclusive with --description and --description-file. May be used without --add/--remove.</param>
	[NoOptionsInjection]
	public async Task<int> Amend(
		[Argument] string bundlePath,
		string[]? add = null,
		string[]? remove = null,
		bool force = false,
		bool forceLocal = false,
		bool dryRun = false,
		string? output = null,
		string? description = null,
		string? descriptionFile = null,
		bool clearDescription = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var service = new ChangelogBundleAmendService(logFactory, FileSystem, configurationContext: configurationContext);

		var normalizedAddFiles = add != null ? ExpandCommaSeparated(add).Select(NormalizePath).ToList() : [];
		var normalizedRemoveFiles = remove != null ? ExpandCommaSeparated(remove).Select(NormalizePath).ToList() : [];

		var descriptionResult = await ResolveBundleDescription(collector, description, descriptionFile, clearDescription, ctx);
		if (!descriptionResult.Success)
		{
			_ = collector.StartAsync(ctx);
			await collector.WaitForDrain();
			await collector.StopAsync(ctx);
			return 1;
		}

		if (normalizedAddFiles.Count == 0 && normalizedRemoveFiles.Count == 0 && !descriptionResult.HasPatch)
		{
			collector.EmitError(string.Empty, BundleDescriptionInput.AmendRequiresChange);
			_ = collector.StartAsync(ctx);
			await collector.WaitForDrain();
			await collector.StopAsync(ctx);
			return 1;
		}

		var trimmedBundlePath = bundlePath.Trim();
		var normalizedBundlePath = ChangelogKeys.TryParseBundleLocator(trimmedBundlePath, out _, out _)
			? trimmedBundlePath
			: NormalizePath(trimmedBundlePath);

		var input = new AmendBundleArguments
		{
			BundlePath = normalizedBundlePath,
			AddFiles = normalizedAddFiles,
			RemoveFiles = normalizedRemoveFiles,
			Force = force,
			ForceLocal = forceLocal,
			DryRun = dryRun,
			Output = string.IsNullOrWhiteSpace(output) ? null : NormalizePath(output),
			Description = descriptionResult.HasPatch ? descriptionResult.Value : null
		};

		serviceInvoker.AddCommand(service, input, static async (s, collector, state, ctx) => await s.AmendBundle(collector, state, ctx));

		return await serviceInvoker.InvokeAsync(ctx);
	}
}
