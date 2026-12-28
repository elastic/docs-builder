// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Nullean.Snapshots;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The product DSL of <see cref="FakeWorldBuilder"/>: what it describes builds with the real assembler, and what points at nothing is refused.</summary>
public class FakeWorldDslTests
{
	private static FakeWorldBuilder Rich() =>
		FakeWorldBuilder
			.Create()
			.Size(WorldSize.Small)
			.Product(
				"search",
				p => p
					.Display("Search")
					.Pages(3)
					.AppliesTo("stack: ga 9.0")
					.Folder("query-dsl", 2)
					.Page("query-dsl/terms.md", "# Terms\n\n## Term query\n\nExact.\n")
					.Page("internal.md", "# Internal\n\nNot in the navigation.\n")
					.Hidden("internal.md")
					.Redirect("old-search.md", "page-01.md")
					.LinksTo("alpha-000", "page-01.md", FakeText.SectionAnchor(1, "alpha-000", 1, 1, 2))
			);

	[Test]
	public async Task Assemble_OfARichProduct_RendersItsFoldersHiddenPagesAndRedirects()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = Rich().Build();

		var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);

		site.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		var root = world.Content.UrlPaths["search"];
		site
			.Files
			.Should()
			.Contain([
				$"docs/{root}/page-03/index.html",
				$"docs/{root}/query-dsl/index.html",
				$"docs/{root}/query-dsl/terms/index.html",
				$"docs/{root}/internal/index.html"
			]);
		world.Products.Products["search"].DisplayName.Should().Be("Search");
	}

	[Test]
	public void Build_OfARichProduct_WritesTheTableOfContentsItDescribes() =>
		Rich()
			.Build()
			.Content
			.FilesOf("search")["docset.yml"]
			.Should()
			.MatchInlineSnapshot(
				"""
				project: search
				toc:
				  - file: index.md
				  - file: page-01.md
				  - file: page-02.md
				  - file: page-03.md
				  - hidden: internal.md
				  - folder: query-dsl
				    children:
				      - file: index.md
				      - file: page-01.md
				      - file: page-02.md
				      - file: terms.md
				"""
			);

	[Test]
	public void Build_OfALinkToAMissingHeading_Throws()
	{
		var build =
			() => FakeWorldBuilder
				.Create()
				.Size(WorldSize.Small)
				.Product("search", p => p.LinksTo("alpha-000", "page-01.md", "no-such-heading"))
				.Build();

		build.Should().Throw<InvalidOperationException>().WithMessage("*no such heading*");
	}

	[Test]
	public void Build_OfARedirectToAMissingPage_Throws()
	{
		var build =
			() => FakeWorldBuilder.Create().Size(WorldSize.Small).Product("search", p => p.Redirect("old.md", "missing.md")).Build();

		build.Should().Throw<InvalidOperationException>().WithMessage("*does not exist*");
	}

	[Test]
	public void Build_OfARedirectFromAnExistingPage_Throws()
	{
		var build =
			() => FakeWorldBuilder.Create().Size(WorldSize.Small).Product("search", p => p.Redirect("page-01.md", "index.md")).Build();

		build.Should().Throw<InvalidOperationException>().WithMessage("*is a page that exists*");
	}

	[Test]
	public void Build_OfAHiddenPageThatDoesNotExist_Throws()
	{
		var build = () => FakeWorldBuilder.Create().Size(WorldSize.Small).Product("search", p => p.Hidden("missing.md")).Build();

		build.Should().Throw<InvalidOperationException>().WithMessage("*not a page of the top level*");
	}

	[Test]
	public void Build_OfAPageForAnUnknownProduct_Throws()
	{
		var build = () => FakeWorldBuilder.Create().Size(WorldSize.Small).Page("nobody", "x.md", "# X").Build();

		build.Should().Throw<InvalidOperationException>().WithMessage("*not a product of the world*");
	}

	[Test]
	public void Build_OfAPageReplacingAGeneratedOne_NeverLeavesACrossLinkDangling()
	{
		var build =
			() => FakeWorldBuilder
				.Create()
				.Size(WorldSize.Small)
				.Product("alpha-000", p => p.Page("page-01.md", "# Replaced\n"))
				.Seed(1)
				.Build();

		build.Should().NotThrow();
	}

	/// <summary>A product described by a few switches, each independent: 1 to 4 pages, folders, a hidden page, a redirect, <c>applies_to</c>.</summary>
	private static readonly Gen<FakeWorld> Described = Gen.Select(Gen.Int[1, 4], Gen.Int[0, 2], Gen.Bool, Gen.Bool, Gen.Bool, Gen.Int, (
		pages,
		folderPages,
		hidden,
		redirect,
		appliesTo,
		seed
	) =>
	{
		var builder = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(seed);
		return builder.Product("search", p =>
		{
			_ = p.Pages(pages).Folder("folder", folderPages);
			if (hidden)
				_ = p.Page("hidden.md", "# Hidden\n").Hidden("hidden.md");
			if (redirect)
				_ = p.Redirect("old.md", "page-01.md");
			if (appliesTo)
				_ = p.AppliesTo("stack: ga 9.0");
		}).Build();
	});

	[Test]
	public async Task Build_OfAnyDescribedProduct_SatisfiesTheConstraintsAndResolvesEveryCrossLink() =>
		await Described.SampleAsync(
			world =>
			{
				var manifests = world.Content.LinkManifests();
				world.Products.Check("products.yml").Findings.Should().BeEmpty();
				foreach (var (path, manifest) in manifests)
					manifest.Check(path).Findings.Select(f => f.Message).Should().BeEmpty();
				foreach (var link in world.CrossLinks)
					manifests[$"elastic/{link.ToRepository}/main/links.json"].Links[link.ToPage].Anchors.Should().Contain(link.Anchor);
				return Task.CompletedTask;
			},
			iter: 50,
			seed: Gen.Seed.Single()
		);

	[Test]
	public async Task Assemble_OfAnyDescribedProduct_RendersWithoutErrors()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		await Described.SampleAsync(
			async world =>
			{
				var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);

				site.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
			},
			iter: 6,
			seed: Gen.Seed.Single()
		);
	}
}
