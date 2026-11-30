// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Elastic.Documentation.AppliesTo;
using Elastic.Markdown.Diagnostics;
using Elastic.Markdown.Helpers;
using Elastic.Markdown.Myst.AppliesTo;
using Elastic.Markdown.Myst.Comments;
using Elastic.Markdown.Myst.Directives;
using Elastic.Markdown.Myst.Directives.AppliesTo;
using Elastic.Markdown.Myst.Directives.Contributors;
using Markdig;
using Markdig.Helpers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Mermaider;
using Mermaider.Models;
using Microsoft.AspNetCore.Html;
using RazorSlices;

namespace Elastic.Markdown.Myst.CodeBlocks;

public class EnhancedCodeBlockHtmlRenderer : HtmlObjectRenderer<EnhancedCodeBlock>
{
	private const int TabWidth = 4;

	[SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly")]
	private static void RenderRazorSlice<T>(RazorSlice<T> slice, HtmlRenderer renderer)
	{
		var html = slice.RenderAsync().GetAwaiter().GetResult();
		_ = renderer.Write(html.EnsureTrimmed());
	}

	/// <summary>
	/// Renders the code block lines while also removing the common indentation level.
	/// Required because EnableTrackTrivia preserves extra indentation.
	/// </summary>
	public static void RenderCodeBlockLines(HtmlRenderer renderer, EnhancedCodeBlock block)
	{
		var commonIndent = GetCommonIndent(block);
		var hasCode = false;
		for (var i = 0; i < block.Lines.Count; i++)
		{
			var line = block.Lines.Lines[i];
			var slice = line.Slice;
			//ensure we never emit an empty line at beginning or start
			if ((i == 0 || i == block.Lines.Count - 1) && line.Slice.IsEmptyOrWhitespace())
				continue;
			var indent = CountIndentation(slice);
			if (indent >= commonIndent)
				slice.Start += commonIndent;

			if (!hasCode)
			{
				_ = renderer.Write($"<code class=\"language-{block.Language}\">");
				hasCode = true;
			}
			RenderCodeBlockLine(renderer, block, slice, i);
		}
		if (hasCode)
			_ = renderer.Write($"</code>");
	}

	private static void RenderCodeBlockLine(HtmlRenderer renderer, EnhancedCodeBlock block, StringSlice slice, int lineNumber)
	{
		var originalLength = slice.Length;
		_ = slice.TrimEnd();
		var removedSpaces = originalLength - slice.Length;
		_ = renderer.WriteEscape(slice);
		RenderCallouts(renderer, block, lineNumber, removedSpaces);
		_ = renderer.WriteLine();
	}

	private static void RenderCallouts(HtmlRenderer renderer, EnhancedCodeBlock block, int lineNumber, int indent)
	{
		var callOuts = FindCallouts(block.CallOuts, lineNumber + 1);
		foreach (var callOut in callOuts)
		{
			// This adds a span with the same width as the removed spaces
			// to ensure the callout number is aligned with the code
			_ = renderer.Write($"<span style=\"display: inline-block; width: {indent}ch\"></span>");
			_ = renderer.Write($"<span class=\"code-callout\" data-index=\"{callOut.Index}\"></span>");
		}
	}

	private static IEnumerable<CallOut> FindCallouts(IEnumerable<CallOut> callOuts, int lineNumber) =>
		callOuts.Where(callOut => callOut.Line == lineNumber);

	private static int GetCommonIndent(EnhancedCodeBlock block)
	{
		var commonIndent = int.MaxValue;
		for (var i = 0; i < block.Lines.Count; i++)
		{
			var line = block.Lines.Lines[i].Slice;
			if (line.IsEmptyOrWhitespace())
				continue;
			var indent = CountIndentation(line);
			commonIndent = Math.Min(commonIndent, indent);
		}
		return commonIndent;
	}

	private static int CountIndentation(StringSlice slice)
	{
		var indentCount = 0;
		for (var i = slice.Start; i <= slice.End; i++)
		{
			var c = slice.Text[i];
			if (c == ' ')
				indentCount++;
			else if (c == '\t')
				indentCount += TabWidth;
			else
				break;
		}
		return indentCount;
	}

	private static bool IsCommentBlock(Block block) => block is CommentBlock;

	protected override void Write(HtmlRenderer renderer, EnhancedCodeBlock block)
	{
		if (block is AppliesToDirective appliesToDirective)
		{
			RenderAppliesToHtml(renderer, appliesToDirective);
			return;
		}

		if (block is ContributorsBlock contributorsBlock)
		{
			RenderContributorsHtml(renderer, contributorsBlock);
			return;
		}

		if (block.Language == "mermaid")
		{
			RenderMermaidBlock(renderer, block);
			return;
		}

		var callOuts = block.UniqueCallOuts;

		if (DesignSystemDirectives.IsEnabled(block.Build))
			DesignSystemDirectives.WriteCodeBlock(renderer, block);
		else
		{
			var slice = Code.Create(new CodeViewModel
			{
				CrossReferenceName = string.Empty,// block.CrossReferenceName,
				Language = block.Language,
				Caption = block.Caption,
				ApiSegments = block.ApiSegments,
				EnhancedCodeBlock = block
			});

			RenderRazorSlice(slice, renderer);
		}
		if (!block.InlineAnnotations && callOuts.Count > 0)
		{
			var index = block.Parent!.IndexOf(block);
			if (index == block.Parent!.Count - 1)
			{
				block.EmitError("Code block with annotations is not followed by any content, needs numbered list");
				return;
			}

			var nonCommentNonListCount = 0;
			ListBlock? listBlock = null;
			var currentIndex = index + 1;

			// Process blocks between the code block and ordered list, removing comments and allowing only one non-comment block
			while (currentIndex < block.Parent.Count)
			{
				var nextBlock = block.Parent[currentIndex];

				if (nextBlock is ListBlock lb)
				{
					listBlock = lb;
					break;
				}
				else if (IsCommentBlock(nextBlock))
				{
					_ = renderer.Render(nextBlock);
					_ = block.Parent.Remove(nextBlock);
				}
				else
				{
					nonCommentNonListCount++;
					if (nonCommentNonListCount > 1)
					{
						block.EmitError("More than one content block between code block with annotations and its list");
						return;
					}

					_ = renderer.Render(nextBlock);
					_ = block.Parent.Remove(nextBlock);
				}
			}

			if (listBlock == null)
			{
				block.EmitError("Code block with annotations is not followed by a list");
				return;
			}

			if (listBlock.Count < callOuts.Count)
			{
				block.EmitError($"Code block has {callOuts.Count} callouts but the following list only has {listBlock.Count}");
				return;
			}

			_ = block.Parent.Remove(listBlock);

			_ = renderer.WriteLine("<ol class=\"code-callouts\">");
			foreach (var child in listBlock)
			{
				var listItem = (ListItemBlock)child;
				var previousImplicit = renderer.ImplicitParagraph;
				renderer.ImplicitParagraph = !listBlock.IsLoose;

				_ = renderer.EnsureLine();
				if (renderer.EnableHtmlForBlock)
				{
					_ = renderer.Write("<li");
					_ = renderer.WriteAttributes(listItem);
					_ = renderer.Write('>');
				}

				renderer.WriteChildren(listItem);

				if (renderer.EnableHtmlForBlock)
					_ = renderer.WriteLine("</li>");

				_ = renderer.EnsureLine();
				renderer.ImplicitParagraph = previousImplicit;
			}
			_ = renderer.WriteLine("</ol>");
		}
		else if (block.InlineAnnotations)
		{
			_ = renderer.WriteLine("<ol class=\"code-callouts\">");
			foreach (var c in block.UniqueCallOuts)
			{
				_ = renderer.Write("<li>");
				_ = renderer.Write(RenderCalloutMarkdown(block, c).Value ?? string.Empty);
				_ = renderer.WriteLine("</li>");
			}

			_ = renderer.WriteLine("</ol>");
		}
	}

	private static HtmlString RenderCalloutMarkdown(EnhancedCodeBlock block, CallOut callOut)
	{
		if (string.IsNullOrWhiteSpace(callOut.Text))
			return HtmlString.Empty;

		var document = MarkdownParser.ParseMarkdownStringAsync(
			block.Build,
			block.Context,
			callOut.Text,
			block.CurrentFile,
			block.Context.YamlFrontMatter,
			MarkdownParser.Pipeline
		);

		if (document.Count == 1 && document.FirstOrDefault() is ParagraphBlock paragraph && paragraph.Inline != null)
			return RenderInlineMarkdown(paragraph);

		var html = document.ToHtml(MarkdownParser.Pipeline);
		return new HtmlString(html.EnsureTrimmed());
	}

	private static HtmlString RenderInlineMarkdown(ParagraphBlock paragraph)
	{
		if (paragraph.Inline is null)
			return HtmlString.Empty;

		var subscription = DocumentationObjectPoolProvider.HtmlRendererPool.Get();
		subscription.HtmlRenderer.WriteChildren(paragraph.Inline);

		var result = subscription.RentedStringBuilder?.ToString();
		DocumentationObjectPoolProvider.HtmlRendererPool.Return(subscription);

		return result == null ? HtmlString.Empty : new HtmlString(result.EnsureTrimmed());
	}

	[SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly")]
	private static void RenderAppliesToHtml(HtmlRenderer renderer, AppliesToDirective appliesToDirective)
	{
		var appliesTo = appliesToDirective.AppliesTo;

		if (appliesTo is null || appliesTo == ApplicableTo.All)
			return;

		var viewModel = new Elastic.Documentation.Site.ApplicabilityBadges.ApplicableToViewModel
		{
			AppliesTo = appliesTo,
			Inline = false,
			VersionsConfig = appliesToDirective.Build.VersionsConfiguration,
			DesignSystem = appliesToDirective.Build.Configuration.Features.NavigationPreviewEnabled,
			CompactSummary = MarkdownApplicabilitySummary.ForTag(
				appliesTo,
				appliesToDirective.Build.VersionsConfiguration,
				appliesToDirective
			)
		};

		var slice = AppliesToView.Create(viewModel);
		slice.RenderAsync(renderer.Writer).GetAwaiter().GetResult();
	}

	private static void RenderContributorsHtml(HtmlRenderer renderer, ContributorsBlock block)
	{
		var slice = ContributorsView.Create(new ContributorsViewModel { Contributors = block.Contributors });
		RenderRazorSlice(slice, renderer);
	}

	// Semantic styling classes sourced from Assets/markdown/admonition.css ramps (bg=ramp-10, border=ramp-40, text=ramp-110/120).
	// Authors reference these via :::classname or `class Node classname` syntax.
	private static readonly IReadOnlyList<DiagramClass> MermaidAllowedClasses =
	[
		new DiagramClass { Name = "note", Fill = "#e8f1ff", Stroke = "#a3cbff", Color = "#154399" }, // blue-elastic ramp-10/40/120
		new DiagramClass { Name = "tip", Fill = "#e2f9f7", Stroke = "#77e5e0", Color = "#065b58" }, // teal ramp-10/40/120
		new DiagramClass { Name = "warning", Fill = "#fdf3d8", Stroke = "#facb3d", Color = "#6a4906" }, // yellow ramp-10/40/110
		new DiagramClass { Name = "important", Fill = "#f3ecfe", Stroke = "#d1bafc", Color = "#52357e" }, // purple ramp-10/40/110
		new DiagramClass { Name = "caution", Fill = "#ffefe9", Stroke = "#ffc1aa", Color = "#8a3825" }, // poppy ramp-10/40/120
		new DiagramClass { Name = "error", Fill = "#ffe8e5", Stroke = "#ffb5ad", Color = "#7f1f27" }, // red ramp-10/40/120
		new DiagramClass { Name = "success", Fill = "#e2f8f0", Stroke = "#88e3c3", Color = "#0c5a3f" }, // green ramp-10/40/110
		new DiagramClass { Name = "plain", Fill = "#f6f9fc", Stroke = "#bdc2ca", Color = "#464c56" }, // grey ramp-10/40/110
		new DiagramClass
		{
			Name = "highlight",
			Fill = "#d9e8ff",
			Stroke = "#3788ff",
			Color = "#123778"
		}, // blue-elastic ramp-20/70/130 — active/selected
	];

	// Categorical data palette for pie/sankey/timeline etc. One vivid, distinct step per theme.css hue.
	private static readonly string[] MermaidDataPalette =
	[
		"#3788ff", // blue-elastic-70
		"#ee4c48", // red-70
		"#04ae7e", // green-70
		"#a36def", // purple-70
		"#eaae01", // yellow-60
		"#16c5c0", // teal-60
		"#e54a91", // pink-70
		"#ff8659", // poppy-70
		"#36b9ff", // blue-sky
	];

	/// <summary>Renders a Mermaid code block as an external SVG file referenced via an img element.</summary>
	private static void RenderMermaidBlock(HtmlRenderer renderer, EnhancedCodeBlock block)
	{
		var mermaidText = ExtractMermaidText(block);
		var options = new RenderOptions
		{
			Bg = "#FFFFFF",
			Fg = "#000000",
			// Tailwind font-mono default stack (theme.css has no --font-mono custom property)
			MonoFont = "ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, 'Liberation Mono', 'Courier New', monospace",
			DataPalette = MermaidDataPalette,
			Strict = new StrictStylingOptions
			{
				AllowedClasses = MermaidAllowedClasses,
				// Strip mode: stray styling is dropped and the diagram still renders; fires once per diagram.
				OnStripped =
					violations => block.EmitHint(
						$"Mermaid strict mode stripped {violations.Count} item(s): " + string.Join(
							", ",
							violations.Select(v => $"{v.Kind} (line {v.Line})")
						)
					),
			},
			// Logged as errors for now so SVG sanitizer removals cause build failures — downgrade to warnings
			// once we're confident the sanitizer isn't stripping legitimate content.
			OnSanitized =
				violations => block.EmitError(
					$"Mermaid SVG sanitizer removed {violations.Count} item(s): " + string.Join(
						", ",
						violations.Select(v => $"{v.Kind} '{v.Name}'")
					)
				),
		};

		string svg;
		try
		{
			svg = MermaidRenderer.RenderSvg(mermaidText, options);
		}
		catch (MermaidResourceLimitException e)
		{
			block.EmitError($"Mermaid diagram exceeded resource limits: {e.Message}");
			_ = renderer.Write("<pre class=\"mermaid-error\"><code>");
			_ = renderer.WriteEscape(mermaidText);
			_ = renderer.Write("</code></pre>");
			return;
		}
		catch (MermaidParseException e)
		{
			block.EmitWarning($"Mermaid diagram has a syntax error: {e.Message}");
			_ = renderer.Write("<pre class=\"mermaid-error\"><code>");
			_ = renderer.WriteEscape(mermaidText);
			_ = renderer.Write("</code></pre>");
			return;
		}
		catch (SystemException e)
		{
			block.EmitError($"Failed to render Mermaid diagram: {e.Message}");
			_ = renderer.Write("<pre class=\"mermaid-error\"><code>");
			_ = renderer.WriteEscape(mermaidText);
			_ = renderer.Write("</code></pre>");
			return;
		}

		var svgFileName = WriteSvgFile(block, svg);

		_ = renderer.Write("<div class=\"mermaid-container\">");
		_ = renderer.Write("<div class=\"mermaid-viewport\">");
		_ = renderer.Write($"<div class=\"mermaid-rendered\" data-src=\"{svgFileName}\">");
		_ = renderer.Write($"<img src=\"{svgFileName}\" alt=\"Mermaid diagram\">");
		_ = renderer.Write("</div></div></div>");
	}

	/// <summary>
	/// Writes the SVG to a file next to the page's output HTML and returns the filename.
	/// The filename is a content hash so identical diagrams on multiple pages share one file.
	/// </summary>
	private static string WriteSvgFile(EnhancedCodeBlock block, string svg)
	{
		var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(svg)))[..8].ToLowerInvariant();
		var stem = Path.GetFileNameWithoutExtension(block.CurrentFile.Name);
		var svgFileName = $"{stem}-{hash}.svg";

		// Mirror HtmlWriter.WriteAsync path logic to find the output directory for this page.
		var sourceRoot = block.Build.DocumentationSourceDirectory.FullName;
		var relPath = Path.GetRelativePath(sourceRoot, block.CurrentFile.FullName);
		var outputSubdir = Path.GetFileName(relPath) == "index.md"
			? Path.GetDirectoryName(relPath) ?? "."
			: Path.Combine(Path.GetDirectoryName(relPath) ?? ".", Path.GetFileNameWithoutExtension(relPath));

		var svgPath = Path.Combine(block.Build.OutputDirectory.FullName, outputSubdir, svgFileName);
		var svgFile = block.Build.WriteFileSystem.FileInfo.New(svgPath);

		if (!svgFile.Exists)
		{
			svgFile.Directory?.Create();
			block.Build.WriteFileSystem.File.WriteAllText(svgPath, svg);
		}

		// Use an absolute URL so the src resolves correctly regardless of whether the
		// browser's current URL has a trailing slash (no-slash: relative would resolve
		// one level too high and miss the page subdirectory).
		var urlSubdir = outputSubdir.Replace(Path.DirectorySeparatorChar, '/').Trim('.');
		return $"{block.Build.UrlPathPrefix}/{urlSubdir}/{svgFileName}".Replace("//", "/");
	}

	private static string ExtractMermaidText(EnhancedCodeBlock block)
	{
		var commonIndent = GetCommonIndent(block);
		var sb = new StringBuilder();

		for (var i = 0; i < block.Lines.Count; i++)
		{
			var line = block.Lines.Lines[i];
			var slice = line.Slice;

			if ((i == 0 || i == block.Lines.Count - 1) && slice.IsEmptyOrWhitespace())
				continue;

			var indent = CountIndentation(slice);
			if (indent >= commonIndent)
				slice.Start += commonIndent;

			_ = sb.Append(slice.Text, slice.Start, slice.Length);
			_ = sb.AppendLine();
		}

		return sb.ToString().TrimEnd();
	}
}
