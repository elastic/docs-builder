// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.ApiExplorer;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Operations;
using Elastic.ApiExplorer.Supplemental;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.Navigation;
using Microsoft.OpenApi;
using Nullean.Snapshots.Html;

namespace Elastic.ApiExplorer.Tests.Landing;

public class TagMetadataTests
{
	[Test]
	public async Task ApiTag_WithXDisplayName_UsesDisplayNameForNavigation()
	{
		// Arrange - minimal OpenAPI spec with x-displayName and multiple tags to trigger TagNavigationItem creation
		var openApiJson = new MinimalSpec(
			[new("/test-tasks", "test-tasks-operation", ["tasks"]), new("/test-transform", "test-transform-operation", ["transform"])],
			[new("tasks", DisplayName: "Task management"), new("transform", DisplayName: "Transform")]
		).ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("test", openApiDocument);

		// Assert
		navigation.Should().NotBeNull();

		// Navigate to the tag navigation item
		var tagNavItem = FindTagNavigationItem(navigation, "tasks");
		tagNavItem.Should().NotBeNull();

		// The NavigationTitle should use the display name
		tagNavItem.NavigationTitle.Should().Be("Task management");

		// The Id should be stable and based on the canonical tag name (ShortId creates a hash)
		tagNavItem.Id.Should().NotBeNull();

		// Verify the underlying tag model has the correct canonical name and display name
		tagNavItem.Index.Model.Should().BeOfType<ApiTag>();
		var apiTag = tagNavItem.Index.Model;
		apiTag.Name.Should().Be("tasks"); // canonical name
		apiTag.DisplayName.Should().Be("Task management"); // display name
	}

	[Test]
	public async Task ApiTag_WithoutXDisplayName_FallsBackToCanonicalName()
	{
		// Arrange - spec without x-displayName, multiple tags to trigger TagNavigationItem creation
		var openApiJson = new MinimalSpec(
			[new("/test-transform", "test-transform-operation", ["transform"]), new("/test-search", "test-search-operation", ["search"])],
			[new("transform"), new("search")]
		).ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("test", openApiDocument);

		// Assert
		var tagNavItem = FindTagNavigationItem(navigation, "transform");
		tagNavItem.Should().NotBeNull();

		// Should fallback to the canonical name, capitalized, when no x-displayName
		tagNavItem.NavigationTitle.Should().Be("Transform");
	}

