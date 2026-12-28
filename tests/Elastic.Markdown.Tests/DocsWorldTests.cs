// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing.Worlds;

namespace Elastic.Markdown.Tests;

/// <summary>Any generated documentation set builds in memory and renders every page it names, with the design system on and off.</summary>
public class DocsWorldTests
{
	[Test]
	public async Task Pages_OfAnyGeneratedDocset_RenderInMemoryWithTheDesignSystemOnAndOff()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		await Gen.Select(DocsetGen.Docsets, Gen.Bool).SampleAsync(
			async (spec, navigationPreview) =>
			{
				var world = await DocsWorld.CreateAsync(spec, navigationPreview, ct);

				var files = world.Generator.DocumentationSet.MarkdownFiles;
				files.Should().HaveCount(spec.Pages.Count, spec.Yaml);
				foreach (var file in files)
				{
					var layout = await world.Generator.RenderLayout(file, ct);
					layout.Html.Should().Contain("</html>", file.RelativePath);
				}
				world.Collector.Captured.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty(spec.Yaml);
			},
			iter: 15,
			seed: Gen.Seed.Single()
		);
	}
}
