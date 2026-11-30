// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using Elastic.Documentation.Extensions;
using Elastic.Markdown.Helpers;
using Elastic.Markdown.Myst.CodeBlocks;
using Elastic.Markdown.Myst.Directives;
using Elastic.Markdown.Myst.Directives.Admonition;
using Elastic.Markdown.Myst.Directives.AgentSkill;
using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Myst.Directives.AppliesTo;
using Elastic.Markdown.Myst.Directives.Contributors;
using Elastic.Markdown.Myst.Directives.CsvInclude;
using Elastic.Markdown.Myst.Directives.Hub;
using Elastic.Markdown.Myst.Directives.Image;
using Elastic.Markdown.Myst.Directives.Include;
using Elastic.Markdown.Myst.Directives.Math;
using Elastic.Markdown.Myst.Directives.RelatedLearning;
using Elastic.Markdown.Myst.Directives.Settings;
using Elastic.Markdown.Myst.Directives.Storybook;
using Markdig.Extensions.DefinitionLists;
using Markdig.Extensions.Tables;
using Markdig.Extensions.Yaml;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SharpYaml;
using CodeBlock = Markdig.Syntax.CodeBlock;

namespace Elastic.Markdown.Myst.Renderers.LlmMarkdown;

public static class LlmRenderingHelpers
{
	public static void RenderBlockWithIndentation(LlmMarkdownRenderer renderer, MarkdownObject block, string indentation = "  ")
	{
		var content = DocumentationObjectPoolProvider.UseLlmMarkdownRenderer(renderer.BuildContext, renderer.LinkUrlRewriter, block, static (
			tmpRenderer,
			obj
		) =>
		{
			_ = tmpRenderer.Render(obj);
		});

		if (string.IsNullOrEmpty(content))
			return;
		var lines = content.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
		foreach (var line in lines)
		{
			renderer.Write(indentation);
			renderer.WriteLine(line);
		}
	}

	/// <summary>
	/// Converts relative URLs to absolute URLs using BuildContext.CanonicalBaseUrl for better LLM consumption.
	/// Also converts localhost URLs to canonical URLs.
	/// </summary>
	public static string? MakeAbsoluteUrl(LlmMarkdownRenderer renderer, string? url)
	{
		if (renderer.BuildContext.CanonicalBaseUrl == null)
			return url;

		// Convert localhost URLs to canonical URLs for LLM consumption
		if (!string.IsNullOrEmpty(url) && url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase))
		{
			if (
				Uri.TryCreate(url, UriKind.Absolute, out var localhostUri)
				&& localhostUri.AbsolutePath.StartsWith("/docs/", StringComparison.Ordinal)
			)
			{
				// Replace localhost with canonical base URL
				var canonicalUrl = new Uri(renderer.BuildContext.CanonicalBaseUrl, localhostUri.AbsolutePath);
				return canonicalUrl.ToString();
			}
		}

		return MakeAbsoluteUrl(renderer.BuildContext.CanonicalBaseUrl, url);
	}

	/// <summary>
	/// Converts relative URLs to absolute URLs for LLM consumption
	/// </summary>
	public static string? MakeAbsoluteUrl(Uri? baseUri, string? url) => UrlPath.MakeAbsolute(baseUri, url);

	/// <summary>
	/// Renders a markdown table from a list of rows (each row is a list of cell values).
	/// The first row is treated as the header row.
	/// </summary>
	public static void RenderMarkdownTable(LlmMarkdownRenderer renderer, IReadOnlyList<IReadOnlyList<string>> rows, int? maxColumns = null)
	{
		if (rows.Count == 0)
			return;

		// Determine column count
		var columnCount = rows.Max(r => r.Count);
		if (maxColumns.HasValue)
			columnCount = Math.Min(columnCount, maxColumns.Value);

		// Calculate column widths for better alignment
		var columnWidths = CalculateColumnWidths(rows, columnCount);

		// Render header row (first row)
		RenderTableRow(renderer, rows[0], columnWidths, columnCount);

		// Render separator row
		renderer.Write("|");
		for (var i = 0; i < columnCount; i++)
		{
			renderer.Write(new string('-', columnWidths[i] + 2));
			renderer.Write("|");
		}
		renderer.WriteLine();

		// Render data rows
		foreach (var row in rows.Skip(1))
			RenderTableRow(renderer, row, columnWidths, columnCount);
	}

	private static int[] CalculateColumnWidths(IReadOnlyList<IReadOnlyList<string>> rows, int columnCount)
	{
		var widths = new int[columnCount];
		foreach (var row in rows)
		{
			for (var i = 0; i < Math.Min(row.Count, columnCount); i++)
				widths[i] = Math.Max(widths[i], row[i].Length);
		}

		// Ensure minimum width for separator
		for (var i = 0; i < widths.Length; i++)
			widths[i] = Math.Max(widths[i], 3);

		return widths;
	}

	private static void RenderTableRow(LlmMarkdownRenderer renderer, IReadOnlyList<string> row, int[] columnWidths, int columnCount)
	{
		renderer.Write("|");
		for (var i = 0; i < columnCount; i++)
		{
			renderer.Write(" ");
			var cellValue = i < row.Count ? row[i] : "";
			renderer.Write(cellValue.PadRight(columnWidths[i]));
			renderer.Write(" |");
		}
		renderer.WriteLine();
	}
}

/// <summary>
/// Skips rendering YAML frontmatter blocks to prevent them from appearing as visible content in LLM output
/// </summary>
public class LlmYamlFrontMatterRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, YamlFrontMatterBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, YamlFrontMatterBlock obj)
	{
		// Intentionally skip rendering YAML frontmatter - it should not appear in LLM output
		// The frontmatter content is currently handled in LlmMarkdownExporter.cs
		// TODO: Handle YAML frontmatter in LLM output here
	}
}

