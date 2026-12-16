// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.Navigation.Assembler;
using Elastic.Documentation.Navigation.Tests.Isolation;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Site;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.Layout;
using Elastic.Documentation.Site.Navigation;
using RazorSlices;

namespace Elastic.Documentation.Navigation.Tests.Rendering;

public class SecondaryNavRenderingTests() : DocumentationSetNavigationTestBase()
{
	private const string ReferenceSectionId = "ref-section-id";

	private static readonly TopNavRenderModel TopNav = new([
		new TopNavLinkItem("Reference", "/docs/reference/", false, SectionId: ReferenceSectionId),
		new TopNavLinkItem("APIs", "https://www.elastic.co/docs/api/", true),
		new TopNavDropdownItem(
			"Products",
			[
				new TopNavGroup("Stack products", [new TopNavLinkItem("Elasticsearch", "/docs/products/elasticsearch/", false)]),
				new TopNavGroup(null, [new TopNavLinkItem("All products", "/docs/products/", false)])
			]
		)
	]);

	private static readonly TopNavRenderModel LinkOnlyTopNav = new([
		new TopNavLinkItem("Guides", "/docs/guides/", false),
		new TopNavLinkItem("Reference", "/docs/reference/", false, SectionId: ReferenceSectionId),
		new TopNavLinkItem("APIs", "https://www.elastic.co/docs/api/", true)
	]);

