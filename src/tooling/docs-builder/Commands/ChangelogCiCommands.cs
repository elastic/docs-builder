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

/// <summary>CI commands the release-notes workflows call. Not for manual use.</summary>
[Hidden(Schema = true)]
internal sealed class ChangelogCiCommands(
	ILoggerFactory logFactory,
	IDiagnosticsCollector collector,
	IConfigurationContext configurationContext,
	IEnvironmentVariables environmentVariables
) : ChangelogCommandBase
{
	/// <summary>(CI, hidden) Post or update the sticky changelog comment on the PR.</summary>
	/// <remarks>
	/// Reads the decision metadata and renders the appropriate body based on the validation status
	/// and commit outcome. Owner and repo are resolved from the <c>GITHUB_REPOSITORY</c> environment
	/// variable (always set by GitHub Actions). This command is only meaningful under
	/// <c>GITHUB_ACTIONS</c> and must only be invoked from a job with <c>pull-requests: write</c>.
	/// </remarks>
	/// <param name="metadata">Path to the decision metadata.json file</param>
	[NoOptionsInjection]
	public async Task<int> Comment([Argument] string metadata, CancellationToken ct = default)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		// Parse owner/repo from GITHUB_REPOSITORY ("owner/repo").
		var githubRepository = environmentVariables.GetEnvironmentVariable("GITHUB_REPOSITORY") ?? "";
		var repoParts = githubRepository.Split('/', 2);
		var owner = repoParts.Length == 2 ? repoParts[0] : githubRepository;
		var repo = repoParts.Length == 2 ? repoParts[1] : githubRepository;

		var fs = RunnerTempFileSystem.ForEvaluateArtifact(metadata);
		IGitHubCommentService commentSvc = new GitHubCommentService(logFactory);
		var service = new ChangelogGithubCommentService(logFactory, commentSvc, fs);

		var args = new GithubCommentArguments
		{
			MetadataPath = metadata,
			MetadataDir = Path.GetDirectoryName(metadata) ?? ".",
			Owner = owner,
			Repo = repo
		};

		serviceInvoker.AddCommand(service, args, static async (s, collector, state, ctx) => await s.PostComment(collector, state, ctx));

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>Upload changelog entries or bundle artifacts to S3 or Elasticsearch.</summary>
	/// <remarks>
	/// Uses content-hash–based incremental transfer — only changed files are uploaded.
	/// <para>
	/// Changelog entries are uploaded once under <c>changelog/{org}/{repo}/{branch}/{file}</c>, keyed by the
	/// authoring owner (<c>--owner</c> &gt; <c>bundle.owner</c> &gt; git remote), repository (<c>--repo</c>
	/// &gt; <c>bundle.repo</c> &gt; git remote), and branch (<c>--branch</c> &gt; the current checkout's
	/// branch). The branch is stored verbatim, so a branch's <c>/</c> become real key separators. Bundles
	/// are uploaded under <c>bundle/{product}/{file}</c>, product-scoped from the bundle YAML, and do not
	/// require an owner/repo/branch.
	/// </para>
	/// </remarks>
	/// <param name="artifactType">Artifact type to upload: 'changelog' (individual entries) or 'bundle' (consolidated bundles).</param>
	/// <param name="target">Upload destination: 's3' or 'elasticsearch'.</param>
	/// <param name="s3BucketName">S3 bucket name (required when target is 's3').</param>
	/// <param name="config">Path to changelog.yml configuration file. Defaults to docs/changelog.yml.</param>
	/// <param name="directory">Override changelog directory instead of reading it from config.</param>
	/// <param name="repo">GitHub repository name, the second segment of changelog entry keys (changelog/{org}/{repo}/{branch}/...). Falls back to bundle.repo in changelog.yml, then the git remote origin. Required for changelog uploads; ignored for bundle uploads.</param>
	/// <param name="owner">GitHub owner (org), the first segment of changelog entry keys (changelog/{org}/{repo}/{branch}/...). Falls back to bundle.owner in changelog.yml, then the git remote origin. Required for changelog uploads; ignored for bundle uploads.</param>
	/// <param name="branch">Branch, the third segment of changelog entry keys (changelog/{org}/{repo}/{branch}/...), stored verbatim. Falls back to the current checkout's branch. Required for changelog uploads; ignored for bundle uploads.</param>
	/// <param name="skipEtagCheck">Upload every discovered file even when its content hash matches the remote object. Use to re-trigger downstream scrubbers without changing file content. Mutually exclusive with --no-overwrite.</param>
	/// <param name="noOverwrite">When a remote object already exists with different content, skip PutObject, warn with the existing YAML, and exit non-zero. New keys are still uploaded. Mutually exclusive with --skip-etag-check.</param>
	[NoOptionsInjection]
	public async Task<int> Upload(
		[Argument] string artifactType,
		string target,
		string s3BucketName = "",
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		[ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? directory = null,
		string? repo = null,
		string? owner = null,
		string? branch = null,
		bool skipEtagCheck = false,
		bool noOverwrite = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;

		if (skipEtagCheck && noOverwrite)
		{
			collector.EmitError(string.Empty, "--no-overwrite cannot be combined with --skip-etag-check");
			return 1;
		}

		// Accept a comma-separated list of artifact types (e.g. "changelog,amend")
		var artifactTypeList = artifactType.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		var parsedArtifactTypes = new List<ArtifactType>(artifactTypeList.Length);
		foreach (var typeStr in artifactTypeList)
		{
			if (!Enum.TryParse<ArtifactType>(typeStr, ignoreCase: true, out var parsed))
			{
				collector.EmitError(string.Empty, $"Invalid artifact type '{typeStr}'. Valid values: changelog, bundle, amend");
				return 1;
			}
			parsedArtifactTypes.Add(parsed);
		}

		if (parsedArtifactTypes.Count == 0)
		{
			collector.EmitError(string.Empty, "--artifact-type must not be empty");
			return 1;
		}

		if (!Enum.TryParse<UploadTargetKind>(target, ignoreCase: true, out var parsedTarget))
		{
			collector.EmitError(string.Empty, $"Invalid target '{target}'. Valid values: s3, elasticsearch");
			return 1;
		}

		if (parsedTarget == UploadTargetKind.S3 && string.IsNullOrWhiteSpace(s3BucketName))
		{
			collector.EmitError(string.Empty, "--s3-bucket-name is required when target is 's3'");
			return 1;
		}

		var resolvedDirectory = directory != null ? directory?.FullName : null;
		var resolvedConfig = config != null ? config?.FullName : null;

		// Resolve the authoring owner/repo/branch for entry keys: CLI flags > bundle.{owner,repo}
		// (changelog.yml) > git. The repo is reduced to a single path segment (owner/repo -> repo) for the
		// changelog/{org}/{repo}/{branch}/ key.
		var bundleLoad = await new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem).LoadChangelogConfiguration(
			collector,
			resolvedConfig,
			ctx
		);
		// An invalid changelog.yml is a global precondition: its errors are reported and nothing is uploaded.
		if (bundleLoad is not Loaded<ChangelogConfiguration> { Value: var bundleConfig })
			return await StopOnInvalidConfigurationAsync(collector, ctx);

		var (resolvedRepo, resolvedOwner, resolvedBranch) = ResolveUploadRepoOwnerBranch(
			repo,
			owner,
			branch,
			bundleConfig,
			resolvedConfig,
			resolvedDirectory
		);

		await using var serviceInvoker = new ServiceInvoker(collector);
		var service = new ChangelogUploadService(logFactory, FileSystem, configurationContext);

		// Run one upload per requested artifact type; all failures are collected
		foreach (var parsedArtifactType in parsedArtifactTypes)
		{
			var args = new ChangelogUploadArguments
			{
				ArtifactType = parsedArtifactType,
				Target = parsedTarget,
				S3BucketName = s3BucketName,
				Config = resolvedConfig,
				Directory = resolvedDirectory,
				Repo = resolvedRepo,
				Owner = resolvedOwner,
				Branch = resolvedBranch,
				SkipEtagCheck = skipEtagCheck,
				NoOverwrite = noOverwrite
			};
			serviceInvoker.AddCommand(service, args, static async (s, c, state, ct) => await s.Upload(c, state, ct));
		}

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>Resolve the link allowlist identity of the deployed changelog scrubber.</summary>
	/// <remarks>
	/// The scrubber Lambda embeds its link allowlist from <c>config/assembler.yml</c> at build time, so the
	/// deployed allowlist can differ from any local checkout. The release pipeline attaches a
	/// <c>changelog-scrubber-allowlist.json</c> asset to the GitHub release after each successful scrubber
	/// deploy; this command resolves the identity from that asset. Without a <c>--tag</c>, the newest release
	/// carrying the asset wins — the most recent deploy that passed the gated pipeline. Exits non-zero when
	/// no identity can be resolved: backfill plans must pin this identity and cannot be approved without it.
	/// </remarks>
	/// <param name="tag">Release tag to resolve the identity from (e.g., "v5.7.0"). Defaults to the newest release carrying the identity asset.</param>
	/// <param name="assembler">Path to a local assembler.yml to compare against the deployed allowlist. Defaults to <c>config/assembler.yml</c> when it exists; a mismatch is reported as a warning, not an error.</param>
	/// <param name="owner">GitHub owner of the repository whose releases carry the identity asset.</param>
	/// <param name="repo">GitHub repository whose releases carry the identity asset.</param>
	/// <param name="ct">Cancellation token</param>
	[NoOptionsInjection]
	public async Task<int> ScrubberAllowlist(
		string? tag = null,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? assembler = null,
		string owner = "elastic",
		string repo = "docs-builder",
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		// Default the local comparison to config/assembler.yml relative to cwd when present.
		var assemblerPath = assembler?.FullName;
		if (assemblerPath is null)
		{
			var candidate = FileSystem.Path.Join(Directory.GetCurrentDirectory(), "config", "assembler.yml");
			if (FileSystem.File.Exists(candidate))
				assemblerPath = candidate;
		}

		var service = new ScrubberAllowlistIdentityService(logFactory, new GitHubReleaseService(logFactory), FileSystem);
		var args = new ResolveScrubberAllowlistArguments { Owner = owner, Repo = repo, Tag = tag, AssemblerPath = assemblerPath };
		serviceInvoker.AddCommand(service, args, static async (s, c, state, ct) => await s.ResolveDeployedAsync(c, state, ct) is not null);
		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>Resolves the authoring repo/owner/branch for uploads (CLI flags &gt; <c>bundle.{repo,owner}</c> &gt; git); owner falls back to the <c>owner/</c> prefix of repo (<see cref="ChangelogRepoOwnerResolver"/>) before git, reducing the repo to a single path segment.</summary>
	private (string? Repo, string? Owner, string? Branch) ResolveUploadRepoOwnerBranch(
		string? repoCli,
		string? ownerCli,
		string? branchCli,
		ChangelogConfiguration bundleConfig,
		string? configPath,
		string? uploadDirectory
	)
	{
		// Anchor the git fallbacks to the upload source (config file or changelog directory), not the
		// process cwd, so an out-of-tree --config/--directory resolves the right origin and branch. Both
		// values are absolute (FileInfo/DirectoryInfo FullName) when present.
		string? anchor = null;
		if (!string.IsNullOrWhiteSpace(configPath))
		{
			var configDir = FileSystem.Path.GetDirectoryName(configPath);
			if (!string.IsNullOrWhiteSpace(configDir) && FileSystem.Directory.Exists(configDir))
				anchor = configDir;
		}
		if (anchor is null && !string.IsNullOrWhiteSpace(uploadDirectory) && FileSystem.Directory.Exists(uploadDirectory))
			anchor = uploadDirectory;
		anchor ??= Directory.GetCurrentDirectory();

		string? gitOwner = null;
		string? gitRepo = null;
		var repoRoot = Paths.FindGitRoot(FileSystem.DirectoryInfo.New(anchor))?.FullName ?? anchor;
		if (GitRemoteConfigurationReader.TryReadOriginUrl(FileSystem, repoRoot, out var originUrl))
			_ = GitHubRemoteParser.TryParseGitHubComOwnerRepo(originUrl, out gitOwner, out gitRepo);

#pragma warning disable CS0618
		var explicitRepo = !string.IsNullOrWhiteSpace(repoCli) ? repoCli : bundleConfig.Bundle?.Repo;
		var resolvedRepo = explicitRepo ?? gitRepo;
		var resolvedOwner = ChangelogRepoOwnerResolver.ResolveOwner(ownerCli ?? bundleConfig.Bundle?.Owner, explicitRepo, gitOwner);
#pragma warning restore CS0618

		// The producer branch is the branch being published: --branch, else the current checkout's branch.
		// bundle.branch is intentionally not consulted here — it selects which pool to read when bundling.
		var resolvedBranch = branchCli;
		if (string.IsNullOrWhiteSpace(resolvedBranch))
		{
			var checkout = GitCheckoutInformationFactory.Create(FileSystem.DirectoryInfo.New(anchor), FileSystem);
			resolvedBranch = checkout.Branch;
		}

		resolvedRepo = ChangelogRepoOwnerResolver.NormalizeRepo(resolvedRepo);

		return (resolvedRepo, resolvedOwner, resolvedBranch);
	}
}