public class LlmHeadingRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, HeadingBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, HeadingBlock obj)
	{
		renderer.EnsureBlockSpacing();
		renderer.WriteLine();
		renderer.Write(new string('#', obj.Level));
		renderer.Write(" ");
		if (obj.Inline is not null)
			renderer.WriteChildren(obj.Inline);
	}
}

public class LlmParagraphRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, ParagraphBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, ParagraphBlock obj)
	{
		// Only add newline if the paragraph is not within an element
		if (obj.Parent is MarkdownDocument)
			renderer.EnsureBlockSpacing();
		renderer.WriteLeafInline(obj);
		renderer.EnsureLine();
	}
}

public class LlmEnhancedCodeBlockRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, EnhancedCodeBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, EnhancedCodeBlock obj)
	{
		// Handle AppliesToDirective specially - render as human-readable text
		if (obj is AppliesToDirective appliesToDirective)
		{
			WriteAppliesToDirective(renderer, appliesToDirective);
			return;
		}

		if (obj is ContributorsBlock contributorsBlock)
		{
			WriteContributorsBlock(renderer, contributorsBlock);
			return;
		}

		renderer.EnsureBlockSpacing();
		if (!string.IsNullOrEmpty(obj.Caption))
		{
			renderer.Write("<!-- Caption: ");
			renderer.Write(obj.Caption);
			renderer.WriteLine(" -->");
		}

		renderer.Write("```");
		// The parser relabels console blocks as json for highlighting; request lines make them console again.
		renderer.Write(obj.ApiSegments.Count > 0 ? "console" : obj.Language);
		renderer.WriteLine();
		foreach (var line in obj.TextLines())
		{
			renderer.Write(line);
			renderer.WriteLine();
		}

		renderer.WriteLine("```");
	}

	private static void WriteAppliesToDirective(LlmMarkdownRenderer renderer, AppliesToDirective directive)
	{
		if (directive.AppliesTo is null)
			return;

		if (
			Elastic
				.Markdown
				.Myst
				.AppliesTo
				.MarkdownApplicabilitySummary
				.ForTag(directive.AppliesTo, renderer.BuildContext.VersionsConfiguration, directive) is { } summary
		)
		{
			renderer.EnsureBlockSpacing();
			renderer.WriteLine("<applies-to>");
			foreach (var detail in summary.Details)
			{
				renderer.Write("  - ");
				renderer.WriteLine(detail.Text);
			}
			renderer.WriteLine("</applies-to>");
			return;
		}

		var appliesText = LlmApplicabilityHelper.RenderForLlm(
			directive.AppliesTo,
			renderer.BuildContext.VersionsConfiguration,
			useInlineTag: false
		);

		if (string.IsNullOrEmpty(appliesText))
			return;

		renderer.EnsureBlockSpacing();
		renderer.WriteLine("<applies-to>");

		// Split by comma and render each as a list item
		var items = appliesText.Split(", ");
		foreach (var item in items)
		{
			renderer.Write("  - ");
			renderer.WriteLine(item);
		}

		renderer.WriteLine("</applies-to>");
	}

	private static void WriteContributorsBlock(LlmMarkdownRenderer renderer, ContributorsBlock block)
	{
		renderer.EnsureBlockSpacing();
		renderer.WriteLine("<contributors>");

		foreach (var contributor in block.Contributors)
		{
			renderer.Write("  - **");
			renderer.Write(contributor.Name);
			renderer.Write("**");
			if (!string.IsNullOrEmpty(contributor.Title))
			{
				renderer.Write(", ");
				renderer.Write(contributor.Title);
			}
			if (!string.IsNullOrEmpty(contributor.Location))
			{
				renderer.Write(" (");
				renderer.Write(contributor.Location);
				renderer.Write(")");
			}
			if (!string.IsNullOrEmpty(contributor.ProfileUrl))
			{
				renderer.Write(" — [GitHub](");
				renderer.Write(contributor.ProfileUrl);
				renderer.Write(")");
			}
			renderer.WriteLine();
		}

		renderer.WriteLine("</contributors>");
		renderer.EnsureLine();
	}
}

