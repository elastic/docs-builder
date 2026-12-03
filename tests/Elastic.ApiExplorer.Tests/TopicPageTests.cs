// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Structural;
using Elastic.ApiExplorer.Topics;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Products;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.OpenApi;
using Nullean.Snapshots;
using Nullean.Snapshots.Html;

namespace Elastic.ApiExplorer.Tests;

public partial class TopicPageTests
{
	private static readonly string KibanaOverview = Path.Combine(
		Paths.WorkingDirectoryRoot.FullName,
		"tests",
		"Elastic.ApiExplorer.Tests",
		"TestData",
		"kibana-api-overview.md"
	);

	[Test]
	public async Task ParseXTopics_TopicsInSpec_ReturnsTitledTopicsInSpecOrder()
	{
		var document = await TestSpecs.LoadValidSpecAsync(Spec([
			"""{ "title": "Rate limiting", "content": "Calls are limited." }""",
			"""{ "content": "no title" }""",
			"""{ "title": "Principles", "content": "REST." }"""
		]));

		var topics = OpenApiExtensionReader.ParseXTopics(document);

		topics.Should().Equal(new ApiTopicPage("Rate limiting", "Calls are limited."), new ApiTopicPage("Principles", "REST."));
	}

	[Test]
	public async Task ParseXTopics_NoExtension_ReturnsEmpty()
	{
		var document = await TestSpecs.LoadValidSpecAsync(Spec(topics: null));

		OpenApiExtensionReader.ParseXTopics(document).Should().BeEmpty();
	}

	[Test]
	[Arguments("Kibana spaces", "topic-kibana-spaces")]
	[Arguments("Rate limiting", "topic-rate-limiting")]
	[Arguments("Principles", "topic-principles")]
	public void TopicMoniker_Title_MatchesBumpShSlug(string title, string expected) =>
		ApiUrlBuilder.TopicMoniker(title).Should().Be(expected);

	[Test]
	public void ValidateSlugForCollisions_TopicSlug_Throws()
	{
		var act = () => SimpleMarkdownNavigationItem.ValidateSlugForCollisions("topic", "kibana", "/docs/topic.md");

		act.Should().Throw<InvalidOperationException>();
	}

	[Test]
	public async Task CreateNavigation_XTopics_ListsTopicsAboveEndpoints()
	{
		var navigation = await Navigation(Spec([
			"""{ "title": "Principles", "content": "REST." }""",
			"""{ "title": "Rate limiting", "content": "Calls are limited." }"""
		]));

		var items = navigation.NavigationItems.ToList();
		ApiExplorerFixture
			.GuidePages(navigation)
			.Cast<TopicNavigationItem>()
			.Select(t => (t.NavigationTitle, t.Url))
			.Should()
			.Equal(("Rate limiting", "/api/cloud/topic/topic-rate-limiting"), ("Principles", "/api/cloud/topic/topic-principles"));
		items.FindIndex(item => item is OperationsNavigationItem).Should().BeGreaterThan(0, "Operations follows the topics");
	}

	[Test]
	public async Task CreateNavigation_XTopics_PinsAuthenticationAndRateLimitingThenSortsByTitle()
	{
		var navigation = await Navigation(Spec([
			"""{ "title": "Principles", "content": "REST." }""",
			"""{ "title": "Errors", "content": "Codes." }""",
			"""{ "title": "Rate limiting", "content": "Calls are limited." }""",
			"""{ "title": "authentication", "content": "Use an API key." }"""
		]));

		var titles = ApiExplorerFixture.GuidePages(navigation).Select(item => item.NavigationTitle);

		titles.Should().Equal("Authentication", "Rate limiting", "Errors", "Principles");
	}

