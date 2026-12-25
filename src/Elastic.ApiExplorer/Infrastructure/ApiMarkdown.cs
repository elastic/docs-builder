// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Buffers;
using System.IO.Abstractions;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Operations;
using Elastic.ApiExplorer.Supplemental;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.Navigation;
using Markdig;
using Microsoft.AspNetCore.Html;

namespace Elastic.ApiExplorer.Infrastructure;

/// <summary>
/// Renders OpenAPI description markdown to HTML, escaping mustache-style patterns that would
/// otherwise be interpreted as docs-builder substitutions.
/// </summary>
public static partial class ApiMarkdown
{
	/// <summary>An HTML description cut before its first heading. <see cref="Remainder"/> is null when it has none.</summary>
	public sealed record HtmlSplit(string Lead, string? Remainder);

	public static HtmlString Render(ApiRenderContext context, string? markdown) => Render(context, markdown, headingAnchors: null);

	/// <summary>
	/// Renders a group intro and keeps the heading anchor ids in <paramref name="headingAnchors"/>, the slugs its sidebar
	/// links target. Other pages strip them, because an operation or schema page owns ids such as <c>responses</c> that a
	/// description heading could duplicate.
	/// </summary>
	public static HtmlString RenderWithHeadingAnchors(ApiRenderContext context, string? markdown, IReadOnlySet<string> headingAnchors) =>
		Render(context, markdown, headingAnchors);

	private static HtmlString Render(ApiRenderContext context, string? markdown, IReadOnlySet<string>? headingAnchors)
	{
		if (string.IsNullOrEmpty(markdown))
			return HtmlString.Empty;

		var rewritten = ApiAdmonitions.Convert(Prepare(markdown, context.CurrentNavigation.NavigationRoot.Url));
		var source = CreateVirtualSource(context);
		var origin = context.SpecFile is { } spec
			? new ApiDescriptionOrigin(spec, context.SpecBranch ?? "main", context.CurrentNavigation.Url)
			: null;
		var html = context.MarkdownRenderer.RenderApiDescription(rewritten, source, origin);
		if (string.IsNullOrEmpty(html))
			return new HtmlString(html);

		// Each group intro renders once, so only the shared descriptions go through the cache.
		return new HtmlString(
			headingAnchors is { Count: > 0 }
				? ApiHtmlSanitizer.Sanitize(html, headingAnchors)
				: context.SanitizedHtmlCache.GetOrAdd(html, static h => ApiHtmlSanitizer.Sanitize(h))
		);
	}

	/// <summary>
	/// Reads the headings <see cref="Render"/> produces for <paramref name="markdown"/>, with the slugs of their anchor ids.
	/// <paramref name="apiBaseUrl"/> must be the product root the page renders under, because link rewrites change heading slugs.
	/// </summary>
	public static IReadOnlyList<HeadingItem> ReadHeadings(IMarkdownStringRenderer renderer, string? markdown, string apiBaseUrl) =>
		string.IsNullOrEmpty(markdown)
			? []
			: renderer.ReadApiDescriptionHeadings(ApiAdmonitions.Convert(Prepare(markdown, apiBaseUrl)), null);

	/// <summary>
	/// Renders a page's prose with anchors on its headings, and returns those headings for the page's table of contents.
	/// A heading whose slug is in <paramref name="reservedSlugs"/> gets no anchor, because another part of the page owns that id.
	/// </summary>
	public static (HtmlString Html, IReadOnlyList<HeadingItem> Headings) RenderWithHeadings(
		ApiRenderContext context,
		string? markdown,
		IReadOnlySet<string>? reservedSlugs = null
	)
	{
		var headings = ReadHeadings(context.MarkdownRenderer, markdown, context.CurrentNavigation.NavigationRoot.Url)
			.Where(heading => reservedSlugs?.Contains(heading.Slug) != true)
			.ToArray();
		var anchors = headings.Select(static heading => heading.Slug).ToHashSet(StringComparer.Ordinal);
		return (RenderWithHeadingAnchors(context, markdown, anchors), headings);
	}

	/// <summary>
	/// Renders Markdown fragments one by one, with anchors on their headings, and returns those headings in page order. A
	/// fragment cannot change the next one, so an unclosed fence in a spec description stays inside that description.
	/// </summary>
	public static (HtmlString? Html, IReadOnlyList<HeadingItem> Headings) RenderFragmentsWithHeadings(
		ApiRenderContext context,
		IEnumerable<string?> fragments
	)
	{
		var html = new StringBuilder();
		var headings = new List<HeadingItem>();
		foreach (var fragment in fragments.Where(static f => !string.IsNullOrWhiteSpace(f)))
		{
			var (fragmentHtml, fragmentHeadings) = RenderWithHeadings(context, fragment);
			_ = html.Append(fragmentHtml.Value);
			headings.AddRange(fragmentHeadings);
		}

		return html.Length == 0 ? (null, []) : (new HtmlString(html.ToString()), headings);
	}