/// <summary>
/// Renders lists as standard CommonMark lists using trivia information to preserve original indentation
/// </summary>
public class LlmListRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, ListBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, ListBlock listBlock)
	{
		var isNestedList = listBlock.Parent is ListItemBlock;

		// Every item of a nested list is indented to the content column of its parent item(s)
		var baseIndent = CalculateNestedIndentation(listBlock);

		// Top-level lists need block spacing before them
		if (!isNestedList)
			renderer.EnsureBlockSpacing();

		var isOrdered = listBlock.IsOrdered;
		var itemIndex = listBlock.IsOrdered && int.TryParse(listBlock.DefaultOrderedStart, out var startIndex) ? startIndex : 1;

		var items = listBlock.Cast<ListItemBlock>().ToArray();
		foreach (var item in items)
		{
			// A list that opens its parent item ("- - a") continues the parent's marker line instead of indenting
			if (!(isNestedList && !renderer.IsAtLineStart && item == items[0]))
				renderer.Write(baseIndent);
			renderer.Write(isOrdered ? $"{itemIndex}. " : "- ");
			for (var blockIndex = 0; blockIndex < item.Count; blockIndex++)
			{
				var block = item[blockIndex];
				if (blockIndex > 0)
				{
					renderer.EnsureLine();
					// Nested lists write their own indentation on every item
					if (block is not ListBlock)
						renderer.Write(GetContinuationIndent(baseIndent, isOrdered));
				}
				RenderBlockWithIndentation(renderer, block, baseIndent, isOrdered);
			}
			renderer.EnsureLine();
			if (isOrdered)
				itemIndex++;
		}
	}

	private static string GetContinuationIndent(string baseIndent, bool isOrdered) => baseIndent + new string(' ', isOrdered ? 3 : 2);

	private static void RenderBlockWithIndentation(LlmMarkdownRenderer renderer, Block block, string baseIndent, bool isOrdered)
	{
		// Nested lists render in same context to preserve indentation
		if (block is ListBlock)
		{
			_ = renderer.Render(block);
			return;
		}

		// Render other blocks in separate context and re-indent each line
		var blockOutput = DocumentationObjectPoolProvider.UseLlmMarkdownRenderer(renderer.BuildContext, renderer.LinkUrlRewriter, block, static (
			tmpRenderer,
			obj
		) =>
		{
			_ = tmpRenderer.Render(obj);
		});

		var continuationIndent = GetContinuationIndent(baseIndent, isOrdered);
		var lines = blockOutput.Split('\n');

		for (var i = 0; i < lines.Length; i++)
		{
			var line = lines[i];
			if (i == 0)
				renderer.Write(line);
			else if (!string.IsNullOrWhiteSpace(line))
			{
				renderer.WriteLine();
				renderer.Write(continuationIndent);
				renderer.Write(block is CodeBlock or AppliesSwitchBlock { DisplayAsList: true } ? line : line.TrimStart());
			}
			else if (i < lines.Length - 1)
				renderer.WriteLine();
		}
	}

	/// <summary>
	/// Calculates the proper indentation for a nested list by traversing up the parent chain
	/// and accounting for parent list marker widths
	/// Used as fallback when trivia information is not available
	/// </summary>
	private static string CalculateNestedIndentation(ListBlock listBlock)
	{
		var indentation = "";
		var parent = listBlock.Parent;
		while (parent is not null and not AppliesItemBlock { Parent: AppliesSwitchBlock { DisplayAsList: true } })
		{
			if (parent is ListItemBlock { Parent: ListBlock parentList })
			{
				var markerWidth = parentList.IsOrdered ? 3 : 2; // Default widths
				indentation = new string(' ', markerWidth) + indentation;
			}

			parent = parent.Parent;
		}

		return indentation;
	}
}

/// <summary>
/// Renders quote blocks as standard CommonMark blockquotes
/// </summary>
public class LlmQuoteBlockRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, QuoteBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, QuoteBlock obj)
	{
		foreach (var block in obj)
		{
			renderer.Writer.Write("> ");
			_ = renderer.Render(block);
		}

		renderer.EnsureLine();
	}
}

public class LlmThematicBreakRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, ThematicBreakBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, ThematicBreakBlock obj)
	{
		renderer.EnsureBlockSpacing();
		renderer.Writer.WriteLine("---");
		renderer.EnsureLine();
	}
}

/// <summary>
/// Renders tables as standard CommonMark tables with improved formatting for readability
/// </summary>
public class LlmTableRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, Table>
{
	protected override void Write(LlmMarkdownRenderer renderer, Table table)
	{
		renderer.EnsureBlockSpacing();
		renderer.Writer.WriteLine();

		if (table.Count == 0)
			return;

		// Convert Table to list of string arrays for shared rendering
		var rows = table
			.Cast<TableRow>()
			.Select(row => row.Cast<TableCell>().Select(cell => RenderTableCellContent(renderer, cell)).ToArray() as IReadOnlyList<string>)
			.ToList();

		LlmRenderingHelpers.RenderMarkdownTable(renderer, rows);
	}

	/// <summary>
	/// Renders the inline content of a table cell to plain text
	/// </summary>
	private static string RenderTableCellContent(LlmMarkdownRenderer renderer, TableCell cell) =>
		DocumentationObjectPoolProvider.UseLlmMarkdownRenderer(renderer.BuildContext, renderer.LinkUrlRewriter, cell, static (
			tmpRenderer,
			c
		) =>
		{
			// Render the cell's child blocks (e.g., ParagraphBlock) which properly
			// handles the inline hierarchy without duplicating nested inline content
			tmpRenderer.WriteChildren(c);
		}).Trim();
}