	[Test]
	public async Task CreateNavigation_Children_KeepDeclaredOrder()
	{
		var folder = Path.Combine(Paths.WorkingDirectoryRoot.FullName, "api", "cloud");
		var navigation = await Navigation(Spec(topics: null), [Path.Combine(folder, "z-first.md"), Path.Combine(folder, "a-second.md")]);

		var topics = ApiExplorerFixture.GuidePages(navigation);

		topics.Cast<SimpleMarkdownNavigationItem>().Select(child => child.Slug).Should().Equal("z-first", "a-second");
	}

	[Test]
	public async Task CreateNavigation_ChildrenAndTopics_ListsAuthenticationAndRateLimitingFirst()
	{
		var navigation = await NavigationWithChild(
			Spec([
				"""{ "title": "Principles", "content": "REST." }""",
				"""{ "title": "Rate limiting", "content": "Calls are limited." }""",
				"""{ "title": "Authentication", "content": "Use an API key." }"""
			]),
			"overview.md",
			"# Overview\n\nHow the API works.\n"
		);

		var topics = ApiExplorerFixture.GuidePages(navigation);

		topics.Select(item => item.NavigationTitle).Should().Equal("Authentication", "Rate limiting", "Overview", "Principles");
	}

	[Test]
	[Arguments("overview.md", "# Guide\n\nHow it works.\n", 1)]
	[Arguments("spaces.md", "# Guide\n\nHow it works.\n", 0)]
	[Arguments("overview.md", "---\nnavigation_title: Getting started\n---\n\n# Guide\n", 0)]
	public async Task CreateNavigation_ChildTitledOverview_WarnsThatItRepeatsTheOverviewRow(string fileName, string markdown, int warnings)
	{
		var collector = new DiagnosticsCollector([]);

		_ = await NavigationWithChild(Spec(topics: null), fileName, markdown, TestHelpers.CreateBuildContext(collector));

		collector.Warnings.Should().Be(warnings);
	}

	[Test]
	public async Task CreateNavigation_XTopicsNoChildCovers_HintsOnceOnTheDocsetListingEachBuiltPage()
	{
		var collector = new RecordingDiagnosticsCollector();
		var context = TestHelpers.CreateBuildContext(collector);

		_ = await NavigationWithChild(
			Spec([
				"""{ "title": "Kibana spaces", "content": "Spaces." }""",
				"""{ "title": "Principles", "content": "REST." }""",
				"""{ "title": "Rate limiting", "content": "Limits." }""",
				"""{ "title": "Rate Limiting", "content": "Same page." }"""
			]),
			"spaces.md",
			"# Kibana spaces\n\nSpaces.\n",
			context
		);

		var hint = XTopicsHints(collector).Should().ContainSingle().Which;
		hint.Severity.Should().Be(Severity.Hint);
		hint.File.Should().Be(context.ConfigurationPath.FullName);
		hint
			.Message
			.Should()
			.Be(
				"API 'cloud' builds pages from the deprecated x-topics extension: 'Principles', 'Rate limiting'. Write each one as a children: page under api/<key>/ whose first heading matches the topic title, and redirect its topic URL in elastic/docs-infra."
			);
	}

	[Test]
	public async Task CreateNavigation_EveryXTopicCovered_DoesNotHint()
	{
		var collector = new RecordingDiagnosticsCollector();

		_ = await NavigationWithChild(
			Spec(["""{ "title": "Kibana spaces", "content": "Spaces." }"""]),
			"spaces.md",
			"# Kibana spaces\n\nSpaces.\n",
			TestHelpers.CreateBuildContext(collector)
		);

		XTopicsHints(collector).Should().BeEmpty();
	}

	[Test]
	public async Task CreateNavigation_MirrorOfTheDefaultMajor_DoesNotHintAgain()
	{
		var collector = new RecordingDiagnosticsCollector();
		var document = await TestSpecs.LoadValidSpecAsync(Spec(["""{ "title": "Principles", "content": "REST." }"""]));

		_ = CreateGenerator(TestHelpers.CreateBuildContext(collector)).CreateNavigation("cloud/v9", document, isMirror: true);

		XTopicsHints(collector).Should().BeEmpty();
	}

