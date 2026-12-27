// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using Elastic.Documentation;
using Elastic.Markdown.Diagnostics;
using Elastic.Markdown.Myst.Roles.Icons;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.InlineParsers;

public static class HeadingBlockWithSlugBuilderExtensions
{
	public static MarkdownPipelineBuilder UseHeadingsWithSlugs(this MarkdownPipelineBuilder pipeline)
	{
		pipeline.Extensions.AddIfNotAlready<HeadingBlockWithSlugBuilderExtension>();
		return pipeline;
	}
}

public class HeadingBlockWithSlugBuilderExtension : IMarkdownExtension
{
	public void Setup(MarkdownPipelineBuilder pipeline) =>
		pipeline.BlockParsers.Replace<HeadingBlockParser>(new HeadingBlockWithSlugParser());

	public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer) { }
}

public class HeadingBlockWithSlugParser : HeadingBlockParser
{
	private static readonly Regex IconSyntax = IconParser.IconRegex();
	private static readonly Regex AppliesToSyntax = HeadingAppliesToParser.AppliesToSyntaxRegex();

	private static string RemoveIcons(string text) =>
		text.Contains("{icon}`", StringComparison.Ordinal) ? IconSyntax.Replace(text, "").Trim() : text.Trim();

	public override bool Close(BlockProcessor processor, Block block)
	{
		if (block is not HeadingBlock headingBlock)
			return base.Close(processor, block);

		var text = headingBlock.Lines.Lines[0].Slice.AsSpan();

		// Most headings carry none of these, and every regex call pays for its timeout check: look for the literal first.
		if (text.Contains("{applies_to}`", StringComparison.Ordinal) && AppliesToSyntax.IsMatch(text))
			processor.EmitWarning(
				"Do not use inline 'applies_to' annotations with headings. Use a section 'applies_to' annotation instead."
			);

		// Remove icon syntax from the heading text
		var cleanText = RemoveIcons(text.ToString());
		headingBlock.SetData("header", cleanText);

		if (!text.TrimEnd().EndsWith(']') || !HeadingAnchorParser.MatchAnchorLine().IsMatch(text))
			return base.Close(processor, block);

		var splits = HeadingAnchorParser.MatchAnchor().EnumerateMatches(text);

		foreach (var match in splits)
		{
			var header = text[..match.Index];
			var anchor = text.Slice(match.Index, match.Length);

			var newSlice = new StringSlice(header.ToString());
			headingBlock.Lines.Lines[0] = new StringLine(ref newSlice);

			if (header.IndexOf('$') >= 0)
				anchor = HeadingAnchorParser.MatchAnchor().Replace(anchor.ToString(), "");
			headingBlock.SetData("anchor", anchor.ToString());
			// Remove icon syntax from the header text when setting it as data
			headingBlock.SetData("header", RemoveIcons(header.ToString()));
			return base.Close(processor, block);
		}

		return base.Close(processor, block);
	}
}

public static partial class HeadingAnchorParser
{
	[GeneratedRegex(@"^.*(?:\[[^[]+\])\s*$", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	public static partial Regex MatchAnchorLine();

	[GeneratedRegex(@"(?:\[[^[]+\])\s*$", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	public static partial Regex MatchAnchor();

	[GeneratedRegex(@"\$\$\$[^\$]+\$\$\$", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	public static partial Regex InlineAnchors();
}

public static partial class HeadingAppliesToParser
{
	[GeneratedRegex(@"\{applies_to\}`[^`]*`", RegexOptions.Compiled, RegexTimeouts.MatchTimeoutMilliseconds)]
	public static partial Regex AppliesToSyntaxRegex();
}
