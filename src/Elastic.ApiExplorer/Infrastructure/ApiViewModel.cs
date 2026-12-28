// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.ApiExplorer.Model;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Site;
using Elastic.Documentation.Site.Components.Navigation.PageActions;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.Icons;
using Elastic.Documentation.Site.Navigation;
using Microsoft.AspNetCore.Html;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Infrastructure;

public record ApiLayoutViewModel : GlobalLayoutViewModel
{
	public required IReadOnlyList<HeadingItem> TocItems { get; init; }

	public required INavigationItem[] Breadcrumbs { get; init; }

	/// <summary>Assembler builds host Jump to API unless the site is air-gapped.</summary>
	public bool ShowJumpToPage => BuildType == BuildType.Assembler && !Features.AirGappedEnabled;

	public required string MarkdownUrl { get; init; }

	/// <summary>The Copy page menu, with the spec download when the page belongs to an API.</summary>
	public ApiPageActionsModel? PageActions { get; init; }

	/// <summary>The design-system rail's page actions. The assembler's docs bar already carries the spec download.</summary>
	public PageActionsModel? DesignSystemPageActions { get; init; }

	public string? ProductName { get; init; }

	public required ApiBetaBanner BetaBanner { get; init; }

	/// <summary>
	/// Preload hint for API links. Body already hx-boosts into <c>#main-container</c>,
	/// so the examples rail swaps with the article without a dedicated OOB provider.
	/// </summary>
	public string HxAttributes => $" preload=\"{Htmx.Preload}\"";
}

public abstract class ApiViewModel(ApiRenderContext context)
{
	public SidebarHtml NavigationHtml { get; } = context?.NavigationHtml ?? SidebarHtml.Empty;
	public StaticFileContentHashProvider StaticFileContentHashProvider { get; } = context?.StaticFileContentHashProvider
		?? throw new ArgumentNullException(nameof(context), "StaticFileContentHashProvider cannot be null");
	public INavigationItem CurrentNavigationItem { get; } = context?.CurrentNavigation
		?? throw new ArgumentNullException(nameof(context), "CurrentNavigation cannot be null");
	public IMarkdownStringRenderer MarkdownRenderer { get; } = context?.MarkdownRenderer
		?? throw new ArgumentNullException(nameof(context), "MarkdownRenderer cannot be null");
	public ISiteRenderSettings Settings { get; } = context?.Settings
		?? throw new ArgumentNullException(nameof(context), "Settings cannot be null");
	public OpenApiDocument Document { get; } = context?.Model
		?? throw new ArgumentNullException(nameof(context), "OpenApiDocument cannot be null");

	/// <summary>Current API render context (OpenAPI model, nav, optional logging).</summary>
	protected ApiRenderContext RenderContext { get; } = context ?? throw new ArgumentNullException(nameof(context));

	public HtmlString RenderMarkdown(string? markdown) => ApiMarkdown.Render(RenderContext, markdown);

	public IReadOnlyList<HeadingItem> TocItems => field ??= GetTocItems();

	/// <summary>The version switcher items, each pointed at this page when its version renders it.</summary>
	private IReadOnlyList<ApiVersionSwitcherItem> PageVersions =>
		field ??= ApiVersionSwitcher.ForPage(RenderContext.VersionSwitcherItems, CurrentNavigationItem.Url);

	/// <summary>The line under the title of an older or unreleased version, or null on the newest major.</summary>
	public ApiVersionNotice? VersionNotice => ApiVersionNotices.For(
		RenderContext.PageType,
		RenderContext.Moniker,
		RenderContext.DefaultMoniker,
		PageVersions
	) switch
	{
		OlderMajorNotice older => older with { Release = RenderContext.Release },
		var notice => notice
	};

	/// <summary>True when the page shows the quiet older-major label and link as badges, so the notice under the title keeps only the warning.</summary>
	public virtual bool VersionNoticeInBadges => false;

	protected virtual IReadOnlyList<HeadingItem> GetTocItems() => [];

