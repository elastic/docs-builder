// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The shapes a world can take: which products link to which, how pages sit in the navigation, and the mistakes a world can hold.</summary>
public class FakeWorldTopologyTests
{
	private static FakeWorldBuilder Small(int seed = 1) => FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(seed);

	private static string[] Products(FakeWorld world) => world.Products.Products.Keys.Order(StringComparer.Ordinal).ToArray();

	private static readonly Gen<int> Seeds = Gen.Int;

	[Test]
	public async Task Chain_OfAnySeed_LinksEachProductToTheNextOnly() =>
		await Seeds.SampleAsync(
			seed =>
			{
				var world = Small(seed).Links(LinkTopology.Chain).Build();
				var products = world.Content.Repositories.Where(r => world.Products.Products.ContainsKey(r)).ToArray();
				world.CrossLinks.Should().NotBeEmpty();
				world
					.CrossLinks
					.Should()
					.OnlyContain(l => Array.IndexOf(products, l.ToRepository) == Array.IndexOf(products, l.FromRepository) + 1);
				return Task.CompletedTask;
			},
			iter: 30,
			seed: Gen.Seed.Single()
		);

	[Test]
	public async Task HubAndSpoke_OfAnySeed_LinksEveryoneToTheHubAndTheHubToNobody() =>
		await Seeds.SampleAsync(
			seed =>
			{
				var world = Small(seed).Links(LinkTopology.HubAndSpoke()).Build();
				var hub = Products(world)[0];
				world.CrossLinks.Should().NotBeEmpty();
				world.CrossLinks.Should().OnlyContain(l => l.ToRepository == hub && l.FromRepository != hub);
				return Task.CompletedTask;
			},
			iter: 30,
			seed: Gen.Seed.Single()
		);

	[Test]
	public async Task Clusters_OfAnySeed_LinkOnlyInsideAFamily() =>
		await Seeds.SampleAsync(
			seed =>
			{
				var world = FakeWorldBuilder.Create().Size(WorldSize.Medium).Seed(seed).Links(LinkTopology.Clusters(3)).Build();
				var products = Products(world);
				var order = world.Content.Repositories.Where(r => products.Contains(r)).ToList();
				world.CrossLinks.Should().NotBeEmpty();
				world.CrossLinks.Should().OnlyContain(l => order.IndexOf(l.FromRepository) % 3 == order.IndexOf(l.ToRepository) % 3);
				return Task.CompletedTask;
			},
			iter: 20,
			seed: Gen.Seed.Single()
		);

	[Test]
	public void Islands_HaveNoLinksBetweenProducts() => Small().Links(LinkTopology.Islands).Build().CrossLinks.Should().BeEmpty();

	[Test]
	public void HubAndSpoke_OfAProductTheWorldLacks_Throws() =>
		FluentActions
			.Invoking(() => Small().Links(LinkTopology.HubAndSpoke("nothing")).Build())
			.Should()
			.Throw<InvalidOperationException>()
			.WithMessage("*'nothing'*");

	[Test]
	public async Task Deep_BuildsPagesAtEveryLevelAndTheAssemblerBuildsThem()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = Small().Navigation(NavigationShape.Deep(3)).Product("alpha-000", p => p.Pages(8)).Build();
		var files = world.Content.FilesOf("alpha-000").Keys;

