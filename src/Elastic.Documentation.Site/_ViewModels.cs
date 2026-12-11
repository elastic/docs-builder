// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.DocumentationSets;
using System;
using System.IO;
using System.Text.Json;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Navigation.Assembler;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.Navigation;

namespace Elastic.Documentation.Site;

public static class GlobalSections
{
	public const string Head = "head";
	public const string Footer = "footer";
}

/// <summary>Configuration injected into the frontend for build-type-specific behavior (OTEL, HTMX).</summary>
public record FrontendConfig(
	string BuildType,
	string ServiceName,
	bool TelemetryEnabled,
	string RootPath,
	string ApiBasePath,
	bool AirGapped = false,
	string? WafIntegrationUrl = null
);

/// <summary>Single breadcrumb item for the codex sub-header.</summary>
public record CodexBreadcrumb(string Title, string? Url);

/// <summary>JSON and YAML downloads for the whole OpenAPI spec of the current API.</summary>
public sealed record ApiSpecDownload(string JsonUrl, string YamlUrl);

/// <summary>One API product in the identity menu.</summary>
public sealed record ApiIdentityProduct(string Label, string Url, bool Selected, string? IconSvg);

/// <summary>A labelled band of the product menu. <see cref="Title"/> is null for a group that needs no label.</summary>
public sealed record ApiIdentityProductGroup(string? Title, IReadOnlyList<ApiIdentityProduct> Products);

/// <summary>The identity of the current API: product, its logo, the other products, the versions and the spec downloads. Rendered as the sidebar selector.</summary>
public sealed record ApiIdentity(
	string Title,
	string? IconSvg,
	IReadOnlyList<ApiIdentityProductGroup> ProductGroups,
	string? HubUrl,
	IReadOnlyList<NavigationSelectOption> Versions,
	ApiSpecDownload Spec
);

public record GlobalLayoutViewModel
{
	public required string DocSetName { get; init; }
	public string Title { get; set; } = "Elastic Documentation";
	public required string Description { get; init; }

	/// <summary>JSON-LD <c>BreadcrumbList</c>. Emitted from the shared head when set.</summary>
	public string? StructuredBreadcrumbsJson { get; init; }

	public required INavigationItem CurrentNavigationItem { get; init; }
	public required INavigationItem? Previous { get; init; }
	public required INavigationItem? Next { get; init; }

	public required string NavigationHtml { get; init; }
	public required string? UrlPathPrefix { get; init; }
	public required Uri? CanonicalBaseUrl { get; init; }

	/// <summary>Breadcrumb trail for codex sub-header (Home / Group / Docset).</summary>
	public IReadOnlyList<CodexBreadcrumb>? CodexBreadcrumbs { get; init; }

	/// <summary>The site's top navigation for pages that sit outside the site's navigation tree, such as the generated API pages.</summary>
	public TopNavRenderModel? SiteTopNav { get; init; }

	/// <summary>
	/// The configured top navigation for assembler builds. Derived by walking the
	/// <see cref="CurrentNavigationItem"/> parent chain to find a
	/// <see cref="ISiteNavigationRoot"/>. Returns null for isolated/codex builds,
	/// and for assembler builds where the <c>navigation-preview</c> flag is off.
	/// </summary>
	public TopNavRenderModel? TopNav
	{
		get
		{
			if (SiteTopNav is not null)
				return SiteTopNav;
			for (var item = (INavigationItem?)CurrentNavigationItem; item is not null; item = item.Parent)
			{
				if (item is ISiteNavigationRoot siteRoot)
					return siteRoot.TopNav;
			}
			return null;
		}
	}

	/// <summary>
	/// True when the mobile pages drawer has something to show: a nav tree,
	/// or (with <c>navigation-preview</c>) section tabs or a version picker.
	/// </summary>
	public bool HasMobilePagesNavContent
	{
		get
		{
			if (!string.IsNullOrWhiteSpace(NavigationHtml))
				return true;
			if (!Features.NavigationPreviewEnabled)
				return false;
			var hasTopNavLinks = TopNav?.Items.OfType<TopNavLinkItem>().Any() == true;
			return hasTopNavLinks || ShowVersionDropdown;
		}
	}

	public string? VersionDropdownSerializedModel { get; init; }

	public string? CurrentVersion { get; init; }

	public string? AllVersionsUrl { get; init; }

	public bool ShowVersionDropdown { get; init; }

	/// <summary>False where the page brings its own bar in place of the shared secondary nav (API pages).</summary>
	public bool ShowSecondaryNav { get; init; } = true;

