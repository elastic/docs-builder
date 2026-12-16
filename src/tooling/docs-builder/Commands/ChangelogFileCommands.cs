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

/// <summary>The changelog-file hand-off between the workflow that generates an entry and the one that commits it.</summary>
[Hidden(Schema = true)]
internal sealed class ChangelogFileCommands(
	ILoggerFactory logFactory,
	IDiagnosticsCollector collector,
	IConfigurationContext configurationContext,
	ICoreService githubActionsService,
	IEnvironmentVariables environmentVariables
) : ChangelogCommandBase
{
	/// <summary>(CI) Evaluate a pull request, generate its changelog entry and package the result for the workflow that commits it.</summary>
	/// <remarks>
	/// Runs three steps in one process and stops at the first failure: the pull request evaluation (labels, bot loop, manual edit,
	/// title and type), <c>changelog add</c> into the staging directory when the evaluation says to generate, and the packaging
	/// of the entry and its decision metadata into the output directory. The privileged workflow reads that directory with
	/// <c>changelog ci changelog-file read</c>.
	/// </remarks>
	/// <param name="prNumber">Pull request number.</param>
	/// <param name="config">Path to the changelog.yml configuration file. Defaults to <c>docs/changelog.yml</c> in the git root.</param>
	/// <param name="owner">GitHub repository owner. Defaults to <c>GITHUB_REPOSITORY</c>, then the git remote.</param>
	/// <param name="repo">GitHub repository name. Defaults to <c>GITHUB_REPOSITORY</c>, then the git remote.</param>
	/// <param name="prTitle">Pull request title. Defaults to the event payload, then GitHub.</param>
	/// <param name="prLabels">Comma-separated PR labels. Defaults to the event payload, then GitHub.</param>
	/// <param name="headRef">PR head branch ref. Defaults to the event payload, then GitHub.</param>
	/// <param name="headSha">PR head commit SHA. Defaults to the event payload, then GitHub.</param>
	/// <param name="stagingDir">Directory that receives the generated entry before it is packaged</param>
	/// <param name="outputDir">Directory that receives the packaged entry and <c>metadata.json</c></param>
	/// <param name="stripTitlePrefix">Remove square-bracket prefixes from the PR title</param>
	/// <param name="isFork">Whether the PR is from a fork</param>
	/// <param name="canCommit">Whether the commit strategy allows committing</param>
	/// <param name="maintainerCanModify">Whether the fork PR allows maintainer edits</param>
	/// <param name="headRepo">Fork repository full name (owner/repo)</param>
	[NoOptionsInjection]
	public async Task<int> Generate(
		[Argument] int prNumber,
		[Existing, ExpandUserProfile, RejectSymbolicLinks, FileExtensions(Extensions = "yml,yaml")] FileInfo? config = null,
		string? owner = null,
		string? repo = null,
		string? prTitle = null,
		string? prLabels = null,
		string? headRef = null,
		string? headSha = null,
		[Hidden(Schema = true)] string stagingDir = ".artifacts/changelog-staging",
		[Hidden(Schema = true)] string outputDir = ".artifacts/changelog-artifact",
		bool stripTitlePrefix = false,
		bool? isFork = null,
		bool? canCommit = null,
		bool? maintainerCanModify = null,
		string? headRepo = null,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var (resolvedOwner, resolvedRepo, repoRoot) = ResolveOwnerRepo(owner, repo, environmentVariables);
		var configPath = config?.FullName ?? FileSystem.Path.Join(repoRoot, "docs", "changelog.yml");
		var pr = await new PrCheckContextResolver(new GitHubPrService(logFactory), environmentVariables, new FileSystem()).ResolveAsync(
			collector,
			prNumber,
			resolvedOwner,
			resolvedRepo,
			new PrCheckOverrides
			{
				Title = prTitle,
				Labels = prLabels?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
				HeadRef = string.IsNullOrEmpty(headRef) ? null : headRef,
				HeadSha = string.IsNullOrEmpty(headSha) ? null : headSha,
				HeadRepo = headRepo,
				IsFork = isFork,
				CanCommit = canCommit,
				MaintainerCanModify = maintainerCanModify
			},
			ctx
		);
		if (!pr.LabelsKnown)
		{
			collector.EmitGlobalError("The pull request labels are unknown. Pass --pr-labels, run in GitHub Actions, or set GITHUB_TOKEN.");
			_ = collector.StartAsync(ctx);
			await collector.WaitForDrain();
			await collector.StopAsync(ctx);
			return 1;
		}

		var evaluateFs = RunnerTempFileSystem.ForEvaluatePr(environmentVariables);
		var prBodyFile = environmentVariables.GetEnvironmentVariable("PR_BODY_FILE");
		var prBody = !string.IsNullOrWhiteSpace(prBodyFile)
			? await ChangelogPrBodyReader.ReadAsync(prBodyFile, collector, evaluateFs, ctx)
			: environmentVariables.GetEnvironmentVariable("PR_BODY") ?? pr.Body;

		var bundleLoad = await new ChangelogConfigurationLoader(logFactory, configurationContext, FileSystem).LoadChangelogConfiguration(
			collector,
			configPath,
			ctx
		);
		// Unreadable: its errors are reported and the command goes on without a bundle section, as before.
		var bundleConfig = bundleLoad switch
		{
			Loaded<ChangelogConfiguration> loaded => loaded.Value,
			Unreadable<ChangelogConfiguration> => null
		};
#pragma warning disable CS0618
		BundleOutputNaming.ValidateBundleRepo(collector, FileSystem, configPath, bundleConfig?.Bundle?.Repo);
		var entryRepo = bundleConfig?.Bundle?.Repo;
		var entryOwner = bundleConfig?.Bundle?.Owner ?? "elastic";
#pragma warning restore CS0618

		var state = new ChangelogFileGenerateState
		{
			Evaluate = new EvaluatePrArguments
			{
				Config = configPath,
				Owner = resolvedOwner,
				Repo = resolvedRepo,
				PrNumber = prNumber,
				PrTitle = pr.Title,
				PrBody = prBody,
				PrLabels = pr.Labels,
				HeadRef = pr.HeadRef,
				HeadSha = pr.HeadSha,
				StripTitlePrefix = stripTitlePrefix,
				IsFork = pr.IsFork,
				CanCommit = pr.CanCommit,
				MaintainerCanModify = pr.MaintainerCanModify,
				HeadRepo = pr.HeadRepo
			},
			Create = new CreateChangelogArguments
			{
				Owner = entryOwner,
				Repo = entryRepo,
				Output = stagingDir,
				Config = configPath,
				Concise = true,
				Areas = [],
				Issues = [],
				Products = []
			},
			Prepare = new PrepareArtifactArguments
			{
				StagingDir = stagingDir,
				OutputDir = outputDir,
				EvaluateStatus = string.Empty,
				GenerateOutcome = "skipped",
				PrNumber = prNumber,
				HeadRef = pr.HeadRef,
				HeadSha = pr.HeadSha,
				IsFork = pr.IsFork,
				HeadRepo = pr.HeadRepo,
				CanCommit = pr.CanCommit,
				MaintainerCanModify = pr.MaintainerCanModify,
				Config = configPath
			}
		};

		var evaluationService = new ChangelogPrEvaluationService(
			logFactory,
			configurationContext,
			new GitHubPrService(logFactory),
			new CapturingCoreService(githubActionsService, state.Outputs),
			evaluateFs,
			environmentVariables
		);
		var creationService = new ChangelogCreationService(
			logFactory,
			configurationContext,
			FileSystem,
			new GitHubPrService(logFactory),
			env: new ChangelogOutputsEnvironment(environmentVariables, state.Outputs, prNumber, resolvedOwner, resolvedRepo)
		);
		var prepareService = new ChangelogPrepareArtifactService(
			logFactory,
			configurationContext,
			githubActionsService,
			RunnerTempFileSystem.ForGenerate(stagingDir, outputDir, configPath)
		);

		serviceInvoker.AddCommand(
			evaluationService,
			state,
			static async (s, collector, st, ctx) => await s.EvaluatePr(collector, st.Evaluate, ctx)
		);
		serviceInvoker.AddCommand(
			creationService,
			state,
			static async (s, collector, st, ctx) => await GenerateEntry(s, collector, st, ctx)
		);
		serviceInvoker.AddCommand(
			prepareService,
			state,
			static async (s, collector, st, ctx) => await s.PrepareArtifact(collector, st.PrepareWithOutputs(), ctx)
		);

		return await serviceInvoker.InvokeAsync(ctx);
	}

	private static async Task<bool> GenerateEntry(
		ChangelogCreationService service,
		IDiagnosticsCollector collector,
		ChangelogFileGenerateState state,
		Cancel ctx
	)
	{
		if (!state.ShouldGenerate)
			return true;

		var created = await service.CreateChangelog(collector, state.Create, ctx);
		state.GenerateOutcome = created ? "success" : "failure";
		return created;
	}

	/// <summary>(CI) Evaluate downloaded artifact in the resolving workflow.</summary>
	/// <remarks>
	/// Reads metadata, validates PR state (SHA, labels), and sets GitHub Actions outputs
	/// for downstream steps (commit, comment).
	/// </remarks>
	/// <param name="metadata">Path to the downloaded metadata.json file</param>
	/// <param name="owner">GitHub repository owner. Defaults to <c>GITHUB_REPOSITORY</c>, then the git remote.</param>
	/// <param name="repo">GitHub repository name. Defaults to <c>GITHUB_REPOSITORY</c>, then the git remote.</param>
	[NoOptionsInjection]
	public async Task<int> Read([Argument] string metadata, string? owner = null, string? repo = null, CancellationToken ct = default)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var (resolvedOwner, resolvedRepo, _) = ResolveOwnerRepo(owner, repo, environmentVariables);

		var fs = RunnerTempFileSystem.ForEvaluateArtifact(metadata);
		IGitHubPrService prService = new GitHubPrService(logFactory);
		var service = new ChangelogArtifactEvaluationService(logFactory, prService, githubActionsService, fs);

		var args = new EvaluateArtifactArguments { MetadataPath = metadata, Owner = resolvedOwner, Repo = resolvedRepo };

		serviceInvoker.AddCommand(
			service,
			args,
			static async (s, collector, state, ctx) => await s.EvaluateArtifact(collector, state, ctx)
		);

		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>(CI, hidden) Record commit outcome into the decision metadata file.</summary>
	/// <remarks>
	/// Reads <c>metadata.json</c>, amends it with the commit step result, and writes it back.
	/// Run by <c>submit/apply</c> after the git-push step so the downstream
	/// <c>changelog ci comment</c> command knows which body to render.
	/// </remarks>
	/// <param name="metadata">Path to the decision metadata.json file</param>
	/// <param name="commitOutcome">Outcome of the changelog commit step</param>
	/// <param name="committedFile">Repo-relative path to the committed file (when <paramref name="commitOutcome"/> is Committed)</param>
	[NoOptionsInjection]
	public async Task<int> Record(
		[Argument] string metadata,
		CommitOutcome commitOutcome,
		string? committedFile = null,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var fs = RunnerTempFileSystem.ForEvaluateArtifact(metadata);
		var service = new ChangelogGithubDecisionService(logFactory, fs);

		var args = new GithubDecisionArguments { MetadataPath = metadata, CommitOutcome = commitOutcome, CommittedFile = committedFile };

		serviceInvoker.AddCommand(service, args, static async (s, collector, state, ctx) => await s.RecordDecision(collector, state, ctx));

		return await serviceInvoker.InvokeAsync(ctx);
	}
}
