// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using Elastic.Markdown.Myst.Directives.Admonition;
using Elastic.Markdown.Myst.Directives.AgentSkill;
using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Myst.Directives.Button;
using Elastic.Markdown.Myst.Directives.Changelog;
using Elastic.Markdown.Myst.Directives.CliModifiers;
using Elastic.Markdown.Myst.Directives.CsvInclude;
using Elastic.Markdown.Myst.Directives.Hub;
using Elastic.Markdown.Myst.Directives.Image;
using Elastic.Markdown.Myst.Directives.Include;
using Elastic.Markdown.Myst.Directives.Listing;
using Elastic.Markdown.Myst.Directives.Math;
using Elastic.Markdown.Myst.Directives.PageCard;
using Elastic.Markdown.Myst.Directives.RelatedLearning;
using Elastic.Markdown.Myst.Directives.SchemaTree;
using Elastic.Markdown.Myst.Directives.Settings;
using Elastic.Markdown.Myst.Directives.Stepper;
using Elastic.Markdown.Myst.Directives.Storybook;
using Elastic.Markdown.Myst.Directives.SubPages;
using Elastic.Markdown.Myst.Directives.Table;
using Elastic.Markdown.Myst.Directives.Tabs;
using Elastic.Markdown.Myst.Directives.VectorSizing;
using Elastic.Markdown.Myst.Directives.Version;
using Elastic.Markdown.Myst.Directives.Wizard;
using Markdig.Parsers;
using Markdig.Syntax;
using static System.StringSplitOptions;

namespace Elastic.Markdown.Myst.Directives;

/// <summary>
/// The block parser for a <see cref="DirectiveBlock"/>.
/// </summary>
/// <seealso cref="FencedBlockParserBase{CustomContainer}" />
public class DirectiveBlockParser : FencedBlockParserBase<DirectiveBlock>
{
	/// <summary>
	/// Initializes a new instance of the <see cref="DirectiveBlockParser"/> class.
	/// </summary>
	public DirectiveBlockParser()
	{
		OpeningCharacters = [':', '`'];
		// We don't need a prefix
		InfoPrefix = null;
	}

	private static readonly string[] Admonitions = ["{important}", "{warning}", "{note}", "{tip}", "{admonition}"];

	private static readonly string[] VersionBlocks = ["{versionadded}", "{versionchanged}", "{versionremoved}", "{deprecated}"];

	private static readonly string[] CodeBlocks = ["{code}", "{code-block}", "{sourcecode}"];

	private static readonly FrozenDictionary<string, int> UnsupportedBlocks = new Dictionary<string, int>
	{
		{ "bibliography", 5 },
		{ "blockquote", 6 },
		{ "iframe", 14 },
		{ "list-table", 17 },
		{ "myst", 22 },
		{ "topic", 24 },
		{ "exercise", 30 },
		{ "solution", 31 },
		{ "toctree", 32 },
		{ "grid", 26 },
		{ "grid-item-card", 26 },
		{ "card", 25 },
		{ "aside", 4 },
		{ "margin", 4 },
		{ "sidebar", 4 },
		{ "code-cell", 8 },
		{ "attention", 3 },
		{ "caution", 3 },
		{ "danger", 3 },
		{ "error", 3 },
		{ "hint", 3 },
		{ "seealso", 3 },
		{ "csv-table", 33 }
	}.ToFrozenDictionary();

	private static readonly FrozenDictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> UnsupportedLookup = UnsupportedBlocks.GetAlternateLookup<ReadOnlySpan<char>>();