	/// <summary>
	/// Which API the reader is looking at: product, versions and spec downloads. Null on Docs
	/// pages and on the API catalog.
	/// </summary>
	public ApiIdentity? ApiContext { get; init; }

	/// <summary>API catalog URL used by the API header's home link.</summary>
	public string? ApiCatalogUrl { get; init; }

	/// <summary>
	/// When the current page is a hidden nav item (e.g. an individual detection rule page),
	/// the URL of its nearest visible ancestor. The client uses this to highlight the correct
	/// nav entry when the page has no rendered nav link of its own.
	/// </summary>
	public string? NavigationActiveUrl { get; init; }

	/// <summary>
	/// The docs-builder version that rendered this page, without the <c>+sha</c> suffix, on the landing page of an assembler build;
	/// otherwise <c>null</c>. A deploy monitor waits for it to show that the deploy is live and its cache cleared. Only the landing page
	/// carries it: a value in every page would change every page's bytes on each version, and the S3 sync would upload them all.
	/// </summary>
	public string? DeployedBuild =>
		BuildType == BuildType.Assembler && CurrentNavigationItem.Url.TrimEnd('/') == (UrlPathPrefix ?? string.Empty).TrimEnd('/')
			? BuildContext.Version.Split('+')[0]
			: null;

	// Header properties for isolated mode
	public string? HeaderTitle { get; init; }
	public string? HeaderVersion { get; init; }
	public string? GitBranch { get; init; }
	public string? GitCommitShort { get; init; }
	public string? GitRepository { get; init; }
	public string? GitHubDocsUrl { get; init; }
	/// <summary>Full ref from GitHub Actions (e.g. refs/pull/123/merge). Set when built in a pull request workflow.</summary>
	public string? GitHubRef { get; init; }
	/// <summary>The canonical URL. A page whose canonical is not itself, such as an API page that repeats another, sets it.</summary>
	public string? CanonicalUrl
	{
		get =>
			field ?? (CanonicalBaseUrl is not null ? new Uri(CanonicalBaseUrl, CurrentNavigationItem.Url).ToString().TrimEnd('/') : null);
		init;
	}

	/// <summary>The robots meta value. A page that is indexable only in part, such as an unreleased API page, sets it.</summary>
	public string Robots { get => field ?? (AllowIndexing ? "index, follow" : "noindex, nofollow"); init; }

	public required FeatureFlags Features { get; init; }
	// TODO move to @inject
	public required GoogleTagManagerConfiguration GoogleTagManager { get; init; }
	public required OptimizelyConfiguration Optimizely { get; init; }
	public required bool AllowIndexing { get; init; }
	public required StaticFileContentHashProvider StaticFileContentHashProvider { get; init; }

	public BuildType BuildType { get; init; } = BuildType.Isolated;

	/// <summary>Assembler environment name; null for isolated builds and production.</summary>
	public string? EnvironmentName { get; init; }

	/// <summary>The default favicon: the Elastic glyph, with a coloured label for every environment except production.</summary>
	public string FaviconStaticPath => Static(EnvironmentFavicon.FileName(BuildType, EnvironmentName));

	public string PageFeedbackSurface { get; init; } = "docs";

	/// <summary>Page feedback runs when its flag is on, the site is not air-gapped and the build type has the feedback API behind it.</summary>
	public bool ShowPageFeedback
	{
		get
		{
			var supportedBuildType = BuildType is BuildType.Assembler or BuildType.Codex;
#if DEBUG
			supportedBuildType |= BuildType is BuildType.Isolated;
#endif
			return Features.PageFeedbackEnabled && !Features.AirGappedEnabled && supportedBuildType;
		}
	}

	public bool RenderHamburgerIcon { get; init; } = true;

	/// <summary>Lays the page out at the full window width, up to the wide limit, instead of the width of the elastic.co header.</summary>
	public bool FullWidth { get; init; }

	/// <summary>Whether the git remote belongs to the <c>elastic</c> GitHub organization.</summary>
	public bool IsElasticOrg => GitRepository?.StartsWith("elastic/", StringComparison.OrdinalIgnoreCase) == true;

	/// <summary>White-label branding overrides. When non-null, all Elastic-specific chrome is suppressed.</summary>
	public Branding? Branding { get; init; }

	/// <summary>Static URL of the branding icon, if configured.</summary>
	public string? BrandingIconStaticPath => Branding?.Icon is { } icon ? Static(Path.GetFileName(icon)) : null;