public class LlmDirectiveRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, DirectiveBlock>
{
	protected override void Write(LlmMarkdownRenderer renderer, DirectiveBlock obj)
	{
		switch (obj)
		{
			case AppliesSwitchBlock { DisplayAsList: true } appliesSwitch:
				WriteAppliesList(renderer, appliesSwitch);
				return;
			case ImageBlock imageBlock:
				WriteImageBlock(renderer, imageBlock);
				return;
			case IncludeBlock includeBlock:
				WriteIncludeBlock(renderer, includeBlock);
				return;
			case SettingsBlock settingsBlock:
				WriteSettingsBlock(renderer, settingsBlock);
				return;
			case MathBlock mathBlock:
				WriteMathBlock(renderer, mathBlock);
				return;
			case CsvIncludeBlock csvIncludeBlock:
				WriteCsvIncludeBlock(renderer, csvIncludeBlock);
				return;
			case AgentSkillBlock agentSkillBlock:
				WriteAgentSkillBlock(renderer, agentSkillBlock);
				return;
			case StorybookBlock storybookBlock:
				WriteStorybookBlock(renderer, storybookBlock);
				return;
			case HeroBlock heroBlock:
				WriteHeroBlock(renderer, heroBlock);
				return;
			case OnThisPageBlock:
				// The export already carries every section as a heading, so a row of links to them adds nothing.
				return;
			case ExploreBlock exploreBlock:
				WriteExploreBlock(renderer, exploreBlock);
				return;
			case CardGroupBlock cardGroupBlock:
				WriteCardGroupBlock(renderer, cardGroupBlock);
				return;
			case LinkCardBlock linkCardBlock:
				WriteLinkCardBlock(renderer, linkCardBlock);
				return;
			case GetStartedBlock getStartedBlock:
				WriteGetStartedBlock(renderer, getStartedBlock);
				return;
			case WhatsNewBlock whatsNewBlock:
				WriteWhatsNewBlock(renderer, whatsNewBlock);
				return;
			case RelatedLearningBlock relatedLearningBlock:
				WriteRelatedLearningBlock(renderer, relatedLearningBlock);
				return;
		}

		// Ensure single empty line before directive
		renderer.EnsureBlockSpacing();

		// Convert directive to structured comment that LLMs can understand
		renderer.Writer.Write("<");
		renderer.Writer.Write(obj.Directive);

		switch (obj)
		{
			case AdmonitionBlock when obj.Directive is "note" or "tip" or "warning" or "important":
				// skip for these directives
				// otherwise it will render as <note title="Note">
				break;
			case IBlockTitle titledBlock:
				renderer.Writer.Write($" title=\"{titledBlock.Title}\"");
				break;
		}

		switch (obj)
		{
			case IBlockAppliesTo appliesBlock when appliesBlock.AppliesTo is not null:
				var appliesText = LlmApplicabilityHelper.RenderForLlm(
					appliesBlock.AppliesTo,
					renderer.BuildContext.VersionsConfiguration,
					useInlineTag: false,
					element: obj
				);
				if (!string.IsNullOrEmpty(appliesText))
					renderer.Writer.Write($" applies-to=\"{appliesText}\"");
				break;
		}

		renderer.WriteLine(">");
		renderer.EnsureLine();

		// Render directive content as regular markdown with indentation
		WriteChildrenWithIndentation(renderer, obj, "  ");

		// Add clear end marker
		renderer.EnsureLine();
		renderer.Writer.Write("</");
		renderer.Writer.Write(obj.Directive);
		renderer.Writer.WriteLine(">");
		renderer.EnsureLine();
	}

	// A hub page carries no body prose, so without this the export is an empty shell. The title is
	// not written here: it becomes the page title, and LlmMarkdownExporter already emits that as
	// the H1. Writing it again would duplicate the heading.
	private static void WriteHeroBlock(LlmMarkdownRenderer renderer, HeroBlock heroBlock)
	{
		renderer.EnsureBlockSpacing();

		if (!string.IsNullOrEmpty(heroBlock.Description))
		{
			renderer.WriteLine(heroBlock.Description);
			renderer.EnsureLine();
		}

		WriteHeroAction(renderer, heroBlock.PrimaryActionLabel, heroBlock.PrimaryActionUrl);
		WriteHeroAction(renderer, heroBlock.SecondaryActionLabel, heroBlock.SecondaryActionUrl);
		WriteHeroAction(renderer, heroBlock.TertiaryActionLabel, heroBlock.TertiaryActionUrl);
		renderer.EnsureLine();
	}

	// Dated highlights, so the export keeps the date and tag alongside each title. A reader
	// asking "what changed recently in X" wants exactly this list.
	private static void WriteWhatsNewBlock(LlmMarkdownRenderer renderer, WhatsNewBlock block)
	{
		var data = block.Data;
		renderer.EnsureBlockSpacing();

		if (!string.IsNullOrEmpty(data.Title))
		{
			renderer.WriteLine($"## {data.Title}");
			renderer.EnsureLine();
		}
		if (!string.IsNullOrEmpty(data.Intro))
		{
			renderer.WriteLine(data.Intro);
			renderer.EnsureLine();
		}

		foreach (var link in data.ReleaseLinks)
			WriteHeroAction(renderer, link.Label, link.Url);

		foreach (var item in data.Items)
			WriteWhatsNewItem(renderer, item);

		if (data.UpgradeLink is { } upgrade)
			WriteHeroAction(renderer, upgrade.Label, upgrade.Url);

		renderer.EnsureLine();
	}

	private static void WriteWhatsNewItem(LlmMarkdownRenderer renderer, WhatsNewItem item)
	{
		if (string.IsNullOrEmpty(item.Title))
			return;

		renderer.EnsureLine();
		var title = string.IsNullOrEmpty(item.Link) ? item.Title : $"[{item.Title}]({HubLinkForLlm(renderer, item.Link)})";

		var meta = new List<string>(2);
		if (!string.IsNullOrEmpty(item.Date))
			meta.Add(item.Date);
		if (!string.IsNullOrEmpty(item.Tag))
			meta.Add(item.Tag);

		renderer.WriteLine(meta.Count > 0 ? $"- {title} ({string.Join(", ", meta)})" : $"- {title}");
		if (!string.IsNullOrEmpty(item.Description))
			renderer.WriteLine($"  {item.Description}");
	}

	// The onboarding path is a sequence, so it exports as an ordered list. Options under a step
	// become sub-items, each with its command or its link.
	private static void WriteGetStartedBlock(LlmMarkdownRenderer renderer, GetStartedBlock block)
	{
		var data = block.Data;
		renderer.EnsureBlockSpacing();

		if (!string.IsNullOrEmpty(data.Title))
		{
			renderer.WriteLine($"## {data.Title}");
			renderer.EnsureLine();
		}
		if (!string.IsNullOrEmpty(data.Intro))
		{
			renderer.WriteLine(data.Intro);
			renderer.EnsureLine();
		}

		for (var i = 0; i < data.Steps.Length; i++)
			WriteGetStartedStep(renderer, data.Steps[i], i + 1);

		renderer.EnsureLine();
	}

