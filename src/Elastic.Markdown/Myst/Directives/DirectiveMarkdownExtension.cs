// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Myst.Renderers;
using Elastic.Markdown.Myst.Roles;
using Markdig;
using Markdig.Extensions.DefinitionLists;
using Markdig.Extensions.Tables;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.Directives;

public static class DirectiveMarkdownBuilderExtensions
{
	public static MarkdownPipelineBuilder UseDirectives(this MarkdownPipelineBuilder pipeline)
	{
		pipeline.Extensions.AddIfNotAlready(new DirectiveMarkdownExtension());
		return pipeline;
	}

	public static MarkdownPipelineBuilder UseDefinitionListsWithDirectives(this MarkdownPipelineBuilder pipeline)
	{
		_ = pipeline.UseDefinitionLists();
		pipeline.Extensions.AddIfNotAlready<DefinitionListContinuationExtension>();
		return pipeline;
	}
}

internal sealed class DefinitionListContinuationExtension : IMarkdownExtension
{
	public void Setup(MarkdownPipelineBuilder pipeline) =>
		_ = pipeline.BlockParsers.Replace<DefinitionListParser>(new DefinitionListContinuationParser());

	public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer) { }

	private sealed class DefinitionListContinuationParser : DefinitionListParser
	{
		public override BlockState TryContinue(BlockProcessor processor, Block block)
		{
			// Keep the blank lines between applicability alternatives and allow a list
			// item to continue into a switch after a blank line.
			if (processor.IsBlankLine && processor.NextContinue is AppliesSwitchBlock or ListBlock)
				return BlockState.Continue;

			return base.TryContinue(processor, block);
		}
	}
}

/// <summary>
/// Extension to allow custom containers.
/// </summary>
/// <seealso cref="IMarkdownExtension" />
public class DirectiveMarkdownExtension : IMarkdownExtension
{
	public void Setup(MarkdownPipelineBuilder pipeline)
	{
		if (!pipeline.BlockParsers.Contains<DirectiveBlockParser>())
		{
			// Insert the parser before any other parsers
			_ = pipeline.BlockParsers.InsertBefore<ThematicBreakParser>(new DirectiveBlockParser());
		}

		_ = pipeline.BlockParsers.Replace<ParagraphBlockParser>(new DirectiveParagraphParser());

		// Plug the inline parser for CustomContainerInline
		var inlineParser = pipeline.InlineParsers.Find<EmphasisInlineParser>();
		if (inlineParser != null && !inlineParser.HasEmphasisChar(':'))
		{
			inlineParser.EmphasisDescriptors.Add(new EmphasisDescriptor(':', 2, 2, true));
			inlineParser.TryCreateEmphasisInlineList.Add(
				(emphasisChar, delimiterCount) => delimiterCount != 2 || emphasisChar != ':'
					? null
					: (Markdig.Syntax.Inlines.EmphasisInline)new Role { DelimiterChar = ':', DelimiterCount = 2 }
			);
		}
	}

	public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
	{
		if (!renderer.ObjectRenderers.Contains<DirectiveHtmlRenderer>())
		{
			// Must be inserted before CodeBlockRenderer
			_ = renderer.ObjectRenderers.InsertBefore<CodeBlockRenderer>(new DirectiveHtmlRenderer());
		}

		_ = renderer.ObjectRenderers.Replace<HeadingRenderer>(new SectionedHeadingRenderer());

		_ = renderer.ObjectRenderers.Replace<HtmlTableRenderer>(new WrappedTableRenderer());
	}
}
