// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.IO.Pipelines;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Inference;
using Elastic.Documentation.Configuration.LegacyUrlMappings;
using Elastic.Documentation.Configuration.Products;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.Navigation;
using Elastic.Markdown.Exporters;
using Elastic.Markdown.Extensions.DetectionRules;
using Elastic.Markdown.Helpers;
using Elastic.Markdown.IO;
using Elastic.Markdown.Myst;
using Elastic.Markdown.Myst.Renderers;
using Elastic.Markdown.Page;
using Markdig.Syntax;
using RazorSlices;
using IFileInfo = System.IO.Abstractions.IFileInfo;

namespace Elastic.Markdown;

public class HtmlWriter(
	DocumentationSet documentationSet,
	IFileSystem writeFileSystem,
	IDescriptionGenerator descriptionGenerator,
	IPageViewFactory? pageViewFactory = null,
	INavigationTraversable? positionalNavigation = null,
	INavigationHtmlWriter? navigationHtmlWriter = null,
	ILegacyUrlMapper? legacyUrlMapper = null,
	IDocumentInferrerService? documentInferrerService = null
) : IMarkdownStringRenderer
{
	private DocumentationSet DocumentationSet { get; } = documentationSet;

	private readonly ConcurrentDictionary<string, byte> _warnedApiLinks = [];

	private INavigationHtmlWriter NavigationHtmlWriter { get; } = navigationHtmlWriter
		?? new IsolatedBuildNavigationHtmlWriter(documentationSet.Context, documentationSet.Navigation);

	private StaticFileContentHashProvider StaticFileContentHashProvider { get; } = new(
		new EmbeddedOrPhysicalFileProvider(documentationSet.Context)
	);
	private ILegacyUrlMapper LegacyUrlMapper { get; } = legacyUrlMapper ?? new NoopLegacyUrlMapper();
	private INavigationTraversable NavigationTraversable { get; } = positionalNavigation ?? documentationSet;

	private IDocumentInferrerService DocumentInferrerService { get; } = documentInferrerService ?? new NoopDocumentInferrer();
	private IPageViewFactory PageViewFactory { get; } = pageViewFactory ?? new DefaultPageViewFactory();

	/// <inheritdoc />
	public string Render(string markdown, IFileInfo? source) => RenderCore(markdown, source, stripFirstHeadingLevel1: true);

	/// <inheritdoc />
	public string RenderPreservingFirstHeading(string markdown, IFileInfo? source) =>
		RenderPreservingFirstHeadingWithMetadata(markdown, source).Html;

	/// <inheritdoc />
	public MarkdownRenderResult RenderPreservingFirstHeadingWithMetadata(string markdown, IFileInfo? source)
	{
		source ??= DocumentationSet.Context.ConfigurationPath;
		var parsed = DocumentationSet.MarkdownParser.ParseStringAsync(markdown, source, null);
		var (title, metaTitle) = MarkdownFile.ReadTitles(parsed, DocumentationSet.Context, source);
		return new(MarkdownFile.CreateHtml(parsed, stripFirstHeadingLevel1: false), title, metaTitle);
	}

	/// <inheritdoc />
	public string RenderApiDescription(string markdown, IFileInfo? source, ApiDescriptionOrigin? origin)
	{
		source ??= DocumentationSet.Context.ConfigurationPath;
		var parsed = DocumentationSet.MarkdownParser.ParseApiDescriptionString(markdown, source);
		CheckApiLinks(parsed, source, origin);
		return MarkdownFile.CreateHtml(parsed, stripFirstHeadingLevel1: true, MarkdownParser.ApiDescriptionPipeline);
	}

	// Descriptions parse without link validation, so the links they hold between API pages are checked here.
	private void CheckApiLinks(MarkdownDocument parsed, IFileInfo source, ApiDescriptionOrigin? origin)
	{
		var context = DocumentationSet.Context;
		foreach (var url in OutboundLinkExtractor.Extract(parsed) ?? [])
		{
			// A shared description renders on every page that shows it, so each broken link is hinted once.
			if (
				ApiLinkCheck.GetHint(
					DocumentationSet.CrossLinkResolver,
					url,
					context.UrlPathPrefix,
					context.Configuration.SuppressDiagnostics
				) is { } hint
				&& _warnedApiLinks.TryAdd(hint, 0)
			)
			{
				if (origin is null)
					context.Collector.EmitHint(source.FullName, hint);
				else
					context.Collector.EmitHint(
						origin.SpecFile,
						$"{hint} Found in a description of the {origin.Branch} spec, on {origin.PageUrl}."
					);
			}
		}
	}

	/// <inheritdoc />
	public IReadOnlyList<HeadingItem> ReadApiDescriptionHeadings(string markdown, IFileInfo? source)
	{
		source ??= DocumentationSet.Context.ConfigurationPath;
		var parsed = DocumentationSet.MarkdownParser.ParseApiDescriptionString(markdown, source);
		return RenderedHeadings.Read(parsed, stripFirstHeadingLevel1: true);
	}

	private string RenderCore(string markdown, IFileInfo? source, bool stripFirstHeadingLevel1)
	{
		source ??= DocumentationSet.Context.ConfigurationPath;
		var parsed = DocumentationSet.MarkdownParser.ParseStringAsync(markdown, source, null);
		return MarkdownFile.CreateHtml(parsed, stripFirstHeadingLevel1);
	}

	public async Task<RenderResult> RenderLayout(MarkdownFile markdown, Cancel ctx = default)
	{
		var document = await markdown.ParseFullAsync(DocumentationSet.TryFindDocumentByRelativePath, ctx);
		return await RenderLayout(markdown, document, ctx);
	}

	private async Task<RenderResult> RenderLayout(MarkdownFile markdown, MarkdownDocument document, Cancel ctx = default) =>
		new() { Html = await (await CreateLayout(markdown, document, ctx)).RenderAsync(cancellationToken: ctx) };

	private async Task<RazorSlice> CreateLayout(MarkdownFile markdown, MarkdownDocument document, Cancel ctx)
	{
		var html = MarkdownFile.CreateHtml(document);
		await DocumentationSet.ResolveDirectoryTree(ctx);
		var navigationItem = NavigationTraversable.GetNavigationFor(markdown);

		var root = navigationItem.NavigationRoot;

		var navigationHtmlRenderResult = await NavigationHtmlWriter.RenderNavigation(root, navigationItem, ctx);

		var current = NavigationTraversable.GetNavigationFor(markdown);
		var previous = NavigationTraversable.GetPrevious(markdown);
		var next = NavigationTraversable.GetNext(markdown);
		var parents = NavigationTraversable.GetParentsOfMarkdownFile(markdown);

		// For hidden nav items (e.g. individual detection rule pages) there is no rendered nav link,
		// so JS can't mark anything as current. Point it at the nearest visible ancestor instead.
		// Island pages have their own sidebar nav so JS uses window.location directly — skip the parent lookup.
		var navActiveUrl = current.Hidden && current.FindIslandRoot() is null ? parents.FirstOrDefault(p => !p.Hidden)?.Url : null;
		var gitHubRepo = DocumentationSet.Context.Git.GitHubRepository;
		var branch = DocumentationSet.Context.Git.Branch;
		string? editUrl = null;
		if (gitHubRepo is not null && DocumentationSet.Context.Git != GitCheckoutInformation.Unavailable)
		{
			var checkoutDirectory = DocumentationSet.Context.DocumentationCheckoutDirectory;
			var relativeSourcePath = Path.GetRelativePath(
				checkoutDirectory.FullName,
				DocumentationSet.Context.DocumentationSourceDirectory.FullName
			);
			var path = UrlPath.Join(relativeSourcePath, markdown.RelativePath);
			editUrl = $"https://github.com/{gitHubRepo}/edit/{branch}/{path}";
		}

		Uri? reportLinkParameter = null;
		if (DocumentationSet.Context.CanonicalBaseUrl is not null)
		{
			reportLinkParameter = new Uri(DocumentationSet.Context.CanonicalBaseUrl, current.Url);
		}
		// Suppress the report URL for white-label builds — elastic/docs-content is an Elastic-owned repo
		var reportUrl = DocumentationSet.Configuration.Branding is null
			? $"https://github.com/elastic/docs-content/issues/new?template=issue-report.yaml&link={reportLinkParameter}&labels=source:web"
			: null;

		var siteName = DocumentationSet.Navigation.NavigationTitle;
		var legacyPages = LegacyUrlMapper.MapLegacyUrl(markdown.YamlFrontMatter?.MappedPages);

		// Resolve the right-gutter CTA: an explicit, known frontmatter id wins, then any `default_cta`
		// registered on the page's navigation file. Both are 'custom' and render in isolated builds too
		// (so authors can preview them); the built-in default stays assembler-only to preserve today's behavior.
		var cta = DocumentationSet.Configuration.ResolveCta(markdown.YamlFrontMatter?.Cta?.Id, markdown.RelativePath, out var ctaWarning);
		if (ctaWarning is not null)
			DocumentationSet.Context.Collector.EmitWarning(markdown.FilePath, ctaWarning);

		// Use DocumentInferrerService to get merged products and versioning info
		var inference = DocumentInferrerService.InferForMarkdown(
			DocumentationSet.Context.Git.RepositoryName,
			markdown.YamlFrontMatter?.MappedPages,
			DocumentationSet.Configuration.Products,
			markdown.YamlFrontMatter?.Products,
			markdown.YamlFrontMatter?.AppliesTo
		);
		var pageProducts = inference.RelatedProducts.ToHashSet();

		string? allVersionsUrl = null;

		// TODO exposese allversions again
		//if (PositionalNavigation.MarkdownNavigationLookup.TryGetValue("docs-content://versions.md", out var item))
		//	allVersionsUrl = item.Url;

		// Get versioning from inference result's product
		var pageVersioning = inference.Product?.VersioningSystem
			?? DocumentationSet.Context.Catalog.VersioningSystems?.GetVersioningSystem(VersioningSystemId.Stack)
			?? throw new InvalidOperationException(
				$"No versioning system available for page '{markdown.RelativePath}'. " +
					"Ensure VersionsConfiguration contains a Stack versioning system or the inferred product has a VersioningSystem defined."
			);

		var currentBaseVersion = pageVersioning.IsVersionless ? null : $"{pageVersioning.Base.Major}.{pageVersioning.Base.Minor}+";

		var breadcrumbs = current.BreadcrumbParents();
		var structuredBreadcrumbsJsonString = BreadcrumbJson.Serialize(
			breadcrumbs,
			markdown.Title ?? markdown.NavigationTitle,
			DocumentationSet.Context.CanonicalBaseUrl
		);

		// Git info for isolated header
		var gitBranch = DocumentationSet.Context.Git.Branch;
		var gitRef = DocumentationSet.Context.Git.Ref;
		string? gitHubDocsUrl = null;
		if (gitHubRepo is not null && !string.IsNullOrEmpty(gitBranch) && gitBranch != "unavailable")
		{
			var docsCheckoutDir = DocumentationSet.Context.DocumentationCheckoutDirectory;
			var relativeDocsPath = Path.GetRelativePath(
				docsCheckoutDir.FullName,
				DocumentationSet.Context.DocumentationSourceDirectory.FullName
			).Replace(Path.DirectorySeparatorChar, '/');
			gitHubDocsUrl = $"https://github.com/{gitHubRepo}/tree/{gitBranch}/{relativeDocsPath}";
		}

		var slice = PageViewFactory.Create(new IndexViewModel
		{
			BuildType = DocumentationSet.Context.BuildType,
			EnvironmentName = DocumentationSet.Context.EnvironmentName,
			PublicBaseUrl = DocumentationSet.Context.PublicBaseUrl,
			SiteName = siteName,
			DocSetName = DocumentationSet.Name,
			Title = markdown.Title ?? "[TITLE NOT SET]",
			Description = markdown.YamlFrontMatter?.Description ?? descriptionGenerator.GenerateDescription(document),
			TitleRaw = markdown.TitleRaw ?? "[TITLE NOT SET]",
			MarkdownHtml = html,
			PageTocItems = [.. markdown.PageTableOfContent.Values],
			CurrentDocument = markdown,
			CurrentNavigationItem = current,
			PreviousDocument = previous,
			NextDocument = next,
			Breadcrumbs = breadcrumbs,
			NavigationActiveUrl = navActiveUrl,
			NavigationHtml = navigationHtmlRenderResult.Sidebar,
			UrlPathPrefix = markdown.UrlPathPrefix,
			AppliesTo = markdown.YamlFrontMatter?.AppliesTo,
			GithubEditUrl = editUrl,
			MarkdownUrl = current.Url == "/" ? "/index.md" : current.Url.TrimEnd('/') + ".md",
			AllowIndexing = DocumentationSet.Context.AllowIndexing && markdown.YamlFrontMatter?.NoIndex != true &&
				(markdown.CrossLink.Equals("docs-content://index.md", StringComparison.OrdinalIgnoreCase) || markdown is
					DetectionRuleFile || !current.ExcludeFromIndexing),
			CanonicalBaseUrl = DocumentationSet.Context.CanonicalBaseUrl,
			GoogleTagManager = DocumentationSet.Context.GoogleTagManager,
			Optimizely = DocumentationSet.Context.Optimizely,
			Features = DocumentationSet.Configuration.Features,
			StaticFileContentHashProvider = StaticFileContentHashProvider,
			ReportIssueUrl = reportUrl,
			CurrentVersion = currentBaseVersion,
			AllVersionsUrl = allVersionsUrl,
			LegacyPages = legacyPages?.ToArray(),
			VersionDropdownItems = VersionDropDownItemViewModel.FromLegacyPageMappings(legacyPages?.ToArray()),
			Products = pageProducts,
			ProductHubs = DocumentationSet.Configuration.Branding is null
				? ProductHubLinks.For(pageProducts, DocumentationSet.Context.BuildType, markdown.UrlPathPrefix, current.Url)
				: [],
			VersioningSystem = pageVersioning,
			VersionsConfig = DocumentationSet.Context.Catalog.VersioningSystems,
			StructuredBreadcrumbsJson = structuredBreadcrumbsJsonString,
			// Git info for isolated header
			GitBranch = gitBranch != "unavailable" ? gitBranch : null,
			GitCommitShort = gitRef is { Length: >= 7 } r && r != "unavailable" ? r[..7] : null,
			GitRepository = gitHubRepo,
			GitHubDocsUrl = gitHubDocsUrl,
			GitHubRef = DocumentationSet.Context.Git.GitHubRef,
			Branding = DocumentationSet.Configuration.Branding,
			RedirectUrl = markdown.RedirectUrl,
			Cta = cta
		});

		return slice;
	}

	// The pipe collects the page in large segments and writes them whole, so the stream needs no buffer of its own (a 1 MB one is a large-object allocation per page).
	private const int FileBufferSize = 0;
	private const int PipeSegmentSize = 1 << 18;

	public async Task<MarkdownDocument> WriteAsync(
		IFileInfo outputFile,
		MarkdownFile markdown,
		IConversionCollector? collector,
		Cancel ctx = default
	)
	{
		if (outputFile.Directory is { Exists: false })
			outputFile.Directory.Create();

		string path;
		if (outputFile.Name == "index.md")
			path = Path.ChangeExtension(outputFile.FullName, ".html");
		else
		{
			var dir = outputFile.Directory is null
				? null
				: Path.Join(outputFile.Directory.FullName, Path.GetFileNameWithoutExtension(outputFile.Name));

			if (dir is not null && !writeFileSystem.Directory.Exists(dir))
				_ = writeFileSystem.Directory.CreateDirectory(dir);

			path = dir is null ? Path.GetFileNameWithoutExtension(outputFile.Name) + ".html" : Path.Join(dir, "index.html");
		}

		var document = await markdown.ParseFullAsync(DocumentationSet.TryFindDocumentByRelativePath, ctx);

		if (collector is null)
		{
			// a page is megabytes next to a big sidebar: rendered into the file, it is never a string and a second copy as bytes
			var slice = await CreateLayout(markdown, document, ctx);
			await using var stream = writeFileSystem.FileStream.New(
				path,
				FileMode.Create,
				FileAccess.Write,
				FileShare.None,
				FileBufferSize
			);
			var pipe = PipeWriter.Create(stream, new StreamPipeWriterOptions(minimumBufferSize: PipeSegmentSize, leaveOpen: true));
			await slice.RenderAsync(pipe, cancellationToken: ctx);
			await pipe.CompleteAsync();
			return document;
		}

		var rendered = await RenderLayout(markdown, document, ctx);
		collector.Collect(markdown, document, rendered.Html);
		await writeFileSystem.File.WriteAllTextAsync(path, rendered.Html, ctx);

		return document;
	}
}

public record RenderResult
{
	public required string Html { get; init; }
}