	private static void WriteGetStartedStep(LlmMarkdownRenderer renderer, GetStartedStep step, int number)
	{
		renderer.EnsureLine();
		var title = string.IsNullOrEmpty(step.Link) ? step.Title : $"[{step.Title}]({HubLinkForLlm(renderer, step.Link)})";
		renderer.WriteLine($"{number}. {title}");

		if (!string.IsNullOrEmpty(step.Description))
			renderer.WriteLine($"   {step.Description}");

		foreach (var option in step.Options)
		{
			renderer.WriteLine($"   - {option.Label}: {option.Description}");
			if (!string.IsNullOrEmpty(option.Code))
				renderer.WriteLine($"     `{option.Code}`");
			if (!string.IsNullOrEmpty(option.Url))
				renderer.WriteLine($"     [{option.UrlLabel ?? "Get started"}]({HubLinkForLlm(renderer, option.Url)})");
		}
	}

	// The curated grouping of links is what a hub page is for, so the export keeps the whole
	// structure: each section becomes a heading and each card a titled link list.
	private static void WriteExploreBlock(LlmMarkdownRenderer renderer, ExploreBlock block)
	{
		renderer.EnsureBlockSpacing();
		if (!string.IsNullOrEmpty(block.Title))
		{
			renderer.WriteLine($"{new string('#', block.Level)} {block.Title}");
			renderer.EnsureLine();
		}
		if (!string.IsNullOrEmpty(block.Intro))
		{
			renderer.WriteLine(block.Intro);
			renderer.EnsureLine();
		}
		renderer.WriteChildren(block);
	}

	private static void WriteCardGroupBlock(LlmMarkdownRenderer renderer, CardGroupBlock block)
	{
		renderer.EnsureBlockSpacing();
		if (!string.IsNullOrEmpty(block.Title))
		{
			// Inside {explore}, the heading sits one level below the section title.
			var level = (HubExplore.FindAncestor(block)?.Level ?? 2) + 1;
			renderer.WriteLine($"{new string('#', level)} {block.Title}");
			renderer.EnsureLine();
		}
		if (!string.IsNullOrEmpty(block.Intro))
		{
			renderer.WriteLine(block.Intro);
			renderer.EnsureLine();
		}
		renderer.WriteChildren(block);
	}

	private static void WriteLinkCardBlock(LlmMarkdownRenderer renderer, LinkCardBlock block)
	{
		var data = block.Data;
		renderer.EnsureBlockSpacing();

		if (!string.IsNullOrEmpty(data.Title))
		{
			var heading = string.IsNullOrEmpty(data.Link) ? data.Title : $"[{data.Title}]({HubLinkForLlm(renderer, data.Link)})";
			var level = (HubExplore.FindAncestor(block)?.Level ?? 2) + 2;
			renderer.WriteLine($"{new string('#', level)} {heading}");
			renderer.EnsureLine();
		}

		// The description is hidden in column mode, but the export is not laid out, so it is
		// always useful context here.
		if (!string.IsNullOrEmpty(data.Description))
		{
			renderer.WriteLine(data.Description);
			renderer.EnsureLine();
		}

		foreach (var link in data.Links)
			WriteHeroAction(renderer, link.Label, link.Url);

		renderer.EnsureLine();
	}

	// Also used for card links: the shape is the same, a labelled link on its own line.
	private static void WriteHeroAction(LlmMarkdownRenderer renderer, string? label, string? url)
	{
		if (string.IsNullOrEmpty(label) || string.IsNullOrEmpty(url))
			return;
		renderer.WriteLine($"- [{label}]({HubLinkForLlm(renderer, url)})");
	}

	private static void WriteRelatedLearningBlock(LlmMarkdownRenderer renderer, RelatedLearningBlock block)
	{
		if (block.Items.Count == 0)
			return;

		renderer.EnsureBlockSpacing();
		renderer.WriteLine($"## {block.Heading}");
		renderer.EnsureLine();
		foreach (var item in block.Items)
			renderer.WriteLine($"- [{item.Title}]({item.Url})");
		renderer.EnsureLine();
	}

	// Hub links are authored as markdown paths. Strip the extension so the export matches how
	// inline links render. The site path prefix is not applied: MakeAbsoluteUrl resolves against
	// the canonical base URL instead.
	private static string? HubLinkForLlm(LlmMarkdownRenderer renderer, string? url) =>
		LlmRenderingHelpers.MakeAbsoluteUrl(renderer, DirectiveLinkValidator.ToHref(url, null));

	private static void WriteImageBlock(LlmMarkdownRenderer renderer, ImageBlock imageBlock)
	{
		renderer.EnsureBlockSpacing();

		// Make image URL absolute for better LLM consumption
		var absoluteImageUrl = LlmRenderingHelpers.MakeAbsoluteUrl(renderer, imageBlock.ImageUrl);
		renderer.WriteLine($"![{imageBlock.Alt}]({absoluteImageUrl})");
		renderer.EnsureLine();
	}