	[Test]
	public async Task CreateNavigation_ChildTitledRateLimiting_StandsForThePinnedTopicWhateverItsNavigationTitle()
	{
		var navigation = await NavigationWithChild(
			Spec(["""{ "title": "Authentication", "content": "Use an API key." }"""]),
			"limits.md",
			"# Rate limiting\n\nCalls are limited.\n"
		);

		var topics = ApiExplorerFixture.GuidePages(navigation);

		topics.Select(item => item.NavigationTitle).Should().Equal("Authentication", "Limits");
		topics.OfType<SimpleMarkdownNavigationItem>().Single().PinnedTitle.Should().Be("Rate limiting");
	}

	[Test]
	public async Task CreateNavigation_ChildrenAndSchemes_ListsTheGeneratedAuthenticationPageFirst()
	{
		var navigation = await Navigation(Spec(topics: null, withSchemes: true), [KibanaOverview]);

		var topics = ApiExplorerFixture.GuidePages(navigation);

		topics.Select(item => item.GetType().Name).Should().Equal(nameof(StructuralNavigationItem), nameof(SimpleMarkdownNavigationItem));
	}

	[Test]
	public async Task CreateNavigation_SchemesWithoutTopics_ListsTheGeneratedAuthenticationPage()
	{
		var navigation = await Navigation(Spec(topics: null, withSchemes: true));

		var topics = ApiExplorerFixture.GuidePages(navigation);
		var authentication = topics.Should().ContainSingle().Which.Should().BeOfType<StructuralNavigationItem>().Subject;
		authentication.Hidden.Should().BeFalse();
		navigation.AuthenticationUrl.Should().Be("/api/cloud/authentication");
	}

	[Test]
	public async Task CreateNavigation_ChildTitledAuthentication_ShowsTheSectionsAndTakesTheBadgeLink()
	{
		var navigation = await NavigationWithChild(
			Spec(topics: null, withSchemes: true),
			"auth-intro.md",
			"# Authentication\n\nUse an API key.\n"
		);

		var all = ApiExplorerFixture.Walk(navigation).ToList();
		var child = all.OfType<SimpleMarkdownNavigationItem>().Single();
		child.ShowsAuthentication.Should().BeTrue();
		navigation.AuthenticationUrl.Should().Be(child.Url);
		all.OfType<StructuralNavigationItem>().Single().Hidden.Should().BeTrue("the generated page stays only for old links");
	}

	[Test]
	public async Task RenderAsync_ChildTitledAuthentication_RendersTheSpecSectionsOnTheApiDescriptionPath()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		// A spec description can hold HTML such as <br>, which only the API description path keeps.
		var spec = Spec(topics: null, withSchemes: true).Replace(
			"\"in\": \"header\" }",
			"\"in\": \"header\", \"description\": \"Send the key.<br>Keep it secret.\" }",
			StringComparison.Ordinal
		);
		var folder = Directory.CreateDirectory(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", $"api-topics-{Guid.NewGuid():N}")
		);
		try
		{
			var childFile = Path.Combine(folder.FullName, "auth-intro.md");
			await File.WriteAllTextAsync(childFile, "# Authentication\n\nUse an API key.\n", ct);
			var context = TestHelpers.CreateBuildContext();
			var navigation = await Navigation(spec, [childFile], context);
			var child = ApiExplorerFixture.Walk(navigation).OfType<SimpleMarkdownNavigationItem>().Single();
			var renderContext = new ApiRenderContext(
				context,
				await TestSpecs.LoadValidSpecAsync(spec),
				new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(context))
			)
			{ NavigationHtml = string.Empty, CurrentNavigation = child, MarkdownRenderer = PathMarkingRenderer.Instance };

			var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
			await using (var stream = fs.FileStream.New("/out.html", FileMode.Create, FileAccess.Write))
				await child.RenderAsync(stream, renderContext, ct);

