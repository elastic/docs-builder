// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Navigation.Assembler;
using Elastic.Documentation.Navigation.Tests.Isolation;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Site;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Versions;
using Elastic.Markdown;
using RazorSlices;

namespace Elastic.Documentation.Navigation.Tests.Rendering;

public class LandingLayoutRenderingTests() : DocumentationSetNavigationTestBase()
{
	[Test]
	public async Task LandingPage_OmitsEmptyMobileHamburger()
	{
		var html = await RenderLanding(navigationPreviewEnabled: false);

		html.Should().Contain("Elastic Docs");
		html.Should().NotContain("pages-nav-hamburger");
		html.Should().NotContain("id=\"pages-nav\"");
	}

	[Test]
	public async Task LandingPage_WithNavigationPreview_RendersDesignSystemLanding()
	{
		var html = await RenderLanding(navigationPreviewEnabled: true);

		html.Should().Contain("class=\"landing home layout layout--bands\"");
		html.Should().Contain("class=\"docs-bar\"");
		html.Should().NotContain("<version-dropdown");
		html.Should().NotContain("secondary-nav-mobile-menu");
	}

	[Test]
	public async Task LandingPage_WithNavigationPreview_MarksTheSurfacesThePointerLights()
	{
		var html = await RenderLanding(navigationPreviewEnabled: true);

		var glowing = Regex.Matches(
			html,
			"<(?:a|article) class=\"([^\"]*)\"[^>]*data-glow",
			RegexOptions.None,
			RegexTimeouts.MatchTimeout
		).Select(m => m.Groups[1].Value);
		string
			.Join('\n', glowing)
			.Should()
			.MatchInlineSnapshot(
				"""
			home__slab
			home__row
			home__row
			home__row
			home__row
			home__row home__row--more
			home__row
			home__row
			home__row
			home__row
			home__reference
			home__reference
			home__reference
			home__reference
			home__row home__row--more
			home__promo
			home__promo
			"""
			);
	}