	private void WriteIncludeBlock(LlmMarkdownRenderer renderer, IncludeBlock block)
	{
		if (!block.Found || block.IncludePath is null)
		{
			renderer.BuildContext.Collector.EmitError(block.IncludePath ?? string.Empty, "File not found or invalid path");
			return;
		}

		renderer.EnsureLine();

		// Get the file content
		var snippet = block.Build.ReadFileSystem.FileInfo.New(block.IncludePath);
		if (!snippet.Exists)
		{
			renderer.BuildContext.Collector.EmitError(block.IncludePath ?? string.Empty, "File not found or invalid path");
			return;
		}

		// Handle differently based on whether it's a literal include or regular include
		if (block.Literal)
		{
			// For literal includes, output the content as a code block
			// Read the file content
			var content = block.Build.ReadFileSystem.File.ReadAllText(block.IncludePath);
			renderer.Write("```");
			if (!string.IsNullOrEmpty(block.Language))
				renderer.Write(block.Language);
			renderer.WriteLine();
			renderer.Write(content);
			renderer.WriteLine();
			renderer.WriteLine("```");
		}
		else
		{
			try
			{
				_ = renderer.Render(block.ParseSnippet());
			}
			catch (Exception ex)
			{
				renderer.BuildContext.Collector.EmitError(block.IncludePath ?? string.Empty, "Failed to parse included content", ex);
			}
		}

		renderer.EnsureLine();
	}

	private void WriteSettingsBlock(LlmMarkdownRenderer renderer, SettingsBlock block)
	{
		if (!block.Found || block.IncludePath is null)
		{
			var path = block.IncludePath ?? "(no path specified)";
			renderer
				.BuildContext
				.Collector
				.EmitError(
					block.IncludePath ?? string.Empty,
					$"Settings directive error: Could not resolve path '{path}'. Ensure the file exists and the path is correct."
				);
			return;
		}

		var file = block.Build.ReadFileSystem.FileInfo.New(block.IncludePath);

		// Check if file exists before attempting to read
		if (!file.Exists)
		{
			renderer
				.BuildContext
				.Collector
				.EmitError(
					block.IncludePath,
					$"Settings file not found: '{block.IncludePath}' does not exist. Check that the file path is correct and the file has been committed to the repository."
				);
			return;
		}

		YamlSettings? settings;
		try
		{
			var yaml = file.FileSystem.File.ReadAllText(file.FullName);
			SettingsBlock.CollectSubstitutionUsageFromYaml(yaml, block.Context.Build);
			settings = SettingsBlock.PrepareSettingsForRendering(
				YamlSerialization.Deserialize<YamlSettings>(yaml, block.Context.Build.ProductsConfiguration),
				block.Context
			);
		}
		catch (FileNotFoundException e)
		{
			renderer
				.BuildContext
				.Collector
				.EmitError(
					block.IncludePath,
					$"Settings file not found: Unable to read '{block.IncludePath}'. The file may have been moved or deleted.",
					e
				);
			return;
		}
		catch (DirectoryNotFoundException e)
		{
			renderer
				.BuildContext
				.Collector
				.EmitError(
					block.IncludePath,
					$"Settings directory not found: The directory containing '{block.IncludePath}' does not exist. Check that the path is correct.",
					e
				);
			return;
		}
		catch (YamlException e)
		{
			renderer
				.BuildContext
				.Collector
				.EmitError(
					block.IncludePath,
					$"Invalid YAML in settings file: '{block.IncludePath}' contains invalid YAML syntax. Please check the file format matches the expected settings structure (groups, settings, etc.).",
					e.InnerException ?? e
				);
			return;
		}
		catch (Exception e)
		{
			renderer
				.BuildContext
				.Collector
				.EmitError(
					block.IncludePath,
					$"Failed to process settings file: Unable to parse '{block.IncludePath}'. Error: {e.Message}",
					e
				);
			return;
		}

		renderer.EnsureBlockSpacing();

		RenderSettingsMarkdownSnippet(renderer, block, settings.PageDescription, settings.Product);
		RenderAdmonitionSnippet(renderer, block, "note", settings.Note, product: settings.Product);

		var groupHeadingLevel = Math.Clamp(block.GroupHeadingLevel, 1, 6);
		var groupHeadingPrefix = new string('#', groupHeadingLevel) + " ";

		foreach (var group in settings.Groups)
		{
			renderer.WriteLine();
			renderer.Write(groupHeadingPrefix);
			renderer.WriteLine(group.Name ?? string.Empty);
			RenderSettingsMarkdownSnippet(renderer, block, group.Description, settings.Product);
			RenderAdmonitionSnippet(renderer, block, "note", group.Note, product: settings.Product);
			RenderSettingsMarkdownSnippet(renderer, block, group.Example, settings.Product);
			renderer.WriteLine("<definitions>");

			foreach (var setting in group.Settings)
				RenderSetting(renderer, block, setting, parentName: null, inheritedAppliesTo: null, settings.Product);

			renderer.WriteLine("</definitions>");
		}

		renderer.EnsureLine();
	}

