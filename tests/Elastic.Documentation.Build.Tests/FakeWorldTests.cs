// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.Publishing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>A generated world is lawful: its entities satisfy their constraints, every cross link resolves and the real assembler builds it.</summary>
public class FakeWorldTests
{
	private static readonly Gen<FakeWorld> SmallWorlds = Gen.Int.Select(
		seed => FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(seed).Build()
	);

	[Test]
	public async Task Build_OfAnySeed_SatisfiesTheConstraintsOfItsEntities() =>
		await SmallWorlds.SampleAsync(
			world =>
			{
				world.Products.Check("products.yml").Findings.Should().BeEmpty();
				world.Content.LinkRegistry().Check("link-index.json").Findings.Select(f => f.Message).Should().BeEmpty();
				foreach (var (path, manifest) in world.Content.LinkManifests())
					manifest.Check(path).Findings.Select(f => f.Message).Should().BeEmpty();
				return Task.CompletedTask;
			},
			iter: 50,
			seed: Gen.Seed.Single()
		);

	[Test]
	public async Task Build_OfAnySeed_GivesEveryProductARepositoryAndResolvesEveryCrossLink() =>
		await SmallWorlds.SampleAsync(
			world =>
			{
				var manifests = world.Content.LinkManifests();
				world.Content.Repositories.Should().Contain(world.Products.Products.Keys);
				world.CrossLinks.Should().NotBeEmpty();
				foreach (var link in world.CrossLinks)
				{
					var target = manifests[$"elastic/{link.ToRepository}/main/links.json"].Links;
					target.Should().ContainKey(link.ToPage);
					target[link.ToPage].Anchors.Should().Contain(link.Anchor);
				}
				return Task.CompletedTask;
			},
			iter: 50,
			seed: Gen.Seed.Single()
		);

	[Test]
	public void Build_OfTheSameSeed_GivesTheSameWorld()
	{
		var first = FakeWorldBuilder.Create().Size(WorldSize.Medium).Seed(7).Build();
		var second = FakeWorldBuilder.Create().Size(WorldSize.Medium).Seed(7).Build();
		var other = FakeWorldBuilder.Create().Size(WorldSize.Medium).Seed(8).Build();

		second.CrossLinks.Should().Equal(first.CrossLinks);
		other.CrossLinks.Should().NotEqual(first.CrossLinks);
	}

	[Test]
	[Arguments(WorldSize.Small, 3)]
	[Arguments(WorldSize.Medium, 10)]
	[Arguments(WorldSize.Large, 40)]
	[Arguments(WorldSize.ExtraLarge, 150)]
	public void Build_OfASize_HoldsThatManyProducts(WorldSize size, int products)
	{
		var world = FakeWorldBuilder.Create().Size(size).Build();

		world.Products.Products.Should().HaveCount(products);
		world.Content.Repositories.Should().HaveCount(products + 1);
	}

	[Test]
	public void Build_WithDeclaredProductsAndPages_KeepsThem()
	{
		var world = FakeWorldBuilder
			.Create()
			.Size(WorldSize.Small)
			.Product("elasticsearch", "Elasticsearch")
			.Page("elasticsearch", "extra.md", "# Extra\n")
			.Build();

		world.Products.Products["elasticsearch"].DisplayName.Should().Be("Elasticsearch");
		world.Content.FilesOf("elasticsearch").Should().ContainKey("extra.md");
		world.Content.FilesOf("elasticsearch")["docset.yml"].Should().Contain("extra.md");
		world.Content.FilesOf(NarrativeRepository.RepositoryName)["index.md"].Should().Contain("elasticsearch://index.md");
	}

	[Test]
	[Arguments(WorldSize.Small)]
	[Arguments(WorldSize.Medium)]
	public async Task Assemble_OfAGeneratedWorld_RendersEveryPageWithoutErrors(WorldSize size)
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(size).Seed(3).Build();

		var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);

		site.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		foreach (var repository in world.Products.Products.Keys)
			site.Files.Should().Contain($"docs/reference/{repository}/page-01/index.html");
	}

	[Test]
	public async Task Codex_OfAGeneratedWorld_RendersEveryRepositoryWithoutErrors()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).WithoutCrossLinks().Build();

		var site = await FakeCodexSite.BuildAsync(world, groups: 2, ct);

		site.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		foreach (var repository in world.Products.Products.Keys)
			site.Files.Should().Contain($"docs/r/{repository}/page-01/index.html");
		site.Files.Should().Contain(["docs/g/group-1/index.html", "docs/g/group-2/index.html"]);
	}

	[Test]
	public async Task Isolated_OfAGeneratedRepository_RendersEveryPageWithoutErrors()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).WithoutCrossLinks().Build();

		var site = await FakeIsolatedSite.BuildAsync(world, repository: null, ct);

		site.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		site.Files.Should().Contain(["index.html", "page-01/index.html", "page-04/index.html"]);
	}

	[Test]
	public async Task Changelog_OfAGeneratedWorld_IsFetchedWithEveryReleaseOfEveryProduct()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).Build();
		var registry = FakeChangelogRegistry.For(world, releases: 2, entriesPerRelease: 3);
		using var handler = registry.Handler();
		await using var collector = new DiagnosticsCollector([]);
		var fetcher = new ReleaseNotesFetcher(NullLoggerFactory.Instance, new MockFileSystem(), new MockEnvironmentVariables(), handler);

		var fetched = await fetcher.FetchAsync(collector, registry.Products, ctx: ct);

		collector.Errors.Should().Be(0);
		foreach (var product in registry.Products)
		{
			fetched
				.BundlesByProduct[product]
				.SelectMany(b => b.Entries)
				.Select(e => e.Title)
				.Should()
				.BeEquivalentTo(new[] { "9.1.0", "9.2.0" }.SelectMany(v => FakeChangelogRegistry.TitlesOf(product, v, 3)));
		}
		handler.RequestedPaths.Should().OnlyContain(p => registry.Files.ContainsKey(p) || p == "/bundle/registry.json");
	}

	[Test]
	public void Publish_OfAVersionTwice_ListsItOnceAndServesTheLatest()
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).Build();
		var product = world.Products.Products.Keys.Order(StringComparer.Ordinal).First();
		var registry = FakeChangelogRegistry.For(world, releases: 1, entriesPerRelease: 1);

		_ = registry.Publish(product, "9.5.0", "first");
		_ = registry.Publish(product, "9.5.0", "second");

		registry.Files[$"/bundle/{product}/9.5.0.yaml"].Should().Be("second");
		registry.Files[$"/bundle/{product}/registry.json"].Split("9.5.0.yaml").Length.Should().Be(2, "the version is listed once");
		registry.Files[$"/bundle/{product}/registry.json"].Should().Contain("9.1.0.yaml", "a published bundle does not replace the others");
	}

	[Test]
	public async Task Assemble_AfterTheCloneStep_GivesTheSameSiteAsWritingTheCheckoutsDirectly()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).Build();

		var direct = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);
		var cloned = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);

		cloned.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		cloned.Files.Should().Equal(direct.Files);
	}
}
