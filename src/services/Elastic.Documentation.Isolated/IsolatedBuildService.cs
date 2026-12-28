// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text.Json;
using Actions.Core.Services;
using Elastic.ApiExplorer;
using Elastic.ApiExplorer.Floating;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Inference;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Indexing.Exporters;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Navigation.Floating;
using Elastic.Documentation.Serialization;
using Elastic.Documentation.Services;
using Elastic.Markdown;
using Elastic.Markdown.Exporters;
using Elastic.Markdown.IO;
using Microsoft.Extensions.Logging;
using Nullean.ScopedFileSystem;
using static System.StringComparison;

namespace Elastic.Documentation.Isolated;

/// <summary>What an isolated build reaches outside the process, to replace in a test: each is the real service when left out.</summary>
public sealed class IsolatedBuildSeams
{
	/// <summary>The public link index the cross links resolve against.</summary>
	public ILinkIndexReader? LinkIndexReader { get; init; }

	/// <summary>The folder the link index cache lives in.</summary>
	public ApplicationDataFileSystem? ApplicationData { get; init; }

	/// <summary>The handler the release notes CDN is fetched through.</summary>
	public HttpMessageHandler? ReleaseNotesHandler { get; init; }
}

public class IsolatedBuildService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	ICoreService githubActionsService,
	IEnvironmentVariables environmentVariables,
	IsolatedBuildSeams? seams = null
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<IsolatedBuildService>();
	private readonly IEnvironmentVariables _env = environmentVariables;

	public bool IsStrict(bool? strict)
	{
		if (bool.TryParse(githubActionsService.GetInput("strict"), out var strictValue) && strictValue)
			return strictValue;
		return strict.HasValue && strict.Value;
	}

	private sealed record BuildSettings(
		bool Strict,
		IReadOnlySet<Exporter> Exporters,
		string? PathPrefix,
		bool Force,
		bool AllowIndexing,
		Uri CanonicalBaseUri,
		bool SkipOpenApi,
		bool SkipCrossLinks,
		bool RunningOnCi
	);

	private BuildSettings ResolveSettings(IsolatedBuildOptions options)
	{
		var strict = IsStrict(options.Strict);
		var metadataOnly = options.MetadataOnly;

		if (bool.TryParse(githubActionsService.GetInput("metadata-only"), out var metaValue) && metaValue)
			metadataOnly ??= metaValue;

		var exporters = options.Exporters ?? (metadataOnly.GetValueOrDefault(false) ? ExportOptions.MetadataOnly : ExportOptions.Default);
		var pathPrefix = options.PathPrefix ?? githubActionsService.GetInput("prefix");
		var runningOnCi = _env.IsRunningOnCI;
		var force = options.Force;

		if (runningOnCi)
		{
			_logger.LogInformation("Build running on CI, forcing a full rebuild of the destination folder");
			force = true;
		}

		return new BuildSettings(
			strict,
			exporters,
			pathPrefix,
			force ?? false,
			options.AllowIndexing ?? false,
			options.CanonicalBaseUrl ?? new Uri("https://docs-v3-preview.elastic.dev"),
			options.SkipApi,
			options.SkipCrossLinks,
			runningOnCi
		);
	}

	private BuildContext CreateContext(IDiagnosticsCollector collector, DocumentationFileSystem docFs, BuildSettings settings) =>
		new(collector, docFs, configurationContext)
		{
			AvailableExporters = settings.Exporters,
			UrlPathPrefix = settings.PathPrefix,
			Force = settings.Force,
			SkipOpenApi = settings.SkipOpenApi,
			AllowIndexing = settings.AllowIndexing,
			CanonicalBaseUrl = settings.CanonicalBaseUri,
		};

	public async Task<bool> Build(
		IDiagnosticsCollector collector,
		IsolatedBuildOptions options,
		IFileSystem? writeFileSystem = null,
		Cancel ctx = default
	)
	{
		var path = options.Path?.FullName;
		var output = options.Output?.FullName;
		var settings = ResolveSettings(options);
		BuildContext context;

		try
		{
			var docFs = DocumentationFileSystem.Resolve(
				path,
				new DocumentationScopeOptions { Output = options.Output?.FullName, InnerWrite = writeFileSystem }
			);
			context = CreateContext(collector, docFs, settings);
		}
		// On CI, we are running on a merge commit which may have changes against an older
		// docs folder (this can happen on out-of-date PR's).
		// At some point in the future we can remove this try catch
		catch (DocumentationPathException e) when (settings.RunningOnCi)
		{
			// Derive the default output from `path` so it stays within the write FS scope.
			// Using Paths.WorkingDirectoryRoot would be wrong when --path points to a different repo.
			var rootFolder = !string.IsNullOrWhiteSpace(path) ? path : Paths.WorkingDirectoryRoot.FullName;
			var fallbackFs = writeFileSystem ?? new FileSystem();
			var outputDirectory = fallbackFs.DirectoryInfo.New(output ?? Path.Join(rootFolder, ".artifacts/docs/html"));
			// we temporarily do not error when pointed to a non-documentation folder.
			_ = fallbackFs.Directory.CreateDirectory(outputDirectory.FullName);

			// Surfaced as a warning (not swallowed at Information level) so that when the underlying
			// cause is a real bug — not the stale-merge-commit case this catch was written for —
			// the --git-dir remedy in e.Message actually reaches whoever is reading the failed run,
			// rather than being buried above a later, unrelated artifact-upload failure.
			_logger.LogWarning(
				"Skipping build on CI: {Message} If the docs folder is not actually out of date on a stale merge commit, this indicates a real path-resolution issue.",
				e.Message
			);

			await githubActionsService.SetOutputAsync("skip", "true");
			return true;
		}

		return await GenerateAsync(context, settings, ctx);
	}

	/// <summary>
	/// Builds from an already-resolved documentation file system, for callers that synthesize the docset
	/// (for example from an in-memory file system) instead of pointing at a directory on disk.
	/// </summary>
	public async Task<bool> BuildFrom(
		IDiagnosticsCollector collector,
		IsolatedBuildOptions options,
		DocumentationFileSystem docFs,
		Cancel ctx = default
	)
	{
		var settings = ResolveSettings(options);
		return await GenerateAsync(CreateContext(collector, docFs, settings), settings, ctx);
	}

	private async Task<bool> GenerateAsync(BuildContext context, BuildSettings settings, Cancel ctx)
	{
		var runningOnCi = settings.RunningOnCi;
		var exporters = settings.Exporters;

		if (runningOnCi)
			await githubActionsService.SetOutputAsync("skip", "false");

		// Release notes and the link index come from different hosts, so the two waits overlap.
		var releaseNotesTask = ReleaseNotesFetcher.PrefetchAsync(context, logFactory, ctx, seams?.ReleaseNotesHandler);

		ICrossLinkResolver crossLinkResolver;
		Task<ICrossLinkResolver>? crossLinksTask = null;
		if (settings.SkipCrossLinks)
		{
			_logger.LogInformation("Skipping cross-link fetching for fast validation build");
			crossLinkResolver = NoopCrossLinkResolver.Instance;
		}
		else
		{
			// The docset reads its files while the link index is fetched; only resolving a link waits for it.
			crossLinksTask = FetchCrossLinkResolverAsync(context, seams, ctx);
			crossLinkResolver = new DeferredCrossLinkResolver(crossLinksTask);
		}

		// CDN-hosted release notes for products declared under `release_notes` in docset.yml.
		var releaseNotesResolver = new DeferredReleaseNotesResolver(releaseNotesTask);

		// The specs are needed when the tree resolves, long after the build starts: fetch and parse them from the start.
		// The generator renders through a renderer that exists once the docset is read.
		var apiRenderer = new DeferredMarkdownStringRenderer();
		var openApiGenerator = settings.SkipOpenApi ? null : new OpenApiGenerator(logFactory, context, apiRenderer);
		openApiGenerator?.PrefetchDocuments(ctx);

		// always delete output folder on CI
		var apiSections = new ApiFloatingSectionProvider(context);
		var set = new DocumentationSet(
			context,
			logFactory,
			crossLinkResolver,
			releaseNotesResolver,
			new FloatingSectionRegistry([apiSections])
		);
		if (runningOnCi)
			set.ClearOutputDirectory();

		var documentInferrer = new DocumentInferrerService(
			context.Catalog.Products,
			context.Catalog.VersioningSystems,
			context.Catalog.LegacyUrlMappings,
			set.Configuration,
			context.Git
		);
		var markdownExporters = exporters.CreateMarkdownExporters(logFactory, context, branded: context.Configuration.Branding is not null);

		var tasks = markdownExporters.Select(async e => await e.StartAsync(ctx));
		await Task.WhenAll(tasks);

		var generator = new DocumentationGenerator(
			set,
			logFactory,
			set,
			null,
			null,
			markdownExporters.ToArray(),
			documentInferrer: documentInferrer
		);
		apiRenderer.Attach(generator.MarkdownStringRenderer);
		// The API section roots exist already. The generator fills their children when the docset resolves its tree.
		if (openApiGenerator is not null)
			apiSections.Attach(openApiGenerator);

		var result = await generator.GenerateAll(ctx);
		_ = await releaseNotesTask;

		if (openApiGenerator is not null)
			await openApiGenerator.Generate(ctx);

		// After OpenAPI generation, so a link on an API `children:` page is counted as well.
		if (crossLinksTask is not null)
			CrossLinkFetchDiagnostics.EmitFetchFailures(
				context.Collector,
				context.ConfigurationPath.FullName,
				(CrossLinkResolver)await crossLinksTask
			);

		if (runningOnCi)
			await githubActionsService.SetOutputAsync("landing-page-path", set.FirstInterestingUrl);

		if (result.Redirects.Count > 0)
			await WriteRedirectsAsync(result.Redirects, context, ctx);

		var finishTasks = markdownExporters.Select(async e => await e.FinishExportAsync(context.OutputDirectory, ctx));
		_ = await Task.WhenAll(finishTasks);

		tasks = markdownExporters.Select(async e => await e.StopAsync(ctx));
		await Task.WhenAll(tasks);
		_logger.LogInformation("Finished building and exporting exporters {Exporters}", exporters);

		return settings.Strict ? context.Collector.Errors + context.Collector.Warnings == 0 : context.Collector.Errors == 0;
	}

	private async Task<ICrossLinkResolver> FetchCrossLinkResolverAsync(BuildContext context, IsolatedBuildSeams? seams, Cancel ctx)
	{
		using var codexReader = context.Configuration.Registry != DocSetRegistry.Public
			? new GitLinkIndexReader(
				context.Configuration.Registry.ToStringFast(true),
				seams?.ApplicationData ?? new ApplicationDataFileSystem()
			)
			: null;

		var crossLinkFetcher = new DocSetConfigurationCrossLinkFetcher(
			logFactory,
			context.Configuration,
			seams?.LinkIndexReader,
			codexReader,
			seams?.ApplicationData
		);
		var crossLinks = await crossLinkFetcher.FetchCrossLinks(ctx).ConfigureAwait(false);
		CrossLinkFetchDiagnostics.EmitLinkHints(context.Collector, crossLinks);
		IUriEnvironmentResolver? uriResolver = crossLinks.CodexRepositories is not null
			? new CodexAwareUriResolver(crossLinks.CodexRepositories)
			: null;
		return new CrossLinkResolver(crossLinks, uriResolver);
	}

	private async Task WriteRedirectsAsync(IReadOnlyDictionary<string, LinkRedirect> redirects, BuildContext context, Cancel ctx)
	{
		var pathPrefix = (context.UrlPathPrefix ?? string.Empty).TrimEnd('/');
		var resolved = new Dictionary<string, string>();

		foreach (var (from, redirect) in redirects)
		{
			string? to = null;
			if (redirect.To is not null)
				to = redirect.To;
			else if (redirect.Many is { Length: > 0 })
				to = redirect.Many.FirstOrDefault(r => r.To is not null)?.To;

			if (to is null || to.Contains("://"))
				continue;

			var fromUrl = ToAbsoluteUrl(from, pathPrefix);
			var toUrl = ToAbsoluteUrl(to, pathPrefix);

			if (
				!string.IsNullOrEmpty(fromUrl)
				&& !string.IsNullOrEmpty(toUrl)
				&& !fromUrl.TrimEnd('/').Equals(toUrl.TrimEnd('/'), OrdinalIgnoreCase)
			)
			{
				resolved[fromUrl] = toUrl;
			}
		}

		if (resolved.Count == 0)
			return;

		var redirectsFile = context.WriteFileSystem.FileInfo.New(Path.Join(context.OutputDirectory.FullName, "redirects.json"));
		_logger.LogInformation("Writing {Count} resolved redirects to {Path}", resolved.Count, redirectsFile.FullName);

		var json = JsonSerializer.Serialize(resolved, SourceGenerationContext.Default.DictionaryStringString);
		await context.WriteFileSystem.File.WriteAllTextAsync(redirectsFile.FullName, json, ctx);
	}

	internal static string ToAbsoluteUrl(string path, string pathPrefix)
	{
		pathPrefix = pathPrefix.TrimEnd('/');

		if (path.EndsWith(".md", OrdinalIgnoreCase))
			path = path[..^3];

		if (path.EndsWith("/index", OrdinalIgnoreCase))
			path = path[..^6];
		else if (path.Equals("index", OrdinalIgnoreCase))
			return string.IsNullOrEmpty(pathPrefix) ? "/" : pathPrefix;

		if (string.IsNullOrEmpty(path))
			return string.IsNullOrEmpty(pathPrefix) ? "/" : pathPrefix;

		return $"{pathPrefix}/{path}";
	}
}