	private static void RenderSetting(
		LlmMarkdownRenderer renderer,
		SettingsBlock block,
		Setting setting,
		string? parentName,
		Elastic.Documentation.AppliesTo.ApplicableTo? inheritedAppliesTo,
		string? product
	)
	{
		var displayName = SettingsViewModel.ComposeSettingName(parentName, setting.Name);
		var appliesTo = setting.ResolveAppliesTo(inheritedAppliesTo);
		var stackAvailability = LlmApplicabilityHelper.RenderStackRowForLlm(
			appliesTo,
			renderer.BuildContext.VersionsConfiguration,
			useInlineTag: false
		);
		var supportedOn = LlmApplicabilityHelper.RenderSupportedOnRowForLlm(
			appliesTo,
			renderer.BuildContext.VersionsConfiguration,
			useInlineTag: false
		);
		var showSupportedOn = appliesTo is not null && appliesTo != Documentation.AppliesTo.ApplicableTo.All;

		renderer.WriteLine("  <definition term=\"" + WebUtility.HtmlEncode(displayName) + "\">");
		if (!string.IsNullOrEmpty(stackAvailability))
			renderer.WriteLine("    <stack-availability>" + stackAvailability + "</stack-availability>");
		if (showSupportedOn && !string.IsNullOrEmpty(supportedOn))
			renderer.WriteLine("    <supported-on>" + supportedOn + "</supported-on>");

		RenderSettingsMarkdownSnippet(renderer, block, setting.Description, product);

		if (!string.IsNullOrWhiteSpace(setting.Datatype))
			renderer.WriteLine($"Datatype: `{setting.Datatype}`");
		var defaultDisplay = SettingDisplay.FormatDefault(setting.Default);
		if (!string.IsNullOrWhiteSpace(defaultDisplay))
			renderer.WriteLine($"Default: `{defaultDisplay}`");

		if (setting.Options is { Length: > 0 })
		{
			renderer.WriteLine("Options:");
			foreach (var option in setting.Options)
			{
				var optionLabel = string.IsNullOrWhiteSpace(option.Option) ? "value" : $"`{option.Option}`";
				if (string.IsNullOrWhiteSpace(option.Description))
					renderer.WriteLine($"- {optionLabel}");
				else
					renderer.WriteLine($"- {optionLabel}: {option.Description}");
			}
		}

		RenderAdmonitionSnippet(renderer, block, "note", setting.Note, product: product);
		RenderAdmonitionSnippet(renderer, block, "tip", setting.Tip, product: product);
		RenderAdmonitionSnippet(renderer, block, "warning", setting.Warning, product: product);
		RenderAdmonitionSnippet(renderer, block, "important", setting.Important, product: product);
		RenderAdmonitionSnippet(renderer, block, "admonition", setting.DeprecationDetails, "Deprecation details", product);

		RenderSettingsMarkdownSnippet(renderer, block, setting.Example, product);

		renderer.WriteLine("  </definition>");

		foreach (var child in setting.Settings)
			RenderSetting(renderer, block, child, displayName, appliesTo, product);
	}

	private static void RenderAdmonitionSnippet(
		LlmMarkdownRenderer renderer,
		SettingsBlock block,
		string directive,
		string? content,
		string? title = null,
		string? product = null
	)
	{
		if (string.IsNullOrWhiteSpace(content))
			return;

		var titleSuffix = string.IsNullOrWhiteSpace(title) ? string.Empty : $" {title}";
		var snippet = $":::{{{directive}}}{titleSuffix}\n{content}\n:::";
		RenderSettingsMarkdownSnippet(renderer, block, snippet, product);
	}

	private static void RenderSettingsMarkdownSnippet(
		LlmMarkdownRenderer renderer,
		SettingsBlock block,
		string? content,
		string? product = null
	)
	{
		if (string.IsNullOrWhiteSpace(content))
			return;
		if (block.IncludePath is null)
			return;

		var normalized = SettingsMarkdownNormalizer.Normalize(content, product);
		var document = MarkdownParser.ParseMarkdownStringAsync(
			block.Build,
			block.Context,
			normalized,
			block.Build.ReadFileSystem.FileInfo.New(block.IncludePath),
			block.Context.YamlFrontMatter,
			block.IncludeFrom,
			MarkdownParser.Pipeline
		);
		_ = renderer.Render(document);
		renderer.EnsureBlockSpacing();
	}

	private static void WriteMathBlock(LlmMarkdownRenderer renderer, MathBlock block)
	{
		renderer.EnsureBlockSpacing();

		// Render math content in a format that's clear for LLMs
		// Use LaTeX notation that LLMs can understand and process
		var mathContent = block.Content ?? "";

		// For display math, use block-level formatting
		if (block.IsDisplayMath)
		{
			renderer.WriteLine("```math");
			renderer.WriteLine(mathContent);
			renderer.WriteLine("```");
		}
		else
		{
			// For inline math, use inline code formatting
			renderer.Write("`");
			renderer.Write(mathContent);
			renderer.Write("`");
		}

		renderer.EnsureLine();
	}

	private static void WriteCsvIncludeBlock(LlmMarkdownRenderer renderer, CsvIncludeBlock block)
	{
		if (!block.Found || string.IsNullOrEmpty(block.CsvFilePath))
		{
			renderer.BuildContext.Collector.EmitError(block.CsvFilePath ?? string.Empty, "CSV file not found or invalid path");
			return;
		}

		renderer.EnsureBlockSpacing();

		// Add caption if present
		if (!string.IsNullOrEmpty(block.Caption))
		{
			renderer.Write("**");
			renderer.Write(block.Caption);
			renderer.WriteLine("**");
			renderer.WriteLine();
		}

		// Read CSV data using CsvReader
		var csvRows = CsvReader
			.ReadCsvFile(block.CsvFilePath, block.Separator, block.Build.ReadFileSystem)
			.Take(block.MaxRows)
			.Select(row => row as IReadOnlyList<string>)
			.ToList();

		if (csvRows.Count == 0)
		{
			renderer.WriteLine("*Empty CSV file*");
			renderer.EnsureLine();
			return;
		}

		LlmRenderingHelpers.RenderMarkdownTable(renderer, csvRows, block.MaxColumns);
		renderer.EnsureLine();
	}

	private static void WriteAgentSkillBlock(LlmMarkdownRenderer renderer, AgentSkillBlock block)
	{
		renderer.EnsureBlockSpacing();
		renderer.Writer.Write("<agent-skill");
		if (!string.IsNullOrEmpty(block.Url))
			renderer.Writer.Write($" url=\"{block.Url}\"");
		renderer.Writer.WriteLine(">");
		renderer.WriteLine("  A skill is available to help AI agents with this topic.");
		if (block.Count > 0)
			WriteChildrenWithIndentation(renderer, block, "  ");
		renderer.Writer.WriteLine("</agent-skill>");
		renderer.EnsureLine();
	}