	[Test]
	public async Task ParseTagMetadata_WithoutXDisplayName_CapitalizesPlainWordsAndKeepsCodeLikeNames()
	{
		var openApiJson = new MinimalSpec(
			[],
			[
				new("elasticsearch projects"),
				new("capabilities"),
				new("BillingCostsAnalysis"),
				new("ml_anomaly"),
				new("v2 search"),
				new("search v2"),
				new("search APIs"),
				new("tasks", DisplayName: "Task management")
			]
		).ToJson();

		var (_, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		var tags = OpenApiExtensionReader.ParseTagMetadata(openApiDocument);

		tags["elasticsearch projects"].DisplayName.Should().Be("Elasticsearch projects");
		tags["capabilities"].DisplayName.Should().Be("Capabilities");
		tags["BillingCostsAnalysis"].DisplayName.Should().Be("BillingCostsAnalysis");
		tags["ml_anomaly"].DisplayName.Should().Be("ml_anomaly");
		tags["v2 search"].DisplayName.Should().Be("v2 search");
		// Only the first word decides: later digits or capitals do not block capitalization
		tags["search v2"].DisplayName.Should().Be("Search v2");
		tags["search APIs"].DisplayName.Should().Be("Search APIs");
		tags["tasks"].DisplayName.Should().Be("Task management");
	}

	[Test]
	public async Task ApiTag_WithMultipleTagsAndDisplayNames_ParsesCorrectly()
	{
		// Arrange - multiple tags with different display name scenarios
		var openApiJson = new MinimalSpec(
			[
				new("/tasks", "get-tasks", ["tasks"]),
				new("/transform", "get-transform", ["transform"]),
				new("/usage", "get-usage", ["xpack"])
			],
			[new("tasks", DisplayName: "Task management"), new("transform", DisplayName: "Transform"), new("xpack", DisplayName: "Usage")]
		).ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("test", openApiDocument);

		// Assert - test real examples from the plan
		var tasksTag = FindTagNavigationItem(navigation, "tasks");
		tasksTag.Should().NotBeNull();
		tasksTag.NavigationTitle.Should().Be("Task management");

		var transformTag = FindTagNavigationItem(navigation, "transform");
		transformTag.Should().NotBeNull();
		transformTag.NavigationTitle.Should().Be("Transform");

		var xpackTag = FindTagNavigationItem(navigation, "xpack");
		xpackTag.Should().NotBeNull();
		xpackTag.NavigationTitle.Should().Be("Usage");
	}

	[Test]
	public async Task ApiTag_StableNavigationIds_UsesCanonicalTagName()
	{
		// Arrange - tag where display name differs significantly from canonical name, multiple tags for TagNavigationItem creation
		var openApiJson = new MinimalSpec(
			[new("/test-ml", "test-ml-operation", ["ml_anomaly"]), new("/test-other", "test-other-operation", ["other"])],
			[new("ml_anomaly", DisplayName: "Machine Learning Anomaly Detection APIs"), new("other", DisplayName: "Other APIs")]
		).ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("test", openApiDocument);

		// Assert
		var tagNavItem = FindTagNavigationItem(navigation, "ml_anomaly");
		tagNavItem.Should().NotBeNull();

		// Display name is user-friendly
		tagNavItem.NavigationTitle.Should().Be("Machine Learning Anomaly Detection APIs");

		// But ID should be based on canonical name for URL stability
		// ShortId.Create uses the canonical name as input, so verify the pattern
		tagNavItem.Id.Should().NotBeNull();
		tagNavItem.Id.Should().NotBe("Machine Learning Anomaly Detection APIs"); // Not the display name
	}

	/// <summary>Returns fixed headings so navigation tests cover plumbing; the heading parser has its own tests.</summary>
	private sealed class HeadingsRenderer(IReadOnlyList<HeadingItem> headings) : IMarkdownStringRenderer
	{
		public List<string> Markdown { get; } = [];

		public string Render(string markdown, IFileInfo? source) => string.Empty;

		public IReadOnlyList<HeadingItem> ReadApiDescriptionHeadings(string markdown, IFileInfo? source)
		{
			Markdown.Add(markdown);
			return headings;
		}
	}

	private static TagNavigationItem? FindTagNavigationItem(LandingNavigationItem navigation, string tagName)
	{
		// Navigate through the structure to find the tag
		// Structure can be: root -> classification -> tag or root -> Operations -> tag

		// Check direct children first
		foreach (var item in navigation.NavigationItems)
		{
			if (item is TagNavigationItem tagItem && IsTagForName(tagItem, tagName))
				return tagItem;

			// Check children of classification items and of the Operations group
			if (item is ClassificationNavigationItem or OperationsNavigationItem)
			{
				foreach (var child in ((INodeNavigationItem<INavigationModel, INavigationItem>)item).NavigationItems)
				{
					if (child is TagNavigationItem nestedTagItem && IsTagForName(nestedTagItem, tagName))
						return nestedTagItem;
				}
			}
		}

		return null;
	}

	private static bool IsTagForName(TagNavigationItem tagItem, string expectedTagName)
	{
		// Check if the underlying tag model has the expected canonical name
		// Access the ApiTag model through the Index property
		return tagItem.Index.Model is ApiTag tag && tag.Name == expectedTagName;
	}

	[Test]
	public async Task Tags_WithMixedDisplayNames_SortedAlphabeticallyByDisplayName()
	{
		// Arrange - spec with mixed x-displayName and canonical names
		var openApiJson = /*lang=json*/
			"""
		{
		  "openapi": "3.0.3",
		  "info": {
		    "title": "Test API",
		    "version": "1.0.0"
		  },
		  "paths": {
		    "/zebra": {
		      "get": {
		        "operationId": "zebra-op",
		        "tags": ["zebra"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    },
		    "/apple": {
		      "get": {
		        "operationId": "apple-op",
		        "tags": ["apple"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    },
		    "/charlie": {
		      "get": {
		        "operationId": "charlie-op",
		        "tags": ["charlie"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    }
		  },
		  "tags": [
		    {
		      "name": "zebra",
		      "x-displayName": "Animal Zoo"
		    },
		    {
		      "name": "apple",
		      "x-displayName": "Fruit Store"  
		    },
		    {
		      "name": "charlie"
		    }
		  ]
		}
		""";

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("test", openApiDocument);

		// Assert - should be sorted alphabetically by display name: "Animal Zoo", "Charlie", "Fruit Store"
		var tagItems = navigation.Tags().ToList();
		tagItems.Should().HaveCount(3);

		// Verify sorted order
		tagItems[0].NavigationTitle.Should().Be("Animal Zoo", "First tag should be 'Animal Zoo' (zebra with x-displayName)");
		tagItems[1].NavigationTitle.Should().Be("Charlie", "Second tag should be 'Charlie' (capitalized canonical name, no x-displayName)");
		tagItems[2].NavigationTitle.Should().Be("Fruit Store", "Third tag should be 'Fruit Store' (apple with x-displayName)");
	}

	[Test]
	public async Task Tags_CaseInsensitiveSorting_WorksCorrectly()
	{
		// Arrange - spec with case variations
		var openApiJson = /*lang=json*/
			"""
		{
		  "openapi": "3.0.3",
		  "info": {
		    "title": "Test API",
		    "version": "1.0.0"
		  },
		  "paths": {
		    "/bravo": {
		      "get": {
		        "operationId": "bravo-op",
		        "tags": ["bravo"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    },
		    "/alpha": {
		      "get": {
		        "operationId": "alpha-op",
		        "tags": ["alpha"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    }
		  },
		  "tags": [
		    {
		      "name": "bravo",
		      "x-displayName": "beta Service"
		    },
		    {
		      "name": "alpha", 
		      "x-displayName": "Alpha Service"
		    }
		  ]
		}
		""";

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("test", openApiDocument);

		// Assert - should be sorted case-insensitively: "Alpha Service", "beta Service"
		var tagItems = navigation.Tags().ToList();
		tagItems.Should().HaveCount(2);

		tagItems[0].NavigationTitle.Should().Be("Alpha Service", "Should sort case-insensitively");
		tagItems[1].NavigationTitle.Should().Be("beta Service", "Should sort case-insensitively");
	}

	[Test]
	public async Task Tags_OnlyCanonicalNames_SortedAlphabetically()
	{
		// Arrange - spec with no x-displayName values
		var openApiJson = /*lang=json*/
			"""
		{
		  "openapi": "3.0.3",
		  "info": {
		    "title": "Test API",
		    "version": "1.0.0"
		  },
		  "paths": {
		    "/zebra": {
		      "get": {
		        "operationId": "zebra-op",
		        "tags": ["zebra"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    },
		    "/alpha": {
		      "get": {
		        "operationId": "alpha-op",
		        "tags": ["alpha"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    },
		    "/mike": {
		      "get": {
		        "operationId": "mike-op",
		        "tags": ["mike"],
		        "responses": {"200": {"description": "Success"}}
		      }
		    }
		  },
		  "tags": [
		    {
		      "name": "zebra",
		      "description": "Zebra operations"
		    },
		    {
		      "name": "alpha",
		      "description": "Alpha operations"
		    },
		    {
		      "name": "mike",
		      "description": "Mike operations" 
		    }
		  ]
		}
		""";

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("test", openApiDocument);

		// Assert - should be sorted alphabetically by canonical name: "Alpha", "Mike", "Zebra"
		var tagItems = navigation.Tags().ToList();
		tagItems.Should().HaveCount(3);

		tagItems[0].NavigationTitle.Should().Be("Alpha", "Should sort by canonical name");
		tagItems[1].NavigationTitle.Should().Be("Mike", "Should sort by canonical name");
		tagItems[2].NavigationTitle.Should().Be("Zebra", "Should sort by canonical name");
	}

	[Test]
	public async Task Tags_WithinClassification_SortedCorrectly()
	{
		// Arrange - x-tagGroups (Redocly-style) drives classification; sort tags by display name within a group
		var openApiJson = new MinimalSpec(
			[
				new("/search", "search-op", ["search"]),
				new("/indices", "indices-op", ["indices"]),
				new("/watcher", "watcher-op", ["watcher"]),
				new("/tasks", "tasks-op", ["tasks"])
			],
			[
				new("search", DisplayName: "Search API"),
				new("indices", DisplayName: "Indices Management"),
				new("watcher", DisplayName: "Watcher API"),
				new("tasks", DisplayName: "Task management")
			]
		)
		{
			TagGroups =
			[
				new("Search & Document APIs", ["search"]),
				new("Cluster Management", ["indices"]),
				new("Information & Monitoring", ["watcher", "tasks"])
			],
			Title = "Elasticsearch Request & Response Specification"
		}.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		// Act
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);

		// Assert
		var classificationItems = navigation.NavigationItems.OfType<ClassificationNavigationItem>().ToList();
		classificationItems.Should().HaveCount(3, "Should have one nav group per x-tagGroups entry that has operations");

		var infoClassification = classificationItems.First(c => c.NavigationTitle == "Information & Monitoring");

		var tagItems = infoClassification.NavigationItems.OfType<TagNavigationItem>().ToList();
		tagItems.Should().HaveCount(2);

		tagItems[0].NavigationTitle.Should().Be("Task management", "Should sort by displayName");
		tagItems[1].NavigationTitle.Should().Be("Watcher API", "Should sort by displayName");
	}

