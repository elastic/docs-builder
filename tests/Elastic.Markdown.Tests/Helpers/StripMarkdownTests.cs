// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Markdown.Helpers;

namespace Elastic.Markdown.Tests.Helpers;

public class StripMarkdown_PlainTextInput_ReturnsInputUnchanged
{
	[Test]
	[Arguments("Hello World")]
	[Arguments("en/security/8.17/install-endpoint.md")]
	[Arguments("Getting started with Elasticsearch")]
	[Arguments("")]
	public void DoesNotAllocate(string input) =>
		// For plain-text strings the fast path must return the exact same reference,
		// avoiding the StringWriter allocation entirely.
		input.StripMarkdown().Should().BeSameAs(input);
}

public class StripMarkdown_EscapedAsterisks_StripsEscapes
{
	[Test]
	public void UnescapesBackslashEscapedSpans() => @"\*literal\*".StripMarkdown().Should().Be("*literal*");
}

public class StripMarkdown_MarkdownInput_StripsFormatting
{
	[Test]
	[Arguments("`inline code`", "inline code")]
	[Arguments("**bold text**", "bold text")]
	[Arguments("_italic text_", "italic text")]
	[Arguments("[link text](https://example.com)", "link text")]
	public void RemovesMarkdownSyntax(string input, string expected) => input.StripMarkdown().Should().Be(expected);
}

public class StripMarkdown_ReusedRenderer_MatchesMarkdigsOwnConversion
{
	private static readonly Markdig.MarkdownPipeline Pipeline = new Markdig.MarkdownPipelineBuilder().Build();

	[Test]
	[Arguments("`inline code`")]
	[Arguments("**bold** and _italic_ and `code` together")]
	[Arguments("[link text](https://example.com) then <b>html</b> and &amp; entity")]
	[Arguments("Line one\nLine two with `code`")]
	[Arguments("# Heading with `code`")]
	[Arguments("- list item with *emphasis*\n- second")]
	[Arguments("> quoted `text`")]
	[Arguments("![image alt](a.png) and [ref][1]\n\n[1]: https://example.com")]
	[Arguments("\\*escaped\\* and *real*")]
	public async Task ManyCallsOnOneThread_GiveTheSameTextAsAFreshRendererEachTime(string input)
	{
		var expected = Markdig.Markdown.ToPlainText(input, Pipeline).TrimEnd('\n');

		for (var i = 0; i < 3; i++)
			input.StripMarkdown().Should().Be(expected, "the renderer is reused, so an earlier call must leave nothing behind");

		await Task.CompletedTask;
	}

	[Test]
	public void CallsFromManyThreads_GiveTheSameTextAsAFreshRendererEachTime()
	{
		string[] inputs = ["`a`", "**b** _c_", "[d](https://example.com) `e`", "plain & `code`"];
		var expected = inputs.Select(i => Markdig.Markdown.ToPlainText(i, Pipeline).TrimEnd('\n')).ToArray();

		var results = new string[inputs.Length][];
		_ = Parallel.For(0, inputs.Length, i => results[i] = Enumerable.Range(0, 200).Select(_ => inputs[i].StripMarkdown()).ToArray());

		for (var i = 0; i < inputs.Length; i++)
			results[i].Should().OnlyContain(r => r == expected[i]);
	}
}
