// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions;
using System.Text.Json;
using Elastic.Codex.Navigation;
using Elastic.Codex.Page;
using Elastic.Codex.Sourcing;
using Elastic.Documentation;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Indexing.Exporters;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Navigation.Isolated.Node;
using Elastic.Documentation.Serialization;
using Elastic.Documentation.Services;
using Elastic.Documentation.Site;
using Elastic.Documentation.Site.Navigation;
using Elastic.Markdown;
using Elastic.Markdown.Exporters;
using Elastic.Markdown.IO;
using Microsoft.Extensions.Logging;
using Nullean.ScopedFileSystem;

namespace Elastic.Codex.Building;

/// <summary>
/// Service for building all documentation sets in a codex. It reaches the network, the application data folder and the
/// clone of the codex link index only through the <see cref="CodexBuildEnvironment"/> it is given.
/// </summary>
public class CodexBuildService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	CodexBuildEnvironment environment
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<CodexBuildService>();

	private const int ConcurrentLoads = 32;
	private const int ConcurrentBuilds = 6;

	// the link files one run reads are the same for every documentation set, so a hint is reported once
	private readonly HashSet<string> _emittedLinkHints = [];

	/// <summary>
	/// Builds all documentation sets from the cloned checkouts.
	/// When <paramref name="exporters"/> includes the Elasticsearch exporter, a single shared exporter
	/// is created and its lifecycle is managed across all documentation sets.
	/// </summary>
	public async Task<CodexBuildResult> BuildAll(
		CodexContext context,
		CodexCloneResult cloneResult,
		ScopedFileSystem fileSystem,
		Cancel ctx,
		IReadOnlySet<Exporter>? exporters = null
	)
	{
		var outputDir = context.OutputDirectory;
		if (outputDir.Exists)
		{
			_logger.LogInformation("Cleaning target output directory: {Directory}", outputDir.FullName);
			outputDir.Delete(true);
		}

		outputDir.Create();

		_logger.LogInformation("Building {Count} documentation sets to {Directory}", cloneResult.Checkouts.Count, outputDir.FullName);

		var documentationSets = new Dictionary<string, IDocumentationSetNavigation>();
		var buildContexts = new List<CodexDocumentationSetBuildContext>();

		var environmentName = context.Configuration.Environment ?? "internal";

		// Phase 1: Load and parse all documentation sets
		// Each docset waits on the network for its link index and release notes, so they load together. The results
		// land at their checkout's index, so the order of the codex is that of the configuration.
		var checkouts = cloneResult.Checkouts;
		var loaded = new CodexDocumentationSetBuildContext?[checkouts.Count];
		await Parallel.ForEachAsync(
			Enumerable.Range(0, checkouts.Count),
			new ParallelOptions { MaxDegreeOfParallelism = ConcurrentLoads, CancellationToken = ctx },
			async (i, token) => loaded[i] = await LoadDocumentationSet(context, checkouts[i], fileSystem, token)
		);
		foreach (var buildContext in loaded)
		{
			if (buildContext is null)
				continue;
			buildContexts.Add(buildContext);
			documentationSets[buildContext.Checkout.Reference.ResolvedRepoName] = buildContext.DocumentationSet.Navigation;
		}

		// Phase 2: Create codex navigation
		var codexNavigation = new CodexNavigation(
			context.Configuration,
			cloneResult.DocumentationSetReferences,
			new CodexDocumentationContext(context),
			documentationSets
		);

		// Phase 3: Build each documentation set
		// When exporters are specified (e.g., Elasticsearch), create a single shared exporter
		// with one _batchIndexDate across all doc sets, mirroring AssemblerBuilder.BuildAllAsync
		IMarkdownExporter[]? sharedExporters = null;
		if (exporters is not null && buildContexts.Count > 0)
		{
			var firstContext = buildContexts[0].BuildContext;
			firstContext.Endpoints.Environment = environmentName; // from codex.yml; ensures the correct index (e.g. internal)
			sharedExporters = CreateExporters(context, firstContext, exporters);
			var startTasks = sharedExporters.Select(async e => await e.StartAsync(ctx));
			await Task.WhenAll(startTasks);
		}

		var effectiveExporters = exporters ?? ExportOptions.Default;
		var redirects = new Dictionary<string, string>();
		// Documentation sets build together: each page loop is already parallel but small sets leave cores idle
		// between them. Each set records its own cross-links, so nothing a set writes depends on build order.
		var buildResults = new BuildDocumentationSetResult?[buildContexts.Count];
		await Parallel.ForEachAsync(
			Enumerable.Range(0, buildContexts.Count),
			new ParallelOptions { MaxDegreeOfParallelism = ConcurrentBuilds, CancellationToken = ctx },
			async (i, token) => buildResults[i] = await BuildDocumentationSet(context, buildContexts[i], sharedExporters, token)
		);
		// Redirects are collected in configuration order, as when the sets were built one after the other.
		for (var i = 0; i < buildContexts.Count; i++)
		{
			var buildContext = buildContexts[i];
			var buildResult = buildResults[i];
			if (buildResult is { Success: true } && buildResult.Redirects.Count > 0)
				CollectRedirects(
					redirects,
					buildResult.Redirects,
					buildContext.Checkout.Reference.ResolvedRepoName,
					buildContext.DocumentationSet.CrossLinkResolver,
					context
				);
		}

		foreach (var buildContext in buildContexts)
		{
			if (buildContext.DocumentationSet.CrossLinkResolver is CrossLinkResolver fetched)
				CrossLinkFetchDiagnostics.EmitFetchFailures(
					context.Collector,
					buildContext.BuildContext.ConfigurationPath.FullName,
					fetched
				);
		}

		if (effectiveExporters.Contains(Exporter.Redirects) && redirects.Count > 0)
			await OutputRedirectsAsync(context, redirects, ctx);

		if (sharedExporters is not null)
		{
			foreach (var exporter in sharedExporters)
			{
				_logger.LogInformation("Calling FinishExportAsync on {ExporterName}", exporter.GetType().Name);
				_ = await exporter.FinishExportAsync(context.OutputDirectory, ctx);
			}

			var stopTasks = sharedExporters.Select(async e => await e.StopAsync(ctx));
			await Task.WhenAll(stopTasks);
		}

		// Phase 4: Generate codex landing and group pages
		CodexGenerator? codexGenerator = null;
		if (buildContexts.Count > 0)
		{
			codexGenerator = await GenerateCodexPages(context, buildContexts[0].BuildContext, codexNavigation, ctx);
		}

		return new CodexBuildResult(codexNavigation, buildContexts.Select(b => b.DocumentationSet).ToList(), codexGenerator);
	}

	private async Task<CodexDocumentationSetBuildContext?> LoadDocumentationSet(
		CodexContext context,
		CodexCheckout checkout,
		ScopedFileSystem fileSystem,
		Cancel ctx
	)
	{
		_logger.LogInformation("Loading documentation set: {Name}", checkout.Reference.Name);

		try
		{
			// All repos use stable /r/repoName paths (group-independent)
			var repoName = checkout.Reference.ResolvedRepoName;
			var sitePrefix = context.Configuration.SitePrefix?.Trim('/') ?? "";

			// Build output path: {outputDir}/{sitePrefix}/r/{repoName} or {outputDir}/r/{repoName} if no prefix
			var outputPath = string.IsNullOrEmpty(sitePrefix)
				? fileSystem.Path.Join(context.OutputDirectory.FullName, "r", repoName)
				: fileSystem.Path.Join(context.OutputDirectory.FullName, sitePrefix, "r", repoName);

			// Build URL path prefix: /r/{repoName} or /{sitePrefix}/r/{repoName}
			var pathPrefix = string.IsNullOrEmpty(sitePrefix) ? $"/r/{repoName}" : $"/{sitePrefix}/r/{repoName}";

			// Create git checkout information
			var git = CheckoutInformation(checkout, environment.Variables ?? SystemEnvironmentVariables.Instance);

			// Pre-compute codex site root for HTMX (no URL parsing in providers)
			var siteRootPath = string.IsNullOrEmpty(sitePrefix) ? "/" : $"/{sitePrefix.Trim('/')}/";

			// Parse canonical base URL from config for frontmatter URLs, canonical links, and report-issue
			var canonicalBaseUrl = !string.IsNullOrWhiteSpace(context.Configuration.CanonicalBaseUrl)
				&& Uri.TryCreate(context.Configuration.CanonicalBaseUrl, UriKind.Absolute, out var parsed) ? parsed : null;

			// Repository clone root must be BuildContext `source`: FindGitRoot(..., ceiling: rootFolder) only
			// discovers .git inside that ceiling (#3115). Using DocsDirectory alone would cap the ceiling
			// at the docs subtree and return null above repo/.git, breaking GithubEditUrl generation.
			// The docset file itself is passed explicitly so build reuses the docset clone discovery already
			// selected (which may prefer a non-default path such as `docs-dev/`), rather than rediscovering
			// one from the repository root and always landing on `docs/`.
			var docFs = DocumentationFileSystem.Resolve(
				checkout.RepositoryDirectory,
				new DocumentationScopeOptions
				{
					Output = outputPath,
					Git = git,
					ConfigurationFile = checkout.DocsetFile.FullName,
					Inner = context.ReadFileSystem.InnerFileSystem
				}
			);
			var buildContext = new BuildContext(context.Collector, docFs, configurationContext)
			{
				UrlPathPrefix = pathPrefix,
				SiteRootPath = siteRootPath,
				CanonicalBaseUrl = canonicalBaseUrl,
				Force = true,
				AllowIndexing = false,
				BuildType = BuildType.Codex
			};

			ICrossLinkResolver crossLinkResolver;
			var codexRepos = new HashSet<string> { repoName };

			if (buildContext.Configuration.CrossLinkEntries.Length > 0)
			{
				var fetcher = new DocSetConfigurationCrossLinkFetcher(
					logFactory,
					buildContext.Configuration,
					environment.PublicLinkIndex,
					buildContext.Configuration.Registry != DocSetRegistry.Public ? environment.CodexLinkIndex : null,
					environment.ApplicationData
				);
				var crossLinks = await fetcher.FetchCrossLinks(ctx);
				lock (_emittedLinkHints)
					CrossLinkFetchDiagnostics.EmitLinkHints(context.Collector, crossLinks, _emittedLinkHints);
				if (crossLinks.CodexRepositories is not null)
					codexRepos.UnionWith(crossLinks.CodexRepositories);
				var uriResolver = new CodexAwareUriResolver(codexRepos.ToFrozenSet(), useRelativePaths: true);
				crossLinkResolver = new CrossLinkResolver(crossLinks, uriResolver);
			}
			else
			{
				var uriResolver = new CodexAwareUriResolver(codexRepos.ToFrozenSet(), useRelativePaths: true);
				crossLinkResolver = new CrossLinkResolver(FetchedCrossLinks.Empty, uriResolver);
			}

			// Prefetch CDN-hosted release notes for products declared under `release_notes` in docset.yml.
			var releaseNotesResolver = await ReleaseNotesFetcher.PrefetchAsync(
				buildContext,
				logFactory,
				ctx,
				environment.ReleaseNotesHandler
			);

			// Create documentation set
			var documentationSet = new DocumentationSet(buildContext, logFactory, crossLinkResolver, releaseNotesResolver);
			await documentationSet.ResolveDirectoryTree(ctx);

			return new CodexDocumentationSetBuildContext(checkout, buildContext, documentationSet);
		}
		catch (Exception ex)
		{
			context.Collector.EmitError(
				context.ConfigurationPath,
				$"Failed to load documentation set '{checkout.Reference.Name}': {ex.Message}"
			);
			_logger.LogError(ex, "Failed to load documentation set {Name}", checkout.Reference.Name);
			return null;
		}
	}

	private async Task<BuildDocumentationSetResult> BuildDocumentationSet(
		CodexContext context,
		CodexDocumentationSetBuildContext buildContext,
		IMarkdownExporter[]? sharedExporters,
		Cancel ctx
	)
	{
		_logger.LogInformation("Building documentation set: {Name}", buildContext.Checkout.Reference.Name);

		try
		{
			var docContext = buildContext.BuildContext;
			var documentationSet = buildContext.DocumentationSet;
			var codexBreadcrumbs = ResolveCodexBreadcrumbs(context, buildContext);
			var manageLifecycle = sharedExporters is null;
			var allExporters = sharedExporters ?? CreateExporters(context, docContext, ExportOptions.Default);

			if (manageLifecycle)
			{
				var startTasks = allExporters.Select(async e => await e.StartAsync(ctx));
				await Task.WhenAll(startTasks);
			}

			var generator = new DocumentationGenerator(
				documentationSet,
				logFactory,
				documentationSet,
				markdownExporters: allExporters,
				pageViewFactory: new CodexPageViewFactory(context.Configuration.Title, codexBreadcrumbs)
			);

			var result = await generator.GenerateAll(ctx);

			if (manageLifecycle)
			{
				var finishTasks = allExporters.Select(async e => await e.FinishExportAsync(docContext.OutputDirectory, ctx));
				_ = await Task.WhenAll(finishTasks);

				var stopTasks = allExporters.Select(async e => await e.StopAsync(ctx));
				await Task.WhenAll(stopTasks);
			}

			return new BuildDocumentationSetResult(docContext.Collector.Errors == 0, result.Redirects);
		}
		catch (Exception ex)
		{
			context.Collector.EmitError(
				context.ConfigurationPath,
				$"Failed to build documentation set '{buildContext.Checkout.Reference.Name}': {ex.Message}"
			);
			_logger.LogError(ex, "Failed to build documentation set {Name}", buildContext.Checkout.Reference.Name);
			return new BuildDocumentationSetResult(false, new Dictionary<string, LinkRedirect>());
		}
	}

	/// <summary>
	/// Composes markdown exporters for a codex documentation set build. The LLM exporter is special-cased
	/// because it writes sibling <c>{folder}.md</c> files one level above a docset's own output directory —
	/// out of scope for a per-docset write filesystem — so it needs the codex-wide write filesystem instead.
	/// </summary>
	private IMarkdownExporter[] CreateExporters(CodexContext context, BuildContext docContext, IReadOnlySet<Exporter> exporters)
	{
		docContext.Endpoints.BuildType = "codex";
		if (!exporters.Contains(Exporter.LLMText))
			return exporters.CreateMarkdownExporters(logFactory, docContext).ToArray();

		// ExportOptions.Default is a shared static HashSet -- copy before mutating, never touch it in place.
		var withoutLlm = new HashSet<Exporter>(exporters);
		_ = withoutLlm.Remove(Exporter.LLMText);
		return withoutLlm
			.CreateMarkdownExporters(logFactory, docContext)
			.Append(new LlmMarkdownExporter(writeFileSystem: context.WriteFileSystem))
			.ToArray();
	}

	internal static GitCheckoutInformation CheckoutInformation(CodexCheckout checkout, IEnvironmentVariables environment) =>
		new()
		{
			Branch = checkout.Reference.Branch,
			Remote = checkout.Reference.ResolvedOrigin,
			Ref = checkout.CommitHash,
			RepositoryName = checkout.Reference.Name,
			GitHubRef = environment.GetEnvironmentVariable("GITHUB_REF")
		};

	private static void CollectRedirects(
		Dictionary<string, string> allRedirects,
		IReadOnlyDictionary<string, LinkRedirect> redirects,
		string repository,
		ICrossLinkResolver linkResolver,
		CodexContext context
	)
	{
		if (redirects.Count == 0)
			return;

		foreach (var (k, v) in redirects)
		{
			if (v.To is { } to)
				allRedirects[Resolve(k)] = Resolve(to);
			else if (v.Many is { } many)
			{
				var target = many.FirstOrDefault(l => l.To is not null);
				if (target?.To is { } t)
					allRedirects[Resolve(k)] = Resolve(t);
			}
		}

		string Resolve(string path)
		{
			Uri? uri;
			if (Uri.IsWellFormedUriString(path, UriKind.Absolute)) // Cross-repo links
			{
				var crossLinkUri = new Uri(path);
				var resolution = linkResolver.Resolve(crossLinkUri);
				uri = resolution.ResolvedUri();
				if (uri is null)
					context.Collector.EmitError(context.ConfigurationPath.FullName, resolution.ToDiagnosticMessage(crossLinkUri));
			}
			else // Relative links
			{
				uri = linkResolver.UriResolver.Resolve(new Uri($"{repository}://{path}"), CrossLinkResolver.ToTargetUrlPath(path));
			}

			return uri is null ? string.Empty : uri.IsAbsoluteUri ? uri.AbsolutePath : uri.OriginalString;
		}
	}

	private async Task OutputRedirectsAsync(CodexContext context, Dictionary<string, string> redirects, Cancel ctx)
	{
		var uniqueRedirects = redirects.Where(
			x => !x.Key.TrimEnd('/').Equals(x.Value.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
		).ToDictionary();
		var redirectsFile = context
			.WriteFileSystem
			.FileInfo
			.New(context.WriteFileSystem.Path.Join(context.OutputDirectory.FullName, "redirects.json"));
		_logger.LogInformation("Writing {Count} resolved redirects to {Path}", uniqueRedirects.Count, redirectsFile.FullName);

		var redirectsJson = JsonSerializer.Serialize(uniqueRedirects, SourceGenerationContext.Default.DictionaryStringString);
		await context.WriteFileSystem.File.WriteAllTextAsync(redirectsFile.FullName, redirectsJson, ctx);
	}

	private static IReadOnlyList<CodexBreadcrumb> ResolveCodexBreadcrumbs(
		CodexContext context,
		CodexDocumentationSetBuildContext buildContext
	)
	{
		var reference = buildContext.Checkout.Reference;
		var sitePrefix = context.Configuration.SitePrefix?.Trim('/') ?? "";
		var repoName = reference.ResolvedRepoName;
		var groupId = reference.Group;
		var homeUrl = string.IsNullOrEmpty(sitePrefix) ? "/" : $"/{sitePrefix}/";
		var docSetUrl = string.IsNullOrEmpty(sitePrefix) ? $"/r/{repoName}" : $"/{sitePrefix}/r/{repoName}";
		var indexTitle = buildContext.DocumentationSet.Navigation.Index.Model.Title;
		var docSetTitle = !string.IsNullOrEmpty(indexTitle) ? indexTitle : repoName;

		if (string.IsNullOrEmpty(groupId))
			return [new CodexBreadcrumb("Home", homeUrl), new CodexBreadcrumb(docSetTitle, docSetUrl)];

		var groupUrl = string.IsNullOrEmpty(sitePrefix) ? $"/g/{groupId}" : $"/{sitePrefix}/g/{groupId}";
		var groupDef = context.Configuration.Groups.FirstOrDefault(g => g.Id == groupId);
		var groupTitle = groupDef?.Name ?? groupId;
		return [
			new CodexBreadcrumb("Home", homeUrl),
			new CodexBreadcrumb(groupTitle, groupUrl),
			new CodexBreadcrumb(docSetTitle, docSetUrl)
		];
	}

	private async Task<CodexGenerator> GenerateCodexPages(
		CodexContext context,
		BuildContext docSetBuildContext,
		CodexNavigation codexNavigation,
		Cancel ctx
	)
	{
		_logger.LogInformation("Generating codex pages");

		// Pre-compute codex site root for HTMX
		var siteRootPath = string.IsNullOrEmpty(context.Configuration.SitePrefix) ? "/" : $"/{context.Configuration.SitePrefix.Trim('/')}/";

		// Create a codex-specific build context using the doc set's context as a base
		// but with codex-specific URL prefix
		var codexBuildContext = docSetBuildContext with
		{
			UrlPathPrefix = context.Configuration.SitePrefix,
			SiteRootPath = siteRootPath,
			Force = true,
			AllowIndexing = false
		};

		// Use CodexGenerator to render the codex pages to the codex's output directory
		var codexGenerator = new CodexGenerator(logFactory, codexBuildContext, context.OutputDirectory);
		await codexGenerator.Generate(codexNavigation, ctx);
		return codexGenerator;
	}
}