	[Test]
	public async Task XTagGroups_Classification_Url_PointsToApiOverview_NotFirstTag()
	{
		var openApiJson = new MinimalSpec(
			[new("/a", "a1", ["watcher"]), new("/b", "b1", ["tasks"]), new("/c", "c1", ["search"])],
			[new("watcher", DisplayName: "Watcher"), new("tasks", DisplayName: "Task management"), new("search")]
		)
		{
			TagGroups = [new("Information", ["watcher", "tasks"]), new("Search", ["search"])],
			Title = "ES",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);

		var expectedOverviewUrl = navigation.Index.Url;
		var informationGroup = navigation
			.NavigationItems
			.OfType<ClassificationNavigationItem>()
			.First(c => c.NavigationTitle == "Information");
		informationGroup.Url.Should().Be(expectedOverviewUrl);

		var firstTag = informationGroup.NavigationItems.OfType<TagNavigationItem>().First();
		informationGroup.Url.Should().NotBe(firstTag.Url);
		firstTag.Url.Should().Contain("/group/");
	}

	[Test]
	public async Task WithoutXTagGroups_ElasticsearchTitle_UsesFlatTagNavigation()
	{
		var openApiJson = new MinimalSpec(
			[new("/search", "search-op", ["search"]), new("/indices", "indices-op", ["indices"])],
			[new("search"), new("indices")]
		)
		{ Title = "Elasticsearch Request & Response Specification" }.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);