			fs.File.ReadAllText("/out.html").Should().MatchHtmlSnapshot(new HtmlSnapshotOptions().Select(".api-markdown-page"));
		}
		finally
		{
			folder.Delete(recursive: true);
		}
	}

	/// <summary>Marks which path rendered each piece of Markdown: the page's own docs parser or the API description parser.</summary>
	private sealed class PathMarkingRenderer : IMarkdownStringRenderer
	{
		public static PathMarkingRenderer Instance { get; } = new();

		public string Render(string markdown, IFileInfo? source) => $"<div class=\"docs-path\">{markdown}</div>";

		public string RenderApiDescription(string markdown, IFileInfo? source, ApiDescriptionOrigin? origin) =>
			$"<div class=\"api-path\">{markdown}</div>";
	}

	[Test]
	public async Task CreateNavigation_ChildrenAndAuthenticationTopic_ChildReplacesTopic()
	{
		var navigation = await NavigationWithChild(
			Spec(["""{ "title": "Authentication", "content": "Use an API key." }"""]),
			"auth-intro.md",
			"# Authentication\n\nUse an API key.\n"
		);

		var all = ApiExplorerFixture.Walk(navigation).ToList();
		all.OfType<StructuralNavigationItem>().Should().BeEmpty("the child page replaces the Authentication topic");
		all.OfType<SimpleMarkdownNavigationItem>().Single().Url.Should().Be("/api/cloud/auth-intro");
	}

	[Test]
	public async Task Generate_XTopics_WritesTopicPagesWithoutRedirects()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var outputRoot = Path.Join(Paths.WorkingDirectoryRoot.FullName, $"api-topics-{Guid.NewGuid():N}");
		var context = OpenApiGeneratorSpecDownloadTests.CreateGenerateContext(outputRoot);
		var document = await TestSpecs.LoadValidSpecAsync(
			Spec(
				[
					"""{ "title": "Rate limiting", "content": "Calls are limited." }""",
					"""{ "title": "Authentication", "content": "Use an API key." }"""
				],
				withSchemes: true
			)
		);
		using var versionIndexClient = new VersionIndexClient(
			OpenApiGeneratorSpecDownloadTests.BaseUri,
			OpenApiGeneratorSpecDownloadTests.MainOnlyHandler(),
			sleep: (_, _) => Task.CompletedTask
		);
		var generator = new OpenApiGenerator(
			NullLoggerFactory.Instance,
			context,
			PassthroughMarkdownRenderer.Instance,
			versionIndexClient,
			OpenApiGeneratorSpecDownloadTests.CreateSequentialReader(document)
		);

		await generator.Generate(ct);

		var files = context.WriteFileSystem.File;
		var root = Path.Join(outputRoot, "api", "elasticsearch");
		var topic = await files.ReadAllTextAsync(Path.Join(root, "topic", "topic-rate-limiting", "index.html"), ct);
		topic.Should().Contain("<h1>Rate limiting</h1>").And.Contain("Calls are limited.");
		// The title sits in the same header as on an operation page, which sets its size and the space above it.
		topic.Should().Contain("<header class=\"api-page-intro\">");
		var authentication = await files.ReadAllTextAsync(Path.Join(root, "authentication", "index.html"), ct);
		// The prose, then a section per alternative. The test renderer passes Markdown through, so the heading shows as written.
		authentication.Should().Contain("Use an API key.").And.Contain("## Api key [doc-authentication-api-key]");
		// The sections are open under the page's own title: no tabs and no collapsible Authentication heading.
		authentication.Should().NotContain("tabs-label").And.NotContain("api-param-section-toggle");
		// The sidebar opens with an Overview row and the guide pages, with no group label above them, then the Operations label.
		var landing = await files.ReadAllTextAsync(Path.Join(root, "index.html"), ct);
		landing.Should().NotContain(">Topics</span>").And.Contain("class=\"nav-group-label\">Operations</span>");
		OverviewRowRegex().IsMatch(landing).Should().BeTrue("the first sidebar row links to the product overview");
		// The API sidebar opts in to the tighter row spacing; Markdown sidebars keep theirs (LegacyHeadingRow_RendersTitleWithoutAnEmptyLink).
		landing.Should().Contain("<ul class=\"block px-4 nav-tree--overview-row\" id=\"nav-tree-");
		// Every folder stays collapsed there.
		CheckedToggleRegex().Matches(landing).Should().BeEmpty();
		// elastic/docs-infra redirects the bump.sh topic URL; the build writes no page there.
		files.Exists(Path.Join(root, "topic", "topic-authentication", "index.html")).Should().BeFalse();
	}

	[Test]
	public async Task CreateNavigation_TopicsWithTheSameUrl_KeepsTheFirst()
	{
		var navigation = await Navigation(Spec([
			"""{ "title": "Rate limiting", "content": "First." }""",
			"""{ "title": "Rate Limiting", "content": "Second." }""",
			"""{ "title": "Authentication", "content": "Use an API key." }""",
			"""{ "title": "authentication", "content": "Duplicate." }"""
		]));

		var all = ApiExplorerFixture.Walk(navigation).ToList();
		all.OfType<TopicNavigationItem>().Should().ContainSingle().Which.Model.Content.Should().Be("First.");
		all.OfType<StructuralNavigationItem>().Should().ContainSingle().Which.Model.Intro.Should().Be("Use an API key.");
	}

	[Test]
	public async Task CreateNavigation_NoTopicsOrChildren_ListsNoGuidePages()
	{
		var navigation = await Navigation(Spec(topics: null));

		ApiExplorerFixture.GuidePages(navigation).Should().BeEmpty();
	}

	[Test]
	public async Task CreateNavigation_ChildrenAndXTopics_ChildWithSameTitleReplacesTopic()
	{
		var navigation = await Navigation(Spec(["""{ "title": "Kibana spaces", "content": "Spaces." }"""]), [KibanaOverview]);

		var topics = ApiExplorerFixture.GuidePages(navigation);
		var child = topics.Should().ContainSingle().Which.Should().BeOfType<SimpleMarkdownNavigationItem>().Subject;
		child.Url.Should().Be("/api/cloud/kibana-api-overview");
		child.ReplacedTopicUrls.Should().Equal("/api/cloud/topic/topic-kibana-spaces");
		ApiExplorerFixture.Walk(navigation).OfType<TopicNavigationItem>().Should().BeEmpty();
	}

	[Test]
	public async Task CreateNavigation_ChildrenAndUnmatchedTopics_ListsAuthenticationThenChildrenThenTopics()
	{
		var navigation = await Navigation(
			Spec(["""{ "title": "Principles", "content": "REST." }""", """{ "title": "Authentication", "content": "Use an API key." }"""]),
			[KibanaOverview]
		);

		var topics = ApiExplorerFixture.GuidePages(navigation);

		topics
			.Select(item => (item.GetType().Name, item.Url))
			.Should()
			.Equal(
				(nameof(StructuralNavigationItem), "/api/cloud/authentication"),
				(nameof(SimpleMarkdownNavigationItem), "/api/cloud/kibana-api-overview"),
				(nameof(TopicNavigationItem), "/api/cloud/topic/topic-principles")
			);
	}

	[Test]
	public async Task CreateNavigation_ChildWithSameContentAsTopic_ReplacesTopic()
	{
		var navigation = await NavigationWithChild(
			Spec(["""{ "title": "Kibana spaces", "content": "Spaces organize your saved objects." }"""]),
			"spaces.md",
			"# Spaces\n\nSpaces organize\nyour saved objects.\n"
		);

		var all = ApiExplorerFixture.Walk(navigation).ToList();
		all.OfType<TopicNavigationItem>().Should().BeEmpty();
		all.OfType<SimpleMarkdownNavigationItem>().Should().ContainSingle();
	}

	[Test]
	public async Task CreateNavigation_AuthenticationTopicWithoutSchemes_ListsAuthenticationPage()
	{
		var navigation = await Navigation(Spec(["""{ "title": "Authentication", "content": "Use an API key." }"""]));

		var all = ApiExplorerFixture.Walk(navigation).ToList();
		all.OfType<TopicNavigationItem>().Should().BeEmpty();
		var authentication = all.OfType<StructuralNavigationItem>().Should().ContainSingle().Subject;
		authentication.Url.Should().Be("/api/cloud/authentication");
		authentication.Hidden.Should().BeFalse();
		authentication.Parent.Should().Be(navigation);
		authentication.Model.Intro.Should().Be("Use an API key.");
	}

	[Test]
	public async Task CreateNavigation_AuthenticationTopicWithSchemes_ReplacesGeneratedAuthenticationPage()
	{
		var navigation = await Navigation(Spec(["""{ "title": "Authentication", "content": "Use an API key." }"""], withSchemes: true));

		var pages = ApiExplorerFixture
			.Walk(navigation)
			.OfType<StructuralNavigationItem>()
			.Where(item => item.Model.Kind == ApiStructuralKind.Authentication)
			.ToList();
		pages.Should().ContainSingle().Which.Hidden.Should().BeFalse();
	}

	[Test]
	public async Task Overview_XTopics_KeepsTopicsOutOfTheEndpointIndex()
	{
		var context = TestHelpers.CreateBuildContext();
		var navigation = await Navigation(
			Spec(["""{ "title": "Principles", "content": "REST." }""", """{ "title": "Authentication", "content": "Use an API key." }"""]),
			context: context
		);

		var groups = ApiOverviewBuilder.WithoutGuidePages(
			ApiOverviewBuilder.Sections(ApiOverviewBuilder.Build(navigation, context.Catalog.VersioningSystems))
		);

		groups
			.SelectMany(group => group.Items)
			.Select(row => row.Url)
			.Should()
			.NotContain(url => url.Contains("/topic/") || url.EndsWith("/authentication"));
	}

	[Test]
	public async Task TopicPage_WritesCommonMarkWithTitleAndContent()
	{
		var context = TestHelpers.CreateBuildContext();
		var document = await TestSpecs.LoadValidSpecAsync(Spec(["""{ "title": "Rate limiting", "content": "Calls are limited." }"""]));
		var navigation = CreateGenerator(context).CreateNavigation("cloud", document);
		var topic = ApiExplorerFixture.Walk(navigation).OfType<TopicNavigationItem>().Single();

		var markdown = await topic.Model.RenderCommonMarkAsync(
			RenderContext(context, document, topic),
			null,
			TestContext.Current!.Execution.CancellationToken
		);

		markdown.Should().Be("# Rate limiting\n\nCalls are limited.\n\n".ReplaceLineEndings());
	}

	[Test]
	public async Task AuthenticationTopicPage_WritesIntroAboveSchemes()
	{
		var context = TestHelpers.CreateBuildContext();
		var document = await TestSpecs.LoadValidSpecAsync(
			Spec(["""{ "title": "Authentication", "content": "Use an API key." }"""], withSchemes: true)
		);
		var navigation = CreateGenerator(context).CreateNavigation("cloud", document);
		var authentication = ApiExplorerFixture.Walk(navigation).OfType<StructuralNavigationItem>().Single();

		var markdown = await authentication.Model.RenderCommonMarkAsync(
			RenderContext(context, document, authentication),
			null,
			TestContext.Current!.Execution.CancellationToken
		);

		markdown.Should().MatchInlineSnapshot(
			"""
			# Authentication

			Use an API key.

			## Api key

			```http
			Authorization: ApiKey <api-key>
			```
			"""
		);
	}

	[Test]
	public async Task AuthenticationTopicPage_NoSchemes_OmitsEmptyMessage()
	{
		var context = TestHelpers.CreateBuildContext();
		var document = await TestSpecs.LoadValidSpecAsync(Spec(["""{ "title": "Authentication", "content": "Use an API key." }"""]));
		var navigation = CreateGenerator(context).CreateNavigation("cloud", document);
		var authentication = ApiExplorerFixture.Walk(navigation).OfType<StructuralNavigationItem>().Single();

		var markdown = await authentication.Model.RenderCommonMarkAsync(
			RenderContext(context, document, authentication),
			null,
			TestContext.Current!.Execution.CancellationToken
		);

		markdown.Should().Be("# Authentication\n\nUse an API key.\n\n".ReplaceLineEndings());
	}

	private static IEnumerable<Diagnostic> XTopicsHints(RecordingDiagnosticsCollector collector) =>
		collector.Diagnostics.Where(static d => d.Message.Contains("x-topics", StringComparison.Ordinal));

	private static string Spec(string[]? topics, bool withSchemes = false)
	{
		var xTopics = topics is null ? "" : $"""  "x-topics": [{string.Join(",", topics)}],""";
		var components = withSchemes
			? """  "components": { "securitySchemes": { "apiKey": { "type": "apiKey", "name": "Authorization", "in": "header" } } },"""
			: "";
		return $$"""
			{
			  "openapi": "3.0.3",
			  "info": { "title": "Cloud", "version": "1.0" },
			{{xTopics}}
			{{components}}
			  "paths": {
			    "/a": { "get": { "operationId": "a1", "tags": ["deployments"], "responses": { "200": { "description": "ok" } } } }
			  },
			  "tags": [ { "name": "deployments" } ]
			}
			""";
	}

	private static async Task<LandingNavigationItem> Navigation(string spec, string[]? childFiles = null, BuildContext? context = null)
	{
		context ??= TestHelpers.CreateBuildContext();
		var document = await TestSpecs.LoadValidSpecAsync(spec);
		var apiConfig = childFiles is null
			? null
			: new ResolvedApiConfiguration
			{
				ProductKey = "cloud",
				Product = new Product { Id = "cloud", DisplayName = "Cloud" },
				SpecFileName = "cloud.json",
				Children = [.. childFiles.Select(file => new FileSystem().FileInfo.New(file))]
			};
		return CreateGenerator(context).CreateNavigation("cloud", document, apiConfig);
	}

	/// <summary>Builds the navigation with one child page written to disk; the child is only read while the navigation is built.</summary>
	private static async Task<LandingNavigationItem> NavigationWithChild(
		string spec,
		string fileName,
		string markdown,
		BuildContext? context = null
	)
	{
		// The build only reads files under the working directory root, so the child lives in the ignored .artifacts folder.
		var folder = Directory.CreateDirectory(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", $"api-topics-{Guid.NewGuid():N}")
		);
		try
		{
			var child = Path.Combine(folder.FullName, fileName);
			await File.WriteAllTextAsync(child, markdown, TestContext.Current!.Execution.CancellationToken);
			return await Navigation(spec, [child], context);
		}
		finally
		{
			folder.Delete(recursive: true);
		}
	}

	private static OpenApiGenerator CreateGenerator(BuildContext context) =>
		new(NullLoggerFactory.Instance, context, PassthroughMarkdownRenderer.Instance);

	private static ApiRenderContext RenderContext(BuildContext context, OpenApiDocument document, INavigationItem current) =>
		new(context, document, new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(context)))
		{
			NavigationHtml = string.Empty,
			CurrentNavigation = current,
			MarkdownRenderer = PassthroughMarkdownRenderer.Instance
		};

	[System.Text.RegularExpressions.GeneratedRegex("<input[^>]*\\bchecked\\b[^>]*>", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial System.Text.RegularExpressions.Regex CheckedToggleRegex();

	[System.Text.RegularExpressions.GeneratedRegex("<ul[^>]*id=\"nav-tree-[^\"]*\"[^>]*>\\s*<li[^>]*>\\s*<a href=\"/api/elasticsearch\"[^>]*>\\s*<span>Overview</span>", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial System.Text.RegularExpressions.Regex OverviewRowRegex();
}