	protected override DirectiveBlock CreateFencedBlock(BlockProcessor processor)
	{
		var info = processor.Line.AsSpan();

		if (processor.Context is not ParserContext context)
			throw new Exception("Expected parser context to be of type ParserContext");

		var closingBracket = info.IndexOf('}');
		var directive = info[..closingBracket].Trim(['{', '}', '`', ':']);
		if (UnsupportedLookup.TryGetValue(directive, out var issueId))
			return new UnsupportedDirectiveBlock(this, directive.ToString(), issueId, context);

		if (info.IndexOf("{tab-set}") > 0)
			return new TabSetBlock(this, context);

		if (info.IndexOf("{tab-item}") > 0)
			return new TabItemBlock(this, context);

		if (info.IndexOf("{applies-switch}") > 0)
			return new AppliesSwitchBlock(this, context);

		if (info.IndexOf("{applies-item}") > 0)
			return new AppliesItemBlock(this, context);

		if (info.IndexOf("{dropdown}") > 0)
			return new DropdownBlock(this, context);

		if (info.IndexOf("{image}") > 0)
			return new ImageBlock(this, context);

		if (info.IndexOf("{carousel}") > 0)
			return new ImageCarouselBlock(this, context);

		if (info.IndexOf("{figure}") > 0)
			return new FigureBlock(this, context);

		if (info.IndexOf("{figure-md}") > 0)
			return new FigureBlock(this, context);

		if (info.IndexOf("{include}") > 0)
			return new IncludeBlock(this, context);

		if (info.IndexOf("{literalinclude}") > 0)
			return new LiteralIncludeBlock(this, context);

		if (info.IndexOf("{schema}") > 0)
			return new SchemaTreeBlock(this, context);

		if (info.IndexOf("{settings}") > 0)
			return new SettingsBlock(this, context);

		if (info.IndexOf("{csv-include}") > 0)
			return new CsvIncludeBlock(this, context);

		if (info.IndexOf("{changelog}") > 0)
			return new ChangelogBlock(this, context);

		if (info.IndexOf("{math}") > 0)
			return new MathBlock(this, context);

		if (info.IndexOf("{hero}") > 0)
			return new HeroBlock(this, context);

		if (info.IndexOf("{explore}") > 0)
			return new ExploreBlock(this, context);

		if (info.IndexOf("{card-group}") > 0)
			return new CardGroupBlock(this, context);

		if (info.IndexOf("{link-card}") > 0)
			return new LinkCardBlock(this, context);

		if (info.IndexOf("{get-started}") > 0)
			return new GetStartedBlock(this, context);

		if (info.IndexOf("{whats-new}") > 0)
			return new WhatsNewBlock(this, context);

		if (info.IndexOf("{on-this-page}") > 0)
			return new OnThisPageBlock(this, context);

		if (info.IndexOf("{agent-skill}") > 0)
			return new AgentSkillBlock(this, context);

		if (info.IndexOf("{cli-modifiers}") > 0)
			return new CliModifiersBlock(this, context);

		if (info.IndexOf("{storybook}") > 0)
			return new StorybookBlock(this, context);

		foreach (var admonition in Admonitions)
		{
			if (info.IndexOf(admonition) > 0)
				return new AdmonitionBlock(this, admonition[1..^1], context);
		}

		foreach (var version in VersionBlocks)
		{
			if (info.IndexOf(version) > 0)
				return new VersionBlock(this, version[1..^1], context);
		}

		if (info.IndexOf("{related-learning}") > 0)
			return new RelatedLearningBlock(this, context);

		if (info.IndexOf("{page-card}") > 0)
			return new PageCardBlock(this, context);

		if (info.IndexOf("{stepper}") > 0)
			return new StepperBlock(this, context);

		if (info.IndexOf("{step}") > 0)
			return new StepBlock(this, context);

		if (info.IndexOf("{button-group}") > 0)
			return new ButtonGroupBlock(this, context);

		if (info.IndexOf("{button}") > 0)
			return new ButtonBlock(this, context);

		if (info.IndexOf("{vector-sizing-calculator}") > 0)
			return new VectorSizingBlock(this, context);

		if (info.IndexOf("{wizard}") > 0)
			return new WizardBlock(this, context);

		if (info.IndexOf("{list-sub-pages}") > 0)
			return new ListSubPagesBlock(this, context);

		if (info.IndexOf("{listing}") > 0)
			return new ListingBlock(this, context);

		if (info.IndexOf("{table}") > 0)
			return new TableDirectiveBlock(this, context);

		return new UnknownDirectiveBlock(this, info.ToString(), context);
	}

	public override bool Close(BlockProcessor processor, Block block)
	{
		if (block is DirectiveBlock directiveBlock)
			directiveBlock.FinalizeAndValidate(processor.GetContext());

		return base.Close(processor, block);
	}

	public override BlockState TryOpen(BlockProcessor processor)
	{
		if (processor.Context is not ParserContext)
			throw new Exception("Expected parser context to be of type ParserContext");

		// We expect no indentation for a fenced code block.
		if (processor.IsCodeIndent)
			return BlockState.None;

		var line = processor.Line;

		foreach (var code in CodeBlocks)
		{
			if (line.IndexOf(code) > 0)
				return BlockState.None;
		}

		if (line.IndexOf("{") <= -1)
			return BlockState.None;

		if (line.IndexOf("}") == -1)
			return BlockState.None;

		var span = line.AsSpan();
		var lastIndent = System.Math.Max(span.LastIndexOf("`"), span.LastIndexOf(":"));
		var startApplies = span.IndexOf("{applies_to}");
		var startOpen = span.IndexOf("{");
		if (startOpen > lastIndent + 1 || startApplies != -1)
			return BlockState.None;

		return base.TryOpen(processor);
	}

	public override BlockState TryContinue(BlockProcessor processor, Block block)
	{
		var line = processor.Line.AsSpan();

		if (!line.StartsWith(":"))
			return base.TryContinue(processor, block);

		if (line.StartsWith(":::"))
			return base.TryContinue(processor, block);

		if (block is not DirectiveBlock directiveBlock)
			return base.TryContinue(processor, block);

		// Option lines belong to a nested directive, not this ancestor. A list or quote can
		// sit between them, so search the child tree, not only LastChild (see
		// https://github.com/elastic/docs-builder/issues/4540). Do not use IsOpen: Markdig
		// sets every opened block to closed before it runs TryContinue from the outside in.
		if (HasNestedDirective(directiveBlock))
			return base.TryContinue(processor, block);

		var tokens = line.ToString().Split(':', 2, RemoveEmptyEntries | TrimEntries);
		if (tokens.Length < 1)
			return base.TryContinue(processor, block);

		var name = tokens[0];
		var data = tokens.Length > 1 ? tokens[1] : string.Empty;

		directiveBlock.AddProperty(name, data);

		return BlockState.Continue;
	}

	private static bool HasNestedDirective(ContainerBlock block)
	{
		foreach (var child in block)
		{
			if (child is DirectiveBlock)
				return true;
			if (child is ContainerBlock container && HasNestedDirective(container))
				return true;
		}

		return false;
	}
}