		navigation.NavigationItems.OfType<ClassificationNavigationItem>().Should().BeEmpty();
		navigation.Tags().Should().HaveCount(2);
	}

	[Test]
	public async Task XTagGroups_ClassificationOrder_FollowsSpecOrder()
	{
		var openApiJson = new MinimalSpec(
			[new("/z", "z-op", ["ztag"]), new("/a", "a-op", ["atag"]), new("/b", "b-op", ["btag"])],
			[new("ztag"), new("atag"), new("btag")]
		)
		{ TagGroups = [new("Z Group", ["ztag"]), new("A Group", ["atag"]), new("B Group", ["btag"])], Title = "Order Test" }.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("test", openApiDocument);

		var titles = navigation.NavigationItems.OfType<ClassificationNavigationItem>().Select(c => c.NavigationTitle).ToList();

		titles.Should().Equal("Z Group", "A Group", "B Group");
	}

	[Test]
	public async Task XTagGroups_OrphanTag_AssignsUnknownGroup()
	{
		// Two unlisted tags so the "unknown" classification has multiple tags; each is still a TagNavigationItem.
		var openApiJson = new MinimalSpec(
			[
				new("/ok", "ok-op", ["listed"]),
				new("/orphan", "orphan-op", ["not_in_any_group"]),
				new("/orphan2", "orphan2-op", ["other_orphan"])
			],
			[new("listed"), new("not_in_any_group"), new("other_orphan")]
		)
		{ TagGroups = [new("Main", ["listed"])], Title = "Orphan Test" }.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("test", openApiDocument);

		var classifications = navigation.NavigationItems.OfType<ClassificationNavigationItem>().ToList();
		classifications.Should().HaveCount(2);

		classifications[0].NavigationTitle.Should().Be("Main");
		classifications[1].NavigationTitle.Should().Be("unknown");

		var unknownTags = classifications[1].NavigationItems.OfType<TagNavigationItem>().ToList();
		unknownTags.Should().HaveCount(2);
		unknownTags
			.Select(t => t.Index.Model.Name)
			.OrderBy(name => name, StringComparer.Ordinal)
			.Should()
			.Equal("not_in_any_group", "other_orphan");
	}

	[Test]
	public async Task Single_Tag_Still_Creates_TagNavigationItem()
	{
		var openApiJson = new MinimalSpec([new("/solo", "solo-op", ["only"])], [new("only", Description: "Solo tag group.")])
		{
			Title = "Solo",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("test", openApiDocument);

		var items = navigation.Tags().ToList();
		items.Should().HaveCount(1);
		var tag = items[0].Index.Model.Should().BeOfType<ApiTag>().Subject;
		tag.Name.Should().Be("only");
		tag.TagUrlSegment.Should().Be("endpoint-only");
		tag.Description.Should().Be("Solo tag group.");
	}

	[Test]
	public void GenerateTagMoniker_DataStream_Uses_Hyphen() => ApiUrlBuilder.TagMoniker("data stream").Should().Be("endpoint-data-stream");

	[Test]
	[Arguments("bulk", "/_bulk", "operation-bulk")]
	[Arguments("cat-aliases", "/_cat/aliases", "operation-cat-aliases")]
	[Arguments(null, "/indices/{index}/_search", "operation-indices-index-_search")]
	[Arguments("get-agent-builder-a2a-agentid.json", "/api/agent_builder/a2a/{agentId}.json", "operation-get-agent-builder-a2a-agentid-json")]
	public void OperationMoniker_MatchesBumpShScheme(string? operationId, string route, string expected) =>
		ApiUrlBuilder.OperationMoniker(operationId, route).Should().Be(expected);

	[Test]
	[Arguments("cat", "endpoint-cat")]
	[Arguments("health_report", "endpoint-health_report")]
	[Arguments("APM agent configuration", "endpoint-apm-agent-configuration")]
	[Arguments("Elastic Package Manager (EPM)", "endpoint-elastic-package-manager-epm")]
	public void TagMoniker_MatchesBumpShScheme(string tagName, string expected) => ApiUrlBuilder.TagMoniker(tagName).Should().Be(expected);

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task Sidebar_ApiTree_StartsWithTheOverviewRowAndHasNoDivider(bool withTagGroups)
	{
		var spec = new MinimalSpec(
			[new("/search", "search-op", ["search"]), new("/indices", "indices-op", ["indices"])],
			[new("search"), new("indices")]
		)
		{ TagGroups = withTagGroups ? [new("Search", ["search"]), new("Cluster", ["indices"])] : [] };
		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(spec.ToJson());
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);

		var model = NavigationRenderModel.Create(
			navigation,
			[navigation],
			isUsingNavigationDropdown: false,
			isPrimaryNavEnabled: false,
			isGlobalAssemblyBuild: false
		);

		// The Overview row sits in line with the first pages, so there is no separate root row and no automatic rule under it.
		model.RootIndex.Should().BeNull();
		model.HasOverviewRow.Should().BeTrue("the API row spacing rule applies only to trees that open with an Overview row");
		model
			.Tree[0]
			.Should()
			.Match<NavigationRenderNode>(
				n => n.Kind == NavigationRenderNodeKind.Leaf && n.NavigationTitle == "Overview" && n.Url == navigation.Url
			);
		model.Tree.Should().NotContain(n => n.Kind == NavigationRenderNodeKind.Separator);
	}

	[Test]
	[Arguments("search")]
	[Arguments("api-tag-groupsearch")]
	public async Task Sidebar_TagGroupSharingATagName_GetsItsOwnToggleId(string tagName)
	{
		// The group is named "search"; the tag either shares that name or prepends a prefix the group id could have hashed.
		var spec = new MinimalSpec(
			[new("/search", "search-op", [tagName]), new("/indices", "indices-op", ["indices"])],
			[new(tagName), new("indices")]
		)
		{ TagGroups = [new("search", [tagName]), new("indices", ["indices"])] };
		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(spec.ToJson());
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);
		var group = navigation.NavigationItems.OfType<ClassificationNavigationItem>().First();

		var model = NavigationRenderModel.Create(
			group,
			[navigation],
			isUsingNavigationDropdown: false,
			isPrimaryNavEnabled: true,
			isGlobalAssemblyBuild: false
		);

		// The tag's chevron must open the tag, not collapse the group around it.
		var heading = model.Tree[1];
		heading.NavigationItems.Should().ContainSingle().Which.Id.Should().NotBe(heading.Id);
	}

	[Test]
	public async Task Sidebar_TagGroupTree_StartsWithAnOverviewRowToTheApiLanding()
	{
		var spec = new MinimalSpec(
			[new("/search", "search-op", ["search"]), new("/indices", "indices-op", ["indices"])],
			[new("search"), new("indices")]
		)
		{ TagGroups = [new("Search", ["search"]), new("Cluster", ["indices"])] };
		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(spec.ToJson());
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);
		// Tag and operation pages of one x-tagGroups group render that group's tree as their sidebar.
		var group = navigation.NavigationItems.OfType<ClassificationNavigationItem>().First();

		var model = NavigationRenderModel.Create(
			group,
			[navigation],
			isUsingNavigationDropdown: false,
			isPrimaryNavEnabled: true,
			isGlobalAssemblyBuild: false
		);

		model
			.Tree[0]
			.Should()
			.Match<NavigationRenderNode>(
				n => n.Kind == NavigationRenderNodeKind.Leaf && n.NavigationTitle == "Overview" && n.Url == navigation.Url
			);
		// The group keeps its name, as the heading it is in the full API sidebar.
		model
			.Tree[1]
			.Should()
			.Match<NavigationRenderNode>(n => n.Kind == NavigationRenderNodeKind.Heading && n.NavigationTitle == group.NavigationTitle);
	}

	[Test]
	public async Task Tag_Url_Uses_Group_Segment()
	{
		var openApiJson = new MinimalSpec([new("/a", "a1", ["alpha"]), new("/b", "b1", ["beta"])], [new("alpha"), new("beta")])
		{
			Title = "T",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("es", openApiDocument);

		var alpha = FindTagNavigationItem(navigation, "alpha");
		alpha.Should().NotBeNull();
		alpha.Url.Should().EndWith("/api/es/group/endpoint-alpha");

		alpha.Index.Model.Should().BeOfType<ApiTag>().Which.TagUrlSegment.Should().Be("endpoint-alpha");
	}

	[Test]
	public async Task Operation_Url_Uses_Operation_Segment()
	{
		var openApiJson = new MinimalSpec([new("/search", "search-op", ["search"])], [new("search")])
		{
			Title = "T",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);

		var operation = navigation.Tags().Single().NavigationItems.OfType<OperationNavigationItem>().Single();

		operation.Url.Should().Be("/api/elasticsearch/operation/operation-search-op");
	}

	[Test]
	public async Task Tag_Landing_Parses_Description_And_ExternalDocs_Like_Elasticsearch_Connector_Tag()
	{
		var openApiJson = /*lang=json,strict*/
			"""
		{
		  "openapi": "3.0.3",
		  "info": { "title": "ES", "version": "1.0" },
		  "paths": {
		    "/c": { "get": { "operationId": "c1", "tags": ["connector"], "responses": { "200": { "description": "ok" } } } }
		  },
		  "tags": [
		    {
		      "name": "connector",
		      "description": "The connector and sync jobs APIs provide a convenient way to create and manage Elastic connectors and sync jobs in an internal index.",
		      "externalDocs": {
		        "description": "Learn more.",
		        "url": "https://www.elastic.co/docs/reference/search-connectors/api-tutorial"
		      },
		      "x-displayName": "Connector"
		    }
		  ]
		}
		""";

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);

		var t = FindTagNavigationItem(navigation, "connector");
		t.Should().NotBeNull();
		t.NavigationTitle.Should().Be("Connector");
		var model = t.Index.Model.Should().BeOfType<ApiTag>().Subject;
		model.Description.Should().Contain("sync jobs");
		model.DisplayName.Should().Be("Connector");
		model.ExternalDocs.Should().NotBeNull();
		model.ExternalDocs.Url.Should().Be("https://www.elastic.co/docs/reference/search-connectors/api-tutorial");
		model.ExternalDocs.Description.Should().Be("Learn more.");
	}

	[Test]
	public async Task CreateNavigation_Throws_When_Two_Tag_Names_Normalize_To_Same_Url_Segment()
	{
		var openApiJson = new MinimalSpec([new("/a", "a1", ["a b"]), new("/b", "b1", ["a  b"])], [new("a b"), new("a  b")])
		{
			Title = "X",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();

		var (generator, openApiDocument) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);

		var act = () => generator.CreateNavigation("test", openApiDocument);
		act.Should().Throw<InvalidOperationException>().WithMessage("*tag URL segment conflict*");
	}

	[Test]
	public async Task GroupIntro_WithHeadings_AddsNavItemsAndDocsMeasure()
	{
		var openApiJson = new MinimalSpec(
			[new("/dashboards", "get-dashboards", ["dashboards"])],
			[
				new(
					"dashboards",
					DisplayName: "Dashboards",
					Description: "# Ignored title\n\nGet started.\n\n## Panel types\n\nUse a panel.\n\n~~~\n# not a heading\n~~~\n\n## What's supported\n"
				)
			]
		)
		{ Title = "Kibana", Version = "1.0", ResponseDescription = "ok" }.ToJson();

		var renderer = new HeadingsRenderer([
			new HeadingItem("Panel types", "panel-types", 2),
			new HeadingItem("What's supported", "whats-supported", 2)
		]);
		var (generator, document) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson, renderer);
		var navigation = generator.CreateNavigation("kibana", document);
		var tag = FindTagNavigationItem(navigation, "dashboards");
		tag.Should().NotBeNull();

		renderer.Markdown.Should().ContainSingle().Which.Should().Contain("## Panel types");
		var headings = tag.NavigationItems.OfType<IntroHeadingNavigationItem>().ToArray();
		headings.Select(heading => heading.NavigationTitle).Should().Equal("Panel types", "What's supported");
		headings[0].Url.Should().Be($"{tag.Url}#panel-types");
		headings[1].Url.Should().Be($"{tag.Url}#whats-supported");
		tag
			.NavigationItems
			.Select(item => item.GetType())
			.Should()
			.Equal(typeof(IntroHeadingNavigationItem), typeof(IntroHeadingNavigationItem), typeof(OperationNavigationItem));

		var html = await TestHelpers.RenderTagAsync(tag);
		html.Should().MatchHtmlSnapshot(new HtmlSnapshotOptions().Select("#markdown-content"));
	}

	[Test]
	public async Task GroupIntro_NestedHeadings_StayOutOfTheSidebar()
	{
		var openApiJson = new MinimalSpec(
			[new("/dashboards", "get-dashboards", ["dashboards"])],
			[new("dashboards", DisplayName: "Dashboards")]
		)
		{ Title = "Kibana", Version = "1.0", ResponseDescription = "ok" }.ToJson();

		var (generator, document) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var tag = FindTagNavigationItem(generator.CreateNavigation("kibana", document), "dashboards");
		tag.Should().NotBeNull();

		var renderer = new HeadingsRenderer([
			new HeadingItem("When to use this API", "when-to-use-this-api", 2),
			new HeadingItem("Get started", "get-started", 2),
			new HeadingItem("Try it now", "try-it-now", 3),
			new HeadingItem("Panel types", "panel-types", 2),
			new HeadingItem("Embedding", "embedding", 3)
		]);
		tag.ApplyIntroHeadings(
			ApiMarkdown.ReadIntroHeadings(renderer, "## x", tag.NavigationRoot.Url, [], EndpointsSection.ReservedAnchors)
		);

		tag
			.NavigationItems
			.OfType<IntroHeadingNavigationItem>()
			.Select(heading => heading.NavigationTitle)
			.Should()
			.Equal("When to use this API", "Get started", "Panel types");
	}

	[Test]
	public async Task GroupIntro_HeadingSharingAPostSectionAnchor_IsLeftOutOfTheSidebar()
	{
		var openApiJson = new MinimalSpec(
			[new("/dashboards", "get-dashboards", ["dashboards"])],
			[new("dashboards", DisplayName: "Dashboards")]
		)
		{ Title = "Kibana", Version = "1.0", ResponseDescription = "ok" }.ToJson();

		var (generator, document) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var tag = FindTagNavigationItem(generator.CreateNavigation("kibana", document), "dashboards");
		tag.Should().NotBeNull();

		var renderer = new HeadingsRenderer([
			new HeadingItem("Panel types", "panel-types", 2),
			new HeadingItem("What's supported", "whats-supported", 2)
		]);
		tag.ApplyIntroHeadings(
			ApiMarkdown.ReadIntroHeadings(
				renderer,
				"## Panel types\n\n## What's supported\n",
				tag.NavigationRoot.Url,
				[new ApiSupplementalSection("Panel types", "Owned by the post section.")],
				EndpointsSection.ReservedAnchors
			)
		);

		tag
			.NavigationItems
			.OfType<IntroHeadingNavigationItem>()
			.Select(heading => heading.NavigationTitle)
			.Should()
			.Equal("What's supported");
	}

	[Test]
	public async Task GroupIntro_WithoutDescription_OmitsMeasureAndHeadingNav()
	{
		var openApiJson = new MinimalSpec([new("/spaces", "get-spaces", ["spaces"])], [new("spaces", DisplayName: "Spaces")])
		{
			Title = "Kibana",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();

		var (generator, document) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("kibana", document);
		var tag = FindTagNavigationItem(navigation, "spaces");
		tag.Should().NotBeNull();
		tag.NavigationItems.Should().ContainSingle().Which.Should().BeOfType<OperationNavigationItem>();

		var html = await TestHelpers.RenderTagAsync(tag);
		html.Should().MatchHtmlSnapshot(new HtmlSnapshotOptions().Select("#markdown-content"));
	}

	[Test]
	public async Task ProductLanding_Render_ShowsGroupedIndexWithTextMeasure()
	{
		var openApiJson = new MinimalSpec([new("/spaces", "get-spaces", ["spaces"])], [new("spaces", DisplayName: "Spaces")])
		{
			Title = "Kibana",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();

		var (generator, document) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("kibana", document);

		var html = await TestHelpers.RenderIndexAsync(navigation.Index, navigation);
		// Every endpoint stays in the page so the browser's find-in-page matches it. Authentication and Servers are
		// topics, so they sit above the index, not in a group.
		html.Should().MatchHtmlSnapshot(new HtmlSnapshotOptions().Select("#markdown-content"));
	}

	[Test]
	public async Task ProductLanding_Render_ClassificationHeadingsAreNotScrollSpyHeadings()
	{
		var openApiJson = new MinimalSpec(
			[new("/spaces", "get-spaces", ["spaces"]), new("/agents", "get-agents", ["agents"])],
			[new("spaces", DisplayName: "Spaces"), new("agents", DisplayName: "Agents")]
		)
		{
			Title = "Kibana",
			Version = "1.0",
			ResponseDescription = "ok",
			TagGroups = [new("Platform", ["spaces"]), new("AI", ["agents"])]
		}.ToJson();

		var (generator, document) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("kibana", document);

		var html = await TestHelpers.RenderIndexAsync(navigation.Index, navigation);

		// The docs scroll spy follows every h2 and h3. A classification has no On this page link, so as an h3 it would drop Endpoints as the current entry.
		html.Should().Contain("<div class=\"api-index-heading\" role=\"heading\" aria-level=\"3\">Platform</div>");
	}

	[Test]
	public async Task ProductLanding_OnThisPage_ListsIntroHeadingsThenEndpoints()
	{
		var openApiJson = new MinimalSpec([new("/spaces", "get-spaces", ["spaces"])], [new("spaces", DisplayName: "Spaces")])
		{
			Title = "Kibana",
			Version = "1.0",
			ResponseDescription = "ok"
		}.ToJson();
		var (generator, document) = await TestSpecs.CreateGeneratorWithSpecAsync(openApiJson);
		var navigation = generator.CreateNavigation("kibana", document);
		var info = new OpenApiInfo
		{
			Title = "Kibana",
			Version = "1.0",
			Description = "Intro.\n\n## Authentication\n\n### Keys\n\n#### Rotation\n\n## Endpoints\n"
		};

		var html = await TestHelpers.RenderIndexAsync(navigation.Index, navigation, info);

		// Headings down to level 3 keep their order, level 4 is left out, and the page's own Endpoints entry comes last.
		html.Should().MatchHtmlSnapshot(new HtmlSnapshotOptions().Select("#toc-nav"));
		html.Split("id=\"endpoints\"").Length.Should().Be(2, "an intro heading cannot claim the id the endpoint list owns");
	}
}
