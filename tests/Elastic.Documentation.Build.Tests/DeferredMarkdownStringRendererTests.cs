// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;

namespace Elastic.Documentation.Build.Tests;

public class DeferredMarkdownStringRendererTests
{
	[Test]
	public void Render_BeforeAttach_SaysTheRendererIsMissing()
	{
		var renderer = new DeferredMarkdownStringRenderer();

		var act = () => renderer.Render("# Title", null);

		_ = act.Should().Throw<InvalidOperationException>().WithMessage("*before it was attached*");
	}

	[Test]
	public void Render_AfterAttach_RendersThroughTheAttachedRenderer()
	{
		var renderer = new DeferredMarkdownStringRenderer();
		renderer.Attach(new UpperCaseRenderer());

		renderer.Render("title", null).Should().Be("TITLE");
		renderer.RenderApiDescription("body", null, null).Should().Be("BODY");
	}

	private sealed class UpperCaseRenderer : IMarkdownStringRenderer
	{
		public string Render(string markdown, System.IO.Abstractions.IFileInfo? source) => markdown.ToUpperInvariant();
	}
}
