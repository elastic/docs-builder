// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer._Partials.Layout;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.Documentation;
using Nullean.Snapshots.Html;
using RazorSlices;

namespace Elastic.ApiExplorer.Tests.Layout;

public class ApiTocRenderingTests
{
	[Test]
	public async Task Render_EmptyToc_OmitsViewAsMarkdownLink()
	{
		var html = await Render([]);

		html.Should().MatchInlineHtmlSnapshot("");
	}

	[Test]
	public async Task Render_WithTocItems_IncludesHeadings()
	{
		var html = await Render([new HeadingItem("Paths", "paths", 2)]);

		html.Should().MatchHtmlSnapshot();
	}

	[Test]
	public async Task Render_WithTheDesignSystemOn_UsesTheTocComponentAndNoTailwind()
	{
		var html = await Render([new HeadingItem("Paths", "paths", 2)], designSystem: true);

		html.Should().MatchInlineHtmlSnapshot(
			"""
			<div class="api-rail-toc">
				<nav class="toc" aria-labelledby="toc-title" data-toc="">
					<p class="toc__title" id="toc-title">On this page</p>
					<ul class="toc__list">
						<li class="toc__item"><a class="toc__link" href="#paths" data-toc-link="">Paths</a></li>
					</ul>
				</nav>
			</div>
			"""
		);
	}

	private static async Task<string> Render(IReadOnlyList<HeadingItem> tocItems, bool designSystem = false) =>
		await _ApiToc.Create(new ApiTocModel(tocItems, designSystem)).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);
}