	/// <summary>
	/// The intro headings that get an anchor on a group page, and so a sidebar entry. A post section owns its anchor, and so does
	/// each of <paramref name="reserved"/> (what the page itself owns), so an intro heading with such a slug is left out rather
	/// than linking to them.
	/// </summary>
	internal static IReadOnlyList<HeadingItem> ReadIntroHeadings(
		IMarkdownStringRenderer renderer,
		string? markdown,
		string apiBaseUrl,
		IReadOnlyList<ApiSupplementalSection> postSections,
		IReadOnlySet<string> reserved
	)
	{
		var pageAnchors = ApiPostSection.Anchors(postSections, reserved).Concat(reserved).ToHashSet(StringComparer.Ordinal);
		return [.. ReadHeadings(renderer, markdown, apiBaseUrl).Where(heading => !pageAnchors.Contains(heading.Slug))];
	}

	/// <summary>
	/// Splits rendered HTML before its first top-level heading. The description is rendered as one document first, so
	/// reference-style links and the dropped page-title h1 behave exactly as without a split. A heading inside a
	/// blockquote, list, or HTML wrapper is not a split point, so both fragments stay balanced; HTML that never
	/// balances stays whole in the lead.
	/// </summary>
	public static HtmlSplit SplitAtFirstHeading(string html)
	{
		var depth = 0;
		foreach (var tag in HtmlTag().EnumerateMatches(html))
		{
			var text = html.AsSpan(tag.Index, tag.Length);
			if (text[1] == '/')
				depth = Math.Max(0, depth - 1);
			else if (depth == 0 && StartsSection(text))
				return new HtmlSplit(html[..tag.Index], html[tag.Index..]);
			else if (!IsVoidOrSelfClosing(text))
				depth++;
		}

		return new HtmlSplit(html, null);
	}

	// The Myst renderer wraps each heading in <div class="heading-wrapper">, so that wrapper is where a section starts.
	private static bool StartsSection(ReadOnlySpan<char> tag) =>
		IsHeading(tag) || (tag.StartsWith("<div", StringComparison.Ordinal) && tag.Contains("heading-wrapper", StringComparison.Ordinal));

	private static bool IsHeading(ReadOnlySpan<char> tag) =>
		tag.Length > 3 && tag[1] == 'h' && tag[2] is >= '1' and <= '6' && !char.IsLetterOrDigit(tag[3]);

	private static bool IsVoidOrSelfClosing(ReadOnlySpan<char> tag)
	{
		if (tag[^2] == '/')
			return true;

		var name = tag[1..];
		var end = name.IndexOfAny(TagNameEnd);
		name = end < 0 ? name : name[..end];
		return VoidElements.Contains(name.ToString(), StringComparer.OrdinalIgnoreCase);
	}

	private static readonly SearchValues<char> TagNameEnd = SearchValues.Create(" \t\r\n>/");

	private static readonly string[] VoidElements =
	[
		"area",
		"base",
		"br",
		"col",
		"embed",
		"hr",
		"img",
		"input",
		"link",
		"meta",
		"source",
		"track",
		"wbr"
	];

	/// <summary>
	/// Keeps CommonMark readable: escape mustache substitutions and rewrite intra-API links.
	/// </summary>
	public static string Prepare(string? markdown, string apiBaseUrl)
	{
		if (string.IsNullOrEmpty(markdown))
			return string.Empty;

		var escaped = MustachePattern().Replace(markdown, match => ApiCommonMark.CodeSpan(match.Value));
		return RewriteIntraApiLinks(escaped, apiBaseUrl);
	}

	internal static string RewriteIntraApiLinks(string markdown, string apiBaseUrl)
	{
		var baseUrl = apiBaseUrl.TrimEnd('/') + "/";
		var rewritten = GroupLinkPattern().Replace(markdown, match => $"]({baseUrl}group/{match.Groups[1].Value})");
		return OperationLinkPattern().Replace(rewritten, match => $"]({baseUrl}operation/{match.Groups[1].Value})");
	}