	/// <summary>When set, drives <see cref="GlobalLayoutViewModel.Title"/> for this page (e.g. intro/outro markdown). Does not affect <see cref="GlobalLayoutViewModel.HeaderTitle"/> which stays as the API product name.</summary>
	protected virtual string? LayoutPageTitle => null;

	protected virtual string SeoDocumentTitle =>
		ApiPageTitle.Format(
			LayoutPageTitle,
			RenderContext.Product?.DisplayName,
			Document.Info?.Title,
			ApiPageTitle.ReleasedVersionLabel(RenderContext.VersionSwitcherItems)
		);

	/// <summary>Current page name for the structured breadcrumb. Defaults to <see cref="LayoutPageTitle"/>.</summary>
	protected virtual string? BreadcrumbCurrentTitle => LayoutPageTitle;

	/// <summary>Raw markdown used for the meta description. Excerpted before it reaches the layout.</summary>
	protected virtual string? LayoutPageDescription => null;

	/// <summary>Plain text for the meta description when <see cref="LayoutPageDescription"/> gives none; see <see cref="ApiFallbackDescription"/>.</summary>
	protected virtual string? FallbackPageDescription => null;

	private string? GetGitHubDocsUrl()
	{
		var repo = Settings.Git.RepositoryName;
		var branch = Settings.Git.Branch;
		if (string.IsNullOrEmpty(repo) || repo == "unavailable" || string.IsNullOrEmpty(branch) || branch == "unavailable")
			return null;
		return $"https://github.com/elastic/{repo}/tree/{branch}/docs";
	}

	public ApiLayoutViewModel CreateGlobalLayoutModel()
	{
		var docTitle = Document.Info?.Title ?? "API Documentation";
		var catalogUrl = ApiUrlBuilder.ApiRoot(Settings.UrlPathPrefix);

		var specRootUrl = CurrentNavigationItem.NavigationRoot.Url;
		var onCatalog = SameUrl(specRootUrl, catalogUrl) || SameUrl(CurrentNavigationItem.Url, catalogUrl);
		var docsUrl = string.IsNullOrEmpty(Settings.UrlPathPrefix) ? "/" : Settings.UrlPathPrefix;
		var specCrumbName = SpecCrumbName(docTitle);
		var breadcrumbs = ApiBreadcrumbs.Build(CurrentNavigationItem, docsUrl, catalogUrl, specCrumbName, onCatalog: onCatalog);
		var apiContext = onCatalog ? null : BuildApiContext(docTitle, catalogUrl, specRootUrl);
		var markdownUrl = ApiOutputPaths.MarkdownUrl(CurrentNavigationItem.Url);

		return new()
		{
			DocSetName = "Api Explorer",
			Description = ApiSeoDescription.Excerpt(LayoutPageDescription) ?? FallbackPageDescription ?? "",
			Title = SeoDocumentTitle,
			CurrentNavigationItem = CurrentNavigationItem,
			Previous = null,
			Next = null,
			NavigationHtml = NavigationHtml,
			NavigationActiveUrl = CurrentNavigationItem.Url,
			UrlPathPrefix = Settings.UrlPathPrefix,
			AllowIndexing = Settings.AllowIndexing,
			Robots = ApiPageTypes.Robots(RenderContext.PageType, Settings.AllowIndexing, CurrentNavigationItem.ExcludeFromIndexing),
			CanonicalBaseUrl = Settings.CanonicalBaseUrl,
			CanonicalUrl = CanonicalUrlOverride(),
			GoogleTagManager = Settings.GoogleTagManager,
			Optimizely = Settings.Optimizely,
			Features = Settings.Features,
			// With the new design an API page is wide, header included; the catalog is a single column and keeps its width.
			FullWidth = Settings.Features.NavigationPreviewEnabled && !onCatalog,
			StaticFileContentHashProvider = StaticFileContentHashProvider,
			BuildType = Settings.BuildType,
			EnvironmentName = Settings.EnvironmentName,
			PublicBaseUrl = Settings.PublicBaseUrl,
			PageFeedbackSurface = "api",
			TocItems = TocItems,
			Breadcrumbs = breadcrumbs,
			StructuredBreadcrumbsJson = BreadcrumbJson.Serialize(
				breadcrumbs,
				BreadcrumbCurrentTitle ?? ApiBreadcrumbs.CurrentPageName(CurrentNavigationItem, specCrumbName),
				Settings.CanonicalBaseUrl
			),
			ProductName = RenderContext.Product?.DisplayName,
			BetaBanner = ApiBetaBanner.For(Settings.CanonicalBaseUrl, CurrentNavigationItem.Url),
			SiteTopNav = RenderContext.SiteTopNav,
			ApiCatalogUrl = catalogUrl,
			ShowSecondaryNav = false,
			ApiContext = apiContext,
			MarkdownUrl = markdownUrl,
			PageActions = new ApiPageActionsModel(markdownUrl, apiContext?.Spec),
			DesignSystemPageActions = BuildDesignSystemPageActions(markdownUrl, apiContext?.Spec),
			// Header properties for isolated mode
			HeaderTitle = docTitle,
			HeaderVersion = Document.Info?.Version ?? "1.0",
			GitBranch = Settings.Git.Branch != "unavailable" ? Settings.Git.Branch : null,
			GitCommitShort = Settings.Git.Ref is { Length: >= 7 } r && r != "unavailable" ? r[..7] : null,
			GitRepository = Settings.Git.RepositoryName != "unavailable" ? Settings.Git.RepositoryName : null,
			GitHubDocsUrl = GetGitHubDocsUrl(),
			GitHubRef = Settings.Git.GitHubRef
		};
	}