	[Test]
	public async Task LandingPage_WithoutNavigationPreview_HasNoGlowingSurfaces()
	{
		var html = await RenderLanding(navigationPreviewEnabled: false);

		html.Should().NotContain("data-glow");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LandingPage_LinksToTheFourProductHubs(bool navigationPreviewEnabled)
	{
		var html = await RenderLanding(navigationPreviewEnabled);

		html.Should().Contain("Docs by product");
		foreach (var hub in new[] { "elastic-stack", "elasticsearch", "kibana", "logstash" })
			html.Should().Contain($"href=\"/docs/products/{hub}\"");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LandingPage_LinksToReleaseNotesFromTheUpgradeLine(bool navigationPreviewEnabled)
	{
		var html = await RenderLanding(navigationPreviewEnabled);

		var start = html.IndexOf("Upgrading from an earlier version?", StringComparison.Ordinal);
		start.Should().BeGreaterThan(-1);
		var upgradeParagraph = html[start..html.IndexOf("</p>", start, StringComparison.Ordinal)];

		upgradeParagraph.Should().Contain("href=\"/docs/release-notes\"");
		html.Should().NotContain("View release notes");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LandingPage_LinksToTheExternalApiReference(bool navigationPreviewEnabled)
	{
		var html = await RenderLanding(navigationPreviewEnabled, airGapped: false);

		var link = ApiCardLink(html, navigationPreviewEnabled);
		link.Should().Contain("href=\"https://www.elastic.co/docs/api\"");
		link.Should().Contain("target=\"_blank\"").And.Contain("rel=\"noopener noreferrer\"");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LandingPage_WhenAirGapped_LinksToTheBundledApiReferenceInTheSameTab(bool navigationPreviewEnabled)
	{
		var html = await RenderLanding(navigationPreviewEnabled, airGapped: true);

		var link = ApiCardLink(html, navigationPreviewEnabled);
		link.Should().Contain("href=\"/docs/api");
		link.Should().NotContain("elastic.co").And.NotContain("target=").And.NotContain("rel=");
	}

	// The opening tag of the anchor that belongs to the "Elastic APIs" card in either landing layout
	private static string ApiCardLink(string html, bool navigationPreviewEnabled)
	{
		var pattern = navigationPreviewEnabled
			? "(<a [^>]*home__reference[^>]*>)(?:(?!</a>).)*?Elastic APIs"
			: "Elastic APIs.*?(<a [^>]*>)";
		var match = Regex.Match(html, pattern, RegexOptions.Singleline, RegexTimeouts.MatchTimeout);
		match.Success.Should().BeTrue("the landing page has an Elastic APIs card");
		return match.Groups[1].Value;
	}

	private async Task<string> RenderLanding(bool navigationPreviewEnabled, bool airGapped = false)
	{
		var flags = new Dictionary<string, bool>();
		if (navigationPreviewEnabled)
			flags["navigation-preview"] = true;
		if (airGapped)
			flags["air-gapped"] = true;

		var fileSystem = new MockFileSystem();
		fileSystem.AddDirectory("/docs");
		var context = CreateContext(fileSystem);
		var siteRoot = new MockSiteNavigationRoot(new TopNavRenderModel([new TopNavLinkItem("Reference", "/docs/reference/", false)]));
		var currentNavItem = new StubNavigationItem("/docs/") { Parent = siteRoot };

		var model = new MarkdownLayoutViewModel
		{
			DocSetName = "test",
			Description = "",
			CurrentNavigationItem = currentNavItem,
			Previous = null,
			Next = null,
			NavigationHtml = "",
			UrlPathPrefix = "/docs",
			CanonicalBaseUrl = null,
			AllowIndexing = false,
			Features = new FeatureFlags(flags, EmptyEnvironmentVariables.Instance),
			GoogleTagManager = new GoogleTagManagerConfiguration(),
			Optimizely = new OptimizelyConfiguration(),
			StaticFileContentHashProvider = new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(context)),
			BuildType = BuildType.Assembler,
			ShowVersionDropdown = true,
			AllVersionsUrl = "/docs/release-versioning/all-versions",
			CurrentVersion = "9.5.3",
			VersionDropdownSerializedModel = "[]",
			GithubEditUrl = null,
			MarkdownUrl = "/docs/index.md",
			HideEditThisPage = true,
			ReportIssueUrl = null,
			Breadcrumbs = [],
			PageTocItems = [],
			Layout = MarkdownPageLayout.LandingPage,
			VersioningSystem = new VersioningSystem
			{
				Id = VersioningSystemId.Stack,
				Base = new SemVersion(9, 0, 0),
				Current = new SemVersion(9, 5, 3)
			},
			Cta = Cta.Default
		};

		return await _Layout.Create(model).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);
	}

	private sealed record StubNavigationItem(string Url) : INavigationItem
	{
		public string NavigationTitle => "stub";
		public IRootNavigationItem<INavigationModel, INavigationItem> NavigationRoot => null!;
		public INodeNavigationItem<INavigationModel, INavigationItem>? Parent { get; set; }
		public bool Hidden => false;
		public int NavigationIndex { get; set; }
	}

	private sealed class MockSiteNavigationRoot(
		TopNavRenderModel? topNav
	) : INodeNavigationItem<INavigationModel, INavigationItem>, ISiteNavigationRoot
	{
		public TopNavRenderModel? TopNav { get; } = topNav;
		public string Id => "mock-site";
		public string Url => "/";
		public string NavigationTitle => "Mock Site";
		public IRootNavigationItem<INavigationModel, INavigationItem> NavigationRoot => null!;
		public INodeNavigationItem<INavigationModel, INavigationItem>? Parent { get; set; }
		public bool Hidden => false;
		public int NavigationIndex { get; set; }
		public ILeafNavigationItem<INavigationModel> Index => null!;
		public IReadOnlyCollection<INavigationItem> NavigationItems => [];
	}
}