	internal static string CanonicalizeLinks(string markdown, Uri? canonicalBaseUrl) =>
		LinkDestinationPattern().Replace(markdown, match =>
		{
			var url = match.Groups["url"].Value;
			var absolute = UrlPath.MakeAbsolute(canonicalBaseUrl, url);
			return match.Groups["prefix"].Value + absolute;
		});

	// Every description of a page shares one virtual source, so the page's path is built once and the markdown parser
	// can remember what it found for it.
	private static readonly ConditionalWeakTable<INavigationItem, VirtualSource> VirtualSources = [];

	private sealed record VirtualSource(ISiteRenderSettings Settings, IFileInfo File);

	private static IFileInfo CreateVirtualSource(ApiRenderContext context)
	{
		var cached = VirtualSources.GetValue(
			context.CurrentNavigation,
			_ => new VirtualSource(context.Settings, BuildVirtualSource(context))
		);
		if (ReferenceEquals(cached.Settings, context.Settings))
			return cached.File;

		return BuildVirtualSource(context);
	}

	private static IFileInfo BuildVirtualSource(ApiRenderContext context)
	{
		var relativePath = context.CurrentNavigation.Url.TrimStart('/').TrimEnd('/');
		if (string.IsNullOrEmpty(relativePath))
			relativePath = "api";

		var fullPath = Path.Join(context.Settings.OutputDirectory.FullName, relativePath, "description.md");
		return context.Settings.WriteFileSystem.FileInfo.New(fullPath);
	}

	// Tag tokens, with quoted attribute values skipped so a ">" inside one does not end the tag.
	[GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9]*(?:[^>""']|""[^""]*""|'[^']*')*>", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex HtmlTag();

	[GeneratedRegex(@"\]\(\.\./group/([^)#]+)\)", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex GroupLinkPattern();

	[GeneratedRegex(@"\]\(\.\./operation/([^)#]+)\)", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex OperationLinkPattern();

	// A `]` after an odd run of backslashes is escaped literal text, not the end of a link label; after an even run it still closes one.
	[GeneratedRegex(@"(?<prefix>(?<=(?:^|[^\\])(?:\\\\)*)\]\()(?<url>[^)\s]+)", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex LinkDestinationPattern();

	// Regex to match mustache-style patterns like {{var}} or {{{var}}} that conflict with docs-builder substitutions
	[GeneratedRegex(@"\{\{\{?[^}]+\}?\}\}", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex MustachePattern();

	private static readonly HtmlParser DescriptionParser = new();

	// Tags that represent block or break boundaries: a space is injected before descending.
	private static readonly HashSet<string> BlockElements =
	[
		with(StringComparer.OrdinalIgnoreCase),
		"br",
		"p",
		"div",
		"li",
		"ul",
		"ol",
		"h1",
		"h2",
		"h3",
		"h4",
		"h5",
		"h6",
		"blockquote",
		"pre",
		"hr",
		"tr",
		"td",
		"th"
	];

	private static readonly MarkdownPipeline PlainTextPipeline = new MarkdownPipelineBuilder().Build();

	/// <summary>
	/// Markdown as the text a reader sees on the page: rendered to HTML, as an API description is, then read for its text. Code spans,
	/// escapes and entities come out as written; emphasis, link targets and tags go, while the text inside HTML blocks and links stays.
	/// </summary>
	internal static string ToPlainText(string markdown) => StripHtml(Markdown.ToHtml(markdown, PlainTextPipeline));

	/// <summary>
	/// Extracts plain text from an HTML description for search indexing.
	/// Uses AngleSharp's DOM so only real HTML nodes are removed; non-HTML
	/// angle-bracket sequences like <c>&lt;index&gt;</c> are preserved as text.
	/// Block and break elements inject a space so word boundaries are not lost.
	/// </summary>
	internal static string StripHtml(string? description)
	{
		if (string.IsNullOrEmpty(description))
			return string.Empty;

		using var document = DescriptionParser.ParseDocument(description);
		var body = document.Body;
		if (body is null)
			return string.Empty;

		var sb = new StringBuilder();
		AppendText(body, sb);
		return WhitespaceCollapsePattern().Replace(sb.ToString(), " ").Trim();
	}

	private static void AppendText(INode node, StringBuilder sb)
	{
		foreach (var child in node.ChildNodes)
		{
			if (child.NodeType == NodeType.Text)
				_ = sb.Append(child.TextContent);
			else if (child is IElement element)
			{
				if (BlockElements.Contains(element.LocalName))
					_ = sb.Append(' ');
				AppendText(element, sb);
			}
		}
	}

	[GeneratedRegex(@"[ \t]{2,}", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex WhitespaceCollapsePattern();
}