	private static void WriteStorybookBlock(LlmMarkdownRenderer renderer, StorybookBlock block)
	{
		if (string.IsNullOrEmpty(block.StoryUrl))
			return;

		renderer.EnsureBlockSpacing();
		renderer.Writer.Write("<storybook");
		renderer.Writer.Write($" title=\"{WebUtility.HtmlEncode(block.IframeTitle)}\"");
		if (!string.IsNullOrWhiteSpace(block.Project))
			renderer.Writer.Write($" project=\"{WebUtility.HtmlEncode(block.Project)}\"");
		if (!string.IsNullOrWhiteSpace(block.Storybook))
			renderer.Writer.Write($" storybook=\"{WebUtility.HtmlEncode(block.Storybook)}\"");
		if (!string.IsNullOrWhiteSpace(block.StoryId))
			renderer.Writer.Write($" story-id=\"{WebUtility.HtmlEncode(block.StoryId)}\"");
		renderer.Writer.Write(
			$" src=\"{WebUtility.HtmlEncode(LlmRenderingHelpers.MakeAbsoluteUrl(renderer, block.StoryUrl) ?? block.StoryUrl)}\""
		);
		renderer.Writer.WriteLine(">");
		if (block.Count > 0)
			WriteChildrenWithIndentation(renderer, block, "  ");
		renderer.Writer.WriteLine("</storybook>");
		renderer.EnsureLine();
	}

	private static void WriteAppliesList(LlmMarkdownRenderer renderer, AppliesSwitchBlock block)
	{
		renderer.EnsureBlockSpacing();
		foreach (var item in block.OfType<AppliesItemBlock>())
		{
			var applicability = LlmApplicabilityHelper.RenderForLlm(
				item.AppliesTo,
				renderer.BuildContext.VersionsConfiguration,
				element: item
			);
			var body = DocumentationObjectPoolProvider.UseLlmMarkdownRenderer(
				renderer.BuildContext,
				renderer.LinkUrlRewriter,
				item,
				static (tmp, variant) => tmp.WriteChildren(variant)
			);
			renderer.Write("- ");
			renderer.Write(string.IsNullOrEmpty(applicability) ? item.AppliesToDefinition ?? string.Empty : applicability);
			using var lines = new StringReader(body);
			if (item.FirstOrDefault() is ParagraphBlock && lines.ReadLine() is { Length: > 0 } firstLine)
			{
				renderer.Write(" ");
				renderer.WriteLine(firstLine);
			}
			else
			{
				renderer.EnsureLine();
				if (body.Length > 0)
					renderer.WriteLine();
			}
			while (lines.ReadLine() is { } line)
				renderer.WriteLine(string.IsNullOrWhiteSpace(line) ? string.Empty : "  " + line);
		}
	}

	private static void WriteChildrenWithIndentation(LlmMarkdownRenderer renderer, Block container, string indent)
	{
		// Capture output and manually add indentation
		var content = DocumentationObjectPoolProvider.UseLlmMarkdownRenderer(renderer.BuildContext, renderer.LinkUrlRewriter, container, static (
			tmpRenderer,
			obj
		) =>
		{
			switch (obj)
			{
				case ContainerBlock containerBlock:
					tmpRenderer.WriteChildren(containerBlock);
					break;
				case LeafBlock leafBlock:
					tmpRenderer.WriteLeafInline(leafBlock);
					break;
			}
		});

		if (string.IsNullOrEmpty(content))
			return;
		var reader = new StringReader(content);
		while (reader.ReadLine() is { } line)
			renderer.WriteLine(string.IsNullOrWhiteSpace(line) ? string.Empty : indent + line);
	}
}

public class LlmDefinitionItemRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, DefinitionItem>
{
	protected override void Write(LlmMarkdownRenderer renderer, DefinitionItem obj)
	{
		renderer.EnsureBlockSpacing();

		// Render the term (first element) if it's a LeafBlock
		var first = obj.FirstOrDefault();
		var hasTermBlock = first is LeafBlock;

		renderer.Write("<definition");
		if (hasTermBlock)
		{
			renderer.Write(" term=\"");
			renderer.Write(GetPlainTextFromLeafBlock(renderer, (LeafBlock)first!));
			renderer.Write("\"");
		}
		renderer.WriteLine(">");

		// Render the definitions (remaining elements, or all if no term block)
		var startIndex = hasTermBlock ? 1 : 0;
		for (var index = startIndex; index < obj.Count; index++)
		{
			var block = obj[index];
			LlmRenderingHelpers.RenderBlockWithIndentation(renderer, block);
		}

		renderer.WriteLine("</definition>");
	}

	private static string GetPlainTextFromLeafBlock(LlmMarkdownRenderer renderer, LeafBlock leafBlock)
	{
		var markdownText = DocumentationObjectPoolProvider.UseLlmMarkdownRenderer(renderer.BuildContext, renderer.LinkUrlRewriter, leafBlock, static (
			tmpRenderer,
			obj
		) =>
		{
			tmpRenderer.WriteLeafInline(obj);
		});
		return markdownText.StripMarkdown();
	}
}

public class LlmDefinitionListRenderer : MarkdownObjectRenderer<LlmMarkdownRenderer, DefinitionList>
{
	protected override void Write(LlmMarkdownRenderer renderer, DefinitionList obj)
	{
		renderer.EnsureBlockSpacing();
		renderer.WriteLine("<definitions>");
		foreach (var block in obj)
			LlmRenderingHelpers.RenderBlockWithIndentation(renderer, block);
		renderer.WriteLine("</definitions>");
	}
}