/// <summary>
/// Result of building a codex.
/// </summary>
/// <param name="Navigation">The codex navigation structure.</param>
/// <param name="DocumentationSets">The built documentation sets.</param>
/// <param name="CodexGenerator">Generator for re-rendering codex pages (e.g. for dev server).</param>
public record CodexBuildResult(
	CodexNavigation Navigation,
	IReadOnlyList<DocumentationSet> DocumentationSets,
	CodexGenerator? CodexGenerator = null
);

/// <summary>
/// Result of building a documentation set, including redirects for aggregation in the codex build.
/// </summary>
/// <param name="Success">Whether the build completed without errors.</param>
/// <param name="Redirects">Redirect mappings from the documentation set, if available.</param>
public record BuildDocumentationSetResult(bool Success, IReadOnlyDictionary<string, LinkRedirect> Redirects);

/// <summary>
/// Build context for a single documentation set within the codex.
/// </summary>
public record CodexDocumentationSetBuildContext(CodexCheckout Checkout, BuildContext BuildContext, DocumentationSet DocumentationSet);

/// <summary>
/// Documentation context adapter for codex navigation creation.
/// </summary>
internal sealed class CodexDocumentationContext(CodexContext codexContext) : ICodexDocumentationContext
{
	/// <inheritdoc />
	public IFileInfo ConfigurationPath => codexContext.ConfigurationPath;

	/// <inheritdoc />
	public IDiagnosticsCollector Collector => codexContext.Collector;

	/// <inheritdoc />
	public DocumentationWriteFileSystem WriteFileSystem => codexContext.WriteFileSystem;

	/// <inheritdoc />
	public IDirectoryInfo OutputDirectory => codexContext.OutputDirectory;

	/// <inheritdoc />
	public BuildType BuildType => BuildType.Codex;

	/// <inheritdoc />
	public void EmitError(string message) => codexContext.Collector.EmitError(codexContext.ConfigurationPath, message);
}