	/// <summary>Set only for a page that names another page as canonical; every other page keeps the layout's default.</summary>
	private string? CanonicalUrlOverride() =>
		RenderContext.PageType == ApiPageType.NewestMajorCopy && Settings.CanonicalBaseUrl is not null
			? RenderContext.CanonicalUrl(CurrentNavigationItem.Url)
			: null;

	/// <summary>The API name followed by the selected version, when the API has more than one.</summary>
	private string SpecCrumbName(string docTitle)
	{
		var selected = RenderContext.VersionSwitcherItems.FirstOrDefault(static v => v.Selected);
		return selected?.ShortLabel is { Length: > 0 } version ? $"{docTitle} {version}" : docTitle;
	}

	private PageActionsModel BuildDesignSystemPageActions(string markdownUrl, ApiSpecDownload? spec)
	{
		var downloads = spec is not null && Settings.BuildType != BuildType.Assembler
			? new PageActionDownload[]
			{
				new("Download OpenAPI spec (JSON)", spec.JsonUrl),
				new("Download OpenAPI spec (YAML)", spec.YamlUrl)
			}
			: [];
		return new PageActionsModel { MarkdownUrl = markdownUrl, Downloads = downloads };
	}

	private ApiIdentity BuildApiContext(string docTitle, string catalogUrl, string specRootUrl)
	{
		var productId = RenderContext.Product?.Id ?? RenderContext.CurrentApiKey;
		var productGroups = ApiHubSwitcher.Build(RenderContext.CatalogEntries, RenderContext.CurrentApiKey);
		// Same text as the menu row, so the trigger and the menu name the API alike.
		var title = productGroups.SelectMany(static g => g.Products).FirstOrDefault(static p => p.Selected)?.Label
			?? RenderContext.Product?.DisplayName
			?? docTitle;
		return new ApiIdentity(
			title,
			ProductIcons.Get(productId) ?? ProductIcons.Get(RenderContext.CurrentApiKey),
			productGroups,
			catalogUrl,
			[.. PageVersions.Select(static v => new NavigationSelectOption(v.Label, v.Url, v.Selected, v.ShortLabel))],
			new ApiSpecDownload(ApiOutputPaths.JsonUrl(specRootUrl), ApiOutputPaths.YamlUrl(specRootUrl))
		);
	}

	private static bool SameUrl(string? left, string? right)
	{
		if (left is null || right is null)
			return false;
		return string.Equals(left.TrimEnd('/'), right.TrimEnd('/'), StringComparison.Ordinal);
	}
}