		files.Should().Contain([
			"page-01.md",
			"level-1/page-02.md",
			"level-1/level-2/page-03.md",
			"level-1/level-2/level-3/page-04.md",
			"level-1/level-2/level-3/index.md"
		]);
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);
		site.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty();
		site.Files.Should().Contain($"docs/{world.Content.UrlPaths["alpha-000"]}/level-1/level-2/level-3/page-04/index.html");
	}

	[Test]
	public void Deep_WritesNestedFoldersIntoTheTableOfContents() =>
		Small()
			.Navigation(NavigationShape.Deep(2))
			.Product("alpha-000", p => p.Pages(5))
			.Build()
			.Content
			.FilesOf("alpha-000")["docset.yml"]
			.Should()
			.Be(
				"project: alpha-000\ntoc:\n  - file: index.md\n  - file: page-01.md\n  - file: page-04.md\n" +
					"  - folder: level-1\n    children:\n      - file: index.md\n      - file: page-02.md\n      - file: page-05.md\n" +
					"      - folder: level-2\n        children:\n          - file: index.md\n          - file: page-03.md\n"
			);

	[Test]
	public async Task Realistic_HidesAndRedirectsPagesAndTheAssemblerBuildsThem()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = Small().Navigation(NavigationShape.Realistic).Product("alpha-000", p => p.Pages(20)).Build();
		var files = world.Content.FilesOf("alpha-000");

		files["docset.yml"].Should().Contain("hidden: page-05.md").And.Contain("folder: group-1");
		files["redirects.yml"].Should().Contain("moved-page-09.md");
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);
		site.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty();
	}

	[Test]
	public void Wide_AsksForThatManyPagesPerProduct() =>
		Small()
			.Navigation(NavigationShape.Wide(30))
			.Build()
			.Content
			.FilesOf("alpha-000")
			.Keys
			.Count(k => k.StartsWith("page-", StringComparison.Ordinal))
			.Should()
			.Be(30);

	[Test]
	public void Versioned_GivesPagesAChangingAppliesTo()
	{
		var files = Small().Versioned().Build().Content.FilesOf("alpha-000");

		files["page-01.md"].Should().StartWith("---\napplies_to:\n  stack: ga 9.0\n---");
		files["page-02.md"].Should().StartWith("---\napplies_to:\n  stack: beta 9.1\n  serverless: ga\n---");
	}

	[Test]
	[Arguments(Fault.DanglingCrossLink)]
	[Arguments(Fault.MissingAnchor)]
	[Arguments(Fault.BadRedirect)]
	public async Task Broken_PutsTheFaultWhereTheWorldSaysAndTheBuildReportsIt(Fault kind)
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = Small().Broken(kind).Build();

		var fault = world.Faults.Should().ContainSingle().Which;
		fault.Kind.Should().Be(kind);
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);
		site
			.Diagnostics
			.Where(d => d.Severity is Severity.Error or Severity.Warning)
			.Select(d => d.Message)
			.Should()
			.Contain(m => m.Contains(fault.Detail, StringComparison.Ordinal), $"{fault.Kind} in {fault.Repository}/{fault.Page}");
	}

	[Test]
	public async Task Unbroken_WorldsHoldNoFaultAndBuildWithoutErrors()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = Small().Build();

		world.Faults.Should().BeEmpty();
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);
		site.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty();
	}

	[Test]
	public async Task EveryTopologyAndNavigationShape_OfAnySeed_BuildsAWorldThatResolves() =>
		await Seeds.SampleAsync(
			seed =>
			{
				foreach (var links in new[]
				{
					LinkTopology.Mesh,
					LinkTopology.Chain,
					LinkTopology.HubAndSpoke(),
					LinkTopology.Clusters(2),
					LinkTopology.Islands
				})
					foreach (var navigation in new[]
					{
						NavigationShape.Flat,
						NavigationShape.Deep(2),
						NavigationShape.Foldered(2),
						NavigationShape.Realistic
					})
					{
						var world = Small(seed).Links(links).Navigation(navigation).Versioned().Build();
						var manifests = world.Content.LinkManifests();
						foreach (var link in world.CrossLinks)
							manifests[$"elastic/{link.ToRepository}/main/links.json"]
								.Links[link.ToPage]
								.Anchors
								.Should()
								.Contain(link.Anchor);
					}
				return Task.CompletedTask;
			},
			iter: 10,
			seed: Gen.Seed.Single()
		);

	[Test]
	public async Task Assemble_MountsEveryProductUnderTheReferenceAndBuildsTheNarrativeTree()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Medium).Seed(5).Build();

		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);

		site.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty();
		world.Content.UrlPaths.Keys.Should().BeEquivalentTo(world.Products.Products.Keys);
		world
			.Content
			.UrlPaths
			.Values
			.Should()
			.OnlyHaveUniqueItems()
			.And
			.OnlyContain(p => p.StartsWith("reference/", StringComparison.Ordinal));
		world.Content.UrlPaths.Values.Should().Contain(p => p.Count(c => c == '/') >= 2, "some product is nested in another");
		foreach (var path in world.Content.UrlPaths.Values)
			site.Files.Should().Contain($"docs/{path}/index.html");
		site
			.Files
			.Should()
			.Contain([
				"docs/reference/index.html",
				"docs/troubleshoot/index.html",
				"docs/release-notes/index.html",
				"docs/get-started/index.html"
			]);
		foreach (var product in world.Products.Products.Keys)
			site.Files.Should().Contain($"docs/release-notes/{product}/index.html");
		world.Content.NavigationYaml.Should().Contain("island: true");
	}

	[Test]
	[Arguments(WorldSize.Small, 3)]
	[Arguments(WorldSize.Medium, 5)]
	[Arguments(WorldSize.Large, 8)]
	public void Build_NestsTheNarrativeAsDeepAsTheSizeAsksFor(WorldSize size, int depth)
	{
		var world = FakeWorldBuilder.Create().Size(size).Seed(2).Build();

		var deepest = world
			.Content
			.FilesOf("docs-content")
			.Keys
			.Where(
				k => k.EndsWith("/index.md", StringComparison.Ordinal) && !k.StartsWith("reference/", StringComparison.Ordinal) &&
					!k.StartsWith("release-notes/", StringComparison.Ordinal)
			)
			.Max(k => k.Count(c => c == '/'));
		deepest.Should().Be(depth);
	}

	[Test]
	public void Build_WritesListingPagesAndNestedTocFiles()
	{
		var files = FakeWorldBuilder.Create().Size(WorldSize.Large).Seed(2).Build().Content.FilesOf("docs-content");

		files.Values.Should().Contain(v => v.Contains(":::{list-sub-pages}", StringComparison.Ordinal));
		files
			.Keys
			.Should()
			.Contain(k => k.EndsWith("/toc.yml", StringComparison.Ordinal) && k.Count(c => c == '/') >= 2, "a toc nested in a toc");
	}

	[Test]
	public void NavigationPreview_SetsTheFeatureFlagAndGroupsTheSectionsOfTheTopBar()
	{
		var plain = FakeWorldBuilder.Create().Size(WorldSize.Small).Build();
		var preview = FakeWorldBuilder.Create().Size(WorldSize.Small).NavigationPreview().Build();

		plain.Content.AssemblerYaml.Should().NotContain("navigation-preview");
		preview.Content.AssemblerYaml.Should().Contain("navigation-preview: true");
		preview
			.Content
			.NavigationPreviewYaml
			.Should()
			.Contain("- section: Guides")
			.And
			.Contain("- section: Reference")
			.And
			.Contain("- section: Release notes");
	}

	[Test]
	public void Build_PlacesProductsTheSameWayInEveryRun() =>
		// pinned: a hash that differs between processes would put the products in other places each run, and break the journeys
		FakeWorldBuilder
			.Create()
			.Size(WorldSize.Medium)
			.Seed(5)
			.Build()
			.Content
			.UrlPaths
			.Should()
			.Equal(new Dictionary<string, string>
			{
				["alpha-000"] = "reference/alpha-000",
				["bravo-001"] = "reference/bravo-001",
				["charlie-002"] = "reference/charlie-002",
				["delta-003"] = "reference/delta-003",
				["echo-004"] = "reference/delta-003/echo-004",
				["foxtrot-005"] = "reference/delta-003/foxtrot-005",
				["golf-006"] = "reference/golf-006",
				["hotel-007"] = "reference/golf-006/hotel-007",
				["india-008"] = "reference/india-008",
				["juliet-009"] = "reference/golf-006/hotel-007/juliet-009"
			});

	[Test]
	[Arguments(WorldSize.Large)]
	[Arguments(WorldSize.ExtraLarge)]
	public void Nested_OfTheDeepestSizes_StaysWithinTheVocabulary(WorldSize size) =>
		FakeWorldBuilder.Create().Size(size).Seed(1).Navigation(NavigationShape.Nested(6)).Build().PageCount.Should().BePositive();

	[Test]
	public void Nested_SpreadsAProductsPagesOverNamedFoldersAtSeveralLevels()
	{
		var files = Small()
			.Navigation(NavigationShape.Nested(4))
			.Product("alpha-000", p => p.Pages(30))
			.Build()
			.Content
			.FilesOf("alpha-000")
			.Keys;

		files.Should().Contain("page-01.md", "the index links the first page");
		files.Select(f => f.Count(c => c == '/')).Max().Should().Be(4);
		files.Where(f => f.EndsWith("/index.md", StringComparison.Ordinal)).Should().HaveCountGreaterThan(5, "branches make many folders");
	}

	[Test]
	[Arguments(WorldSize.Small)]
	[Arguments(WorldSize.Medium)]
	[Arguments(WorldSize.Large)]
	public async Task Assemble_AlwaysHasATroubleshootSection(WorldSize size)
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(size).Seed(9).Build();

		var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);

		site.Files.Should().Contain("docs/troubleshoot/index.html");
		world.Content.NavigationYaml.Should().Contain("toc: troubleshoot");
		world.Content.NavigationPreviewYaml.Should().Contain("section: Troubleshoot");
	}
}