	/// <summary>Static URL of the OG image, if configured.</summary>
	public string? BrandingOgImageStaticPath => Branding?.OgImage is { } og ? Static(Path.GetFileName(og)) : null;

	/// <summary>The origin this build is served from; null when unknown (isolated builds).</summary>
	public Uri? PublicBaseUrl { get; init; }

	/// <summary>
	/// The default social image. Self-hosted when the build knows its origin: the serving origin for assembler builds (the
	/// canonical origin is always production and would miss a preview's path prefix), the canonical origin for Codex. Otherwise
	/// the absolute elastic.co image, as social crawlers need an absolute URL.
	/// </summary>
	public string DefaultOgImageUrl
	{
		get
		{
			const string fallback = "https://www.elastic.co/static-res/images/social_media_default.png";
			var origin = BuildType == BuildType.Codex ? CanonicalBaseUrl : PublicBaseUrl;
			return EnvironmentFavicon.OgImageFileName(BuildType, EnvironmentName) is { } file && origin is not null
				? new Uri(origin, OgImagePath(file)).ToString()
				: fallback;
		}
	}

	// Codex publishes _static under its site prefix. Repository pages sit below it (/prefix/r/repo), but landing and group pages
	// have the site prefix itself as their path prefix, which Static() reads as no prefix at all.
	private string OgImagePath(string file) =>
		BuildType != BuildType.Codex ? Static(file) : StaticFileContentHashProvider.GetUrl(file, CodexSitePrefix());

	private string CodexSitePrefix()
	{
		var prefix = UrlPathPrefix?.TrimEnd('/') ?? string.Empty;
		var repositorySegment = prefix.IndexOf("/r/", StringComparison.Ordinal);
		return repositorySegment >= 0 ? prefix[..repositorySegment] : prefix;
	}

	/// <summary>Static URL of the browser favicon, if configured or auto-discovered.</summary>
	public string? BrandingFaviconStaticPath => Branding?.Favicon is { } f ? Static(Path.GetFileName(f)) : null;

	/// <summary>Static URL of the Apple touch icon, if configured or auto-discovered.</summary>
	public string? BrandingAppleTouchIconStaticPath => Branding?.AppleTouchIcon is { } a ? Static(Path.GetFileName(a)) : null;

	/// <summary>Root path for static assets. For codex builds, strips the /r/repoName segment from the URL path prefix.</summary>
	public string StaticPathPrefix => GetStaticPathPrefix();

	private static string ApiBasePath => SystemEnvironmentVariables.Instance.ApiPrefix;

	public FrontendConfig FrontendConfig => BuildType switch
	{
		BuildType.Assembler when Features.AirGappedEnabled =>
			new FrontendConfig("assembler", "docs-frontend", false, StaticPathPrefix, ApiBasePath, AirGapped: true),
		BuildType.Assembler =>
			new FrontendConfig(
				"assembler",
				"docs-frontend",
				true,
				StaticPathPrefix,
				ApiBasePath,
				WafIntegrationUrl: Features.WafIntegrationUrl
			),
		BuildType.Codex => new FrontendConfig("codex", "codex-frontend", true, StaticPathPrefix, ApiBasePath),
		_ => new FrontendConfig("isolated", "docs-frontend", false, StaticPathPrefix, ApiBasePath),
	};

	public string FrontendConfigJson => JsonSerializer.Serialize(FrontendConfig, FrontendConfigJsonContext.Default.FrontendConfig);

	public string Static(string path) => StaticFileContentHashProvider.GetUrl(path, StaticPathPrefix);

	private string GetStaticPathPrefix()
	{
		if (BuildType != BuildType.Codex)
			return UrlPathPrefix ?? string.Empty;
		// Extract site prefix from URL path (e.g., /internal-docs/r/repoName -> /internal-docs)
		if (UrlPathPrefix?.Contains("/r/", StringComparison.Ordinal) != true)
			return string.Empty;
		var rIndex = UrlPathPrefix.IndexOf("/r/", StringComparison.Ordinal);
		return rIndex > 0 ? UrlPathPrefix[..rIndex] : string.Empty;
	}

	public string Link(string path)
	{
		path = path.AsSpan().Trim('/').ToString();
		return $"{UrlPathPrefix}/{path}";
	}

	/// <summary>Link to the site root. For codex builds, returns the codex root (not the doc set root).</summary>
	public string SiteLink(string path)
	{
		path = path.AsSpan().Trim('/').ToString();
		return string.IsNullOrEmpty(StaticPathPrefix) ? $"/{path}" : $"{StaticPathPrefix}/{path}";
	}
}