	[Test]
	public async Task WithoutConfigurationTheBuiltInLinksAreRendered()
	{
		var html = await Render(topNav: null, currentUrl: "/docs/");

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task ConfiguredTopNavRendersTheDesktopBar()
	{
		var html = await Render(TopNav, currentUrl: "/docs/");

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task TopNavLinksRenderInMobileDrawer()
	{
		var html = await RenderPagesNav(
			LinkOnlyTopNav,
			currentUrl: "/docs/reference/some-page",
			root: new MockSectionRoot(ReferenceSectionId)
		);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task MobileDrawerRendersVersionDropdown()
	{
		var html = await RenderPagesNav(topNav: null, currentUrl: "/docs/", showVersionDropdown: true);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task TopNavMobileDrawerIncludesDocsHome()
	{
		var html = await RenderPagesNav(LinkOnlyTopNav, currentUrl: "/docs/");

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task LinkOnlyTopNavRendersItsLinks()
	{
		var html = await Render(LinkOnlyTopNav, currentUrl: "/docs/");

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task VersionDropdownRendersOnTheRightOfTheTopBar()
	{
		var html = await Render(TopNav, currentUrl: "/docs/", showVersionDropdown: true);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task VersionDropdownRendersOnTheBuiltInBar()
	{
		var html = await Render(topNav: null, currentUrl: "/docs/", showVersionDropdown: true);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task VersionDropdownDoesNotRenderOnTheLegacyBar()
	{
		var html = await Render(TopNav, currentUrl: "/docs/", showVersionDropdown: true, navigationPreviewEnabled: false);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task ApiIdentityShowsTheApiAndItsVersionsInOneMenu()
	{
		var bar = new ApiIdentity(
			"Elasticsearch API",
			"<svg></svg>",
			[
				new ApiIdentityProductGroup(
					"Elastic Stack",
					[
						new ApiIdentityProduct("Elasticsearch API", "/docs/api/elasticsearch/", true, "<svg></svg>"),
						new ApiIdentityProduct("Kibana APIs", "/docs/api/kibana/", false, null)
					]
				),
				new ApiIdentityProductGroup(null, [new ApiIdentityProduct("Alpha API", "/docs/api/alpha/", false, null)])
			],
			"/docs/api/",
			[
				new NavigationSelectOption("main", "/docs/api/elasticsearch/", true),
				new NavigationSelectOption("v8", "/docs/api/elasticsearch/v8/", false)
			],
			new ApiSpecDownload("/docs/api/elasticsearch.json", "/docs/api/elasticsearch.yaml")
		);

		var html = await _ApiIdentity.Create(bar).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task ApiIdentityTriggerDropsTheLatestSuffixButTheMenuKeepsIt()
	{
		var bar = new ApiIdentity(
			"Alpha API",
			null,
			[],
			"/docs/api/",
			[
				new NavigationSelectOption("Next (unreleased)", "/a/next/", false, "Next"),
				new NavigationSelectOption("v9 (latest)", "/a/v9/", true, "v9"),
				new NavigationSelectOption("v8", "/a/v8/", false)
			],
			new ApiSpecDownload("/a.json", "/a.yaml")
		);

		var html = await _ApiIdentity.Create(bar).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task ApiIdentityWithOneVersionNamesItInTheTriggerAndOffersNoVersionMenu()
	{
		var bar = new ApiIdentity(
			"Alpha API",
			null,
			[new ApiIdentityProductGroup(null, [new ApiIdentityProduct("Alpha API", "/a/", true, null)])],
			"/docs/api/",
			[new NavigationSelectOption("v9 (latest)", "/a/", true, "v9")],
			new ApiSpecDownload("/a.json", "/a.yaml")
		);

		var html = await _ApiIdentity.Create(bar).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().Contain("<span class=\"api-identity-version-label\">v9</span>");
		html.Should().NotContain("api-version-switcher", "one version is not a choice");
	}

	[Test]
	public async Task ApiIdentityWithoutVersionsOrOtherApisIsPlainText()
	{
		var bar = new ApiIdentity("Alpha API", null, [], null, [], new ApiSpecDownload("/a.json", "/a.yaml"));

		var html = await _ApiIdentity.Create(bar).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task ApiIdentityWithVersionsOnlyListsTheVersions()
	{
		var bar = new ApiIdentity(
			"Alpha API",
			null,
			[],
			"/docs/api/",
			[new NavigationSelectOption("main", "/a/", true), new NavigationSelectOption("v8", "/a/v8/", false)],
			new ApiSpecDownload("/a.json", "/a.yaml")
		);

		var html = await _ApiIdentity.Create(bar).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body());
	}

	[Test]
	public async Task DocsBarsCarryNoApiChrome()
	{
		foreach (var navigationPreviewEnabled in new[] { false, true })
		{
			var html = await Render(TopNav, "/docs/", navigationPreviewEnabled: navigationPreviewEnabled);

			html.Should().NotContain("api-identity");
			html.Should().NotContain("api-hub-switcher");
		}
	}

	[Test]
	public async Task TheItemCoveringTheCurrentPageIsMarkedActive()
	{
		// Active state is determined by NavigationRoot.Id matching the tab's SectionId.
		var refRoot = new MockSectionRoot(ReferenceSectionId);
		var reference = await Render(TopNav, currentUrl: "/docs/reference/some-page", root: refRoot);
		var desktopTabs = reference.Split("<ul").Last();
		var referenceListItem = desktopTabs.Split("<li").First(li => li.Contains("Reference"));
		referenceListItem.Should().Contain("secondary-nav-item--active");
	}

	[Test]
	public async Task UnrelatedPagesLeaveEveryItemInactive()
	{
		var html = await Render(TopNav, currentUrl: "/docs/troubleshoot/");

		foreach (var listItem in html.Split("<li").Skip(1))
			listItem.Should().NotContain("secondary-nav-item--active");
	}

	private async Task<string> Render(
		TopNavRenderModel? topNav,
		string currentUrl,
		IRootNavigationItem<INavigationModel, INavigationItem>? root = null,
		bool showVersionDropdown = false,
		bool navigationPreviewEnabled = true
	)
	{
		var model = CreateModel(topNav, currentUrl, root, navigationPreviewEnabled);
		if (showVersionDropdown)
		{
			model = model with
			{
				ShowVersionDropdown = true,
				AllVersionsUrl = "/docs/versions/",
				CurrentVersion = "8.19",
				VersionDropdownSerializedModel = "[]"
			};
		}

		return await _SecondaryNav.Create(model).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);
	}

	private async Task<string> RenderPagesNav(
		TopNavRenderModel? topNav,
		string currentUrl,
		IRootNavigationItem<INavigationModel, INavigationItem>? root = null,
		bool showVersionDropdown = false,
		bool navigationPreviewEnabled = true
	)
	{
		var model = CreateModel(topNav, currentUrl, root, navigationPreviewEnabled) with
		{
			NavigationHtml = "<ul id=\"nav-tree-test\"></ul>",
			ShowVersionDropdown = showVersionDropdown,
			AllVersionsUrl = "/docs/versions/",
			CurrentVersion = "8.19",
			VersionDropdownSerializedModel = "[]"
		};

		return await _PagesNav.Create(model).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);
	}

	private GlobalLayoutViewModel CreateModel(
		TopNavRenderModel? topNav,
		string currentUrl,
		IRootNavigationItem<INavigationModel, INavigationItem>? root = null,
		bool navigationPreviewEnabled = true
	)
	{
		var fileSystem = new MockFileSystem();
		fileSystem.AddDirectory("/docs");
		var context = CreateContext(fileSystem);

		// TopNav is now derived from the parent chain. Wire a MockSiteNavigationRoot as the
		// immediate parent so GlobalLayoutViewModel.TopNav returns the expected value.
		var siteRoot = new MockSiteNavigationRoot(topNav);
		var currentNavItem = new StubNavigationItem(currentUrl, root) { Parent = siteRoot };

		var model = new GlobalLayoutViewModel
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
			Features = navigationPreviewEnabled
				? new FeatureFlags(new Dictionary<string, bool> { ["navigation-preview"] = true }, EmptyEnvironmentVariables.Instance)
				: new FeatureFlags([], EmptyEnvironmentVariables.Instance),
			GoogleTagManager = new GoogleTagManagerConfiguration(),
			Optimizely = new OptimizelyConfiguration(),
			StaticFileContentHashProvider = new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(context)),
		};

		return model;
	}

	/// <summary>The secondary nav only reads <see cref="INavigationItem.Url"/> off the current page.</summary>
	private sealed record StubNavigationItem(
		string Url,
		IRootNavigationItem<INavigationModel, INavigationItem>? Root = null
	) : INavigationItem
	{
		public string NavigationTitle => "stub";
		public IRootNavigationItem<INavigationModel, INavigationItem> NavigationRoot => Root ?? null!;
		public INodeNavigationItem<INavigationModel, INavigationItem>? Parent { get; set; }
		public bool Hidden => false;
		public int NavigationIndex { get; set; }
	}

	/// <summary>
	/// Stands in for <c>SiteNavigation</c> as the outermost parent so
	/// <see cref="GlobalLayoutViewModel.TopNav"/> resolves correctly.
	/// </summary>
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

	/// <summary>
	/// Minimal root stub — <c>_SecondaryNav.cshtml</c> reads <see cref="INavigationItem.NavigationRoot"/>
	/// and compares its Id against each tab's SectionId(s).
	/// </summary>
	private sealed class MockSectionRoot(string id) : IRootNavigationItem<INavigationModel, INavigationItem>
	{
		public string Id => id;
		public Uri Identifier => new($"section://{id}");
		public ILeafNavigationItem<INavigationModel> Index => null!;
		public IReadOnlyCollection<INavigationItem> NavigationItems => [];
		public string Url => $"/{id}/";
		public string NavigationTitle => id;
		public IRootNavigationItem<INavigationModel, INavigationItem> NavigationRoot => this;
		public INodeNavigationItem<INavigationModel, INavigationItem>? Parent { get; set; }
		public bool Hidden => false;
		public int NavigationIndex { get; set; }
		public bool IsUsingNavigationDropdown => false;
		public void SetNavigationItems(IReadOnlyCollection<INavigationItem> navigationItems) { }
	}
}
