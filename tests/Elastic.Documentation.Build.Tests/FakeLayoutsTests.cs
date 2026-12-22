// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Build.Tests;

/// <summary>A not-found page and redirects that move anchors build clean and render as what they are.</summary>
public class FakeLayoutsTests
{
	[Test]
	public async Task Build_WithLayouts_HasNoDiagnosticsAndRendersANotFoundPageAndRedirectsThatMoveAnchors()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Medium).Seed(2).Layouts().Build();

		var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);

		site.Diagnostics.Select(d => $"{d.Severity} {d.File}: {d.Message}").Should().BeEmpty();
		site.Read("404/index.html").Should().Contain("<title>404 - Page not found");
		var redirects = site.FileSystem.File.ReadAllText("/output/redirects.json");
		redirects.Should().Contain("/docs/reference/alpha-000/moved-page-02\": \"/docs/reference/alpha-000/page-02\"");
	}

	[Test]
	public void Layouts_WriteRedirectsWithAnchorsAndLeaveWorldsWithoutThemAlone()
	{
		var with = FakeWorldBuilder.Create().Size(WorldSize.Medium).Layouts().Build();
		var without = FakeWorldBuilder.Create().Size(WorldSize.Small).Build();

		with.Content.FilesOf("alpha-000")["redirects.yml"].Should().Contain("anchors:\n      'old-anchor'").And.Contain("anchors: '!'");
		without.Content.FilesOf("alpha-000").Should().NotContainKey("redirects.yml");
		without.Content.FilesOf(NarrativeRepository.RepositoryName).Should().NotContainKey("404.md");
	}
}
