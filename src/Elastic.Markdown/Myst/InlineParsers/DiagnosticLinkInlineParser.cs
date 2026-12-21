// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Elastic.Documentation;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Markdown.Diagnostics;
using Elastic.Markdown.Helpers;
using Elastic.Markdown.IO;
using Elastic.Markdown.Myst.Comments;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax.Inlines;

namespace Elastic.Markdown.Myst.InlineParsers;

public static class DirectiveMarkdownBuilderExtensions
{
	public static MarkdownPipelineBuilder UseDiagnosticLinks(this MarkdownPipelineBuilder pipeline)
	{
		pipeline.Extensions.AddIfNotAlready<DiagnosticLinkInlineExtensions>();
		return pipeline;
	}
}

public class DiagnosticLinkInlineExtensions : IMarkdownExtension
{
	public void Setup(MarkdownPipelineBuilder pipeline) =>
		pipeline.InlineParsers.Replace<LinkInlineParser>(new DiagnosticLinkInlineParser());

	public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer) { }
}

internal sealed partial class LinkRegexExtensions
{
	[GeneratedRegex(@"(?:^|\s)\=(?<width>\d+%?)(?:x(?<height>\d+%?))?$", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	public static partial Regex MatchTitleStylingInstructions();
}

public class DiagnosticLinkInlineParser : LinkInlineParser
{
	public override bool Match(InlineProcessor processor, ref StringSlice slice)
	{
		var match = base.Match(processor, ref slice);
		if (!match || processor.Inline is not LinkInline link)
			return match;

		var context = processor.GetContext();
		link.SetData(nameof(context.CurrentUrlPath), context.CurrentUrlPath);

		if (IsInCommentBlock(link) || context.SkipValidation)
			return match;

		ValidateAndProcessLink(link, processor, context);

		ParseStylingInstructions(link, context);

		return match;
	}

	private static void ParseStylingInstructions(LinkInline link, ParserContext context)
	{
		if (!link.IsImage)
			return;

		var attributes = link.GetAttributes();
		var title = link.Title;

		if (string.IsNullOrEmpty(title))
			return;

		var matches = LinkRegexExtensions.MatchTitleStylingInstructions().Match(title);
		if (matches.Success)
		{
			var width = matches.Groups["width"].Value;
			if (!width.EndsWith('%'))
				width += "px";
			var height = matches.Groups["height"].Value;
			if (string.IsNullOrEmpty(height))
				height = width;
			else if (!height.EndsWith('%'))
				height += "px";

			attributes.AddProperty("width", width);
			attributes.AddProperty("height", height);

			title = title[..matches.Index].TrimEnd();
		}
		link.Title = title.ReplaceSubstitutions(context);
	}

	private static bool IsInCommentBlock(LinkInline link) => link.Parent?.ParentBlock is CommentBlock;

	private static void ValidateAndProcessLink(LinkInline link, InlineProcessor processor, ParserContext context)
	{
		var url = link.Url;

		if (url?.Contains("{{") == true)
		{
			var replacedUrl = url.ReplaceSubstitutions(processor.GetContext());
			if (replacedUrl.Contains("{{"))
			{
				processor.EmitError(
					link,
					$"The url contains unresolved template expressions: '{replacedUrl}'. Please check if there is an appropriate global or frontmatter subs variable."
				);
				return;
			}

			if (!replacedUrl.StartsWith("http"))
			{
				processor.EmitError(
					link,
					$"Link is resolved to '{replacedUrl}'. Only external links are allowed to be resolved from template expressions."
				);
				return;
			}
			url = replacedUrl;
			link.Url = replacedUrl;
		}

		if (!ValidateBasicUrl(link, processor, url))
			return;

		var uri = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u : null;

		if (IsCrossLink(uri))
		{
			if (!context.CrossLinkResolver.IsDeclaredCrossLinkScheme(uri.Scheme))
			{
				// Only known custom protocol schemes should bypass cross-link validation.
				// Undeclared schemes still surface errors to catch cross-link typos.
				if (IsPassthroughCustomProtocolScheme(uri.Scheme))
				{
					link.SetData("isCrossLink", false);
					return;
				}
			}

			link.SetData("isCrossLink", true);
			ProcessCrossLink(link, processor, context, uri);
			return;
		}
		link.SetData("isCrossLink", false);

		if (ValidateExternalUri(link, processor, uri))
		{
			CheckApiLink(context, url, link.Line, link.Column);
			return;
		}

		ProcessInternalLink(link, processor, context);
	}

	internal static void CheckApiLink(ParserContext context, string? url, int zeroBasedLine, int column)
	{
		if (!context.SkipValidation && DuplicateSlashCheck.GetError(url) is { } error)
			context
				.Build
				.Collector
				.Write(new Diagnostic
				{
					Severity = Severity.Error,
					File = context.MarkdownSourcePath.FullName,
					OriginalSourceFile = context.OriginalSourcePath?.FullName,
					Line = zeroBasedLine + 1,
					Column = Math.Max(column, 1),
					Length = url!.Length,
					Message = error
				});

		if (
			context.SkipValidation
			|| ApiLinkCheck.GetHint(
				context.CrossLinkResolver,
				url,
				context.Build.UrlPathPrefix,
				context.Build.Configuration.SuppressDiagnostics
			) is not { } hint
		)
			return;

		context
			.Build
			.Collector
			.Write(new Diagnostic
			{
				Severity = Severity.Hint,
				File = context.MarkdownSourcePath.FullName,
				OriginalSourceFile = context.OriginalSourcePath?.FullName,
				Line = zeroBasedLine + 1,
				Column = Math.Max(column, 1),
				Length = url!.Length,
				Message = hint
			});
	}

	private static bool ValidateBasicUrl(LinkInline link, InlineProcessor processor, string? url)
	{
		if (string.IsNullOrEmpty(url))
		{
			processor.EmitError(link, "Found empty url");
			return false;
		}
		return true;
	}

	private static bool ValidateExternalUri(LinkInline link, InlineProcessor processor, Uri? uri)
	{
		if (uri == null)
			return false;

		if (!uri.Scheme.StartsWith("http") && !uri.Scheme.StartsWith("mailto"))
			return false;

		var hostParts = uri.Host.Split('.');
		var baseDomain = uri.Host == "localhost" ? "localhost" : hostParts.Length >= 2 ? string.Join('.', hostParts[^2..]) : uri.Host;
		if (uri.Scheme == "mailto" && baseDomain != "elastic.co")
		{
			processor.EmitWarning(link, $"mailto links should be to elastic.co domains. Found {uri.Host} in {link.Url}. ");
		}

		return true;
	}

	private static void ProcessCrossLink(LinkInline link, InlineProcessor processor, ParserContext context, Uri uri)
	{
		var url = link.Url;
		if (url != null)
			context.Build.Collector.EmitCrossLink(url);

		var resolution = context.CrossLinkResolver.Resolve(uri);
		if (resolution is LinkResolutionUnavailable)
			return;
		var resolvedUri = resolution.ResolvedUri();
		if (resolvedUri is not null)
		{
			link.Url = resolvedUri.ToString();
			if (resolvedUri.IsAbsoluteUri && context.Build.BuildType == BuildType.Isolated)
				link.SetData("isCrossLink", false);
		}
		else
			processor.EmitError(link, resolution.ToDiagnosticMessage(uri));

		// Emit error for empty link text in crosslinks
		if (link.FirstChild == null)
		{
			processor.EmitError(link, $"Crosslink '{url}' has empty link text. Please provide explicit link text.");
		}
	}

	private static void ProcessInternalLink(LinkInline link, InlineProcessor processor, ParserContext context)
	{
		if (link.Url != null && link.Url.StartsWith('!'))
		{
			// [](!/already/resolved/url) internal syntax to allow markdown embedding already resolved links
			var verbatimUrl = link.Url[1..];
			link.Url = verbatimUrl;
			var md = ResolveFile(context, verbatimUrl);
			_ = SetLinkData(link, processor, context, md, verbatimUrl);
			return;
		}

		var (url, anchor) = SplitUrlAndAnchor(link.Url ?? string.Empty);
		var includeFrom = GetIncludeFromPath(url, context);
		var file = ResolveFile(context, url);
		ValidateInternalUrl(processor, url, includeFrom, link, context);

		var linkMarkdown = SetLinkData(link, processor, context, file, url);

		ProcessLinkText(processor, link, linkMarkdown, anchor, url, file);
		UpdateLinkUrl(link, linkMarkdown, url, context, anchor);
	}

	private static MarkdownFile? SetLinkData(LinkInline link, InlineProcessor processor, ParserContext context, IFileInfo file, string url)
	{
		if (context.TryFindDocument(context.MarkdownSourcePath) is MarkdownFile currentMarkdown)
		{
			if (context.NavigationTraversable.NavigationDocumentationFileLookup.TryGetValue(currentMarkdown, out var navigationLookup))
				link.SetData("NavigationRoot", navigationLookup.NavigationRoot);

			if (link.IsImage)
			{
				//TODO make this an error once all offending repositories have been updated
				if (!file.Directory!.FullName.StartsWith(currentMarkdown.ScopeDirectory.FullName + Path.DirectorySeparatorChar))
					processor.EmitHint(
						link,
						$"Image '{url}' is referenced out of table of contents scope '{currentMarkdown.ScopeDirectory}'."
					);
			}
		}

		var linkMarkdown = context.TryFindDocument(file) as MarkdownFile;
		if (linkMarkdown is not null)
		{
			if (context.NavigationTraversable.NavigationDocumentationFileLookup.TryGetValue(linkMarkdown, out var navigationLookup))
				link.SetData("TargetNavigationRoot", navigationLookup.NavigationRoot);
		}
		return linkMarkdown;
	}

	private static (string url, string? anchor) SplitUrlAndAnchor(string fullUrl)
	{
		var parts = fullUrl.Split('#');
		return (parts[0].TrimStart('!'), parts.Length > 1 ? parts[1].Trim() : null);
	}

	private static string GetIncludeFromPath(string url, ParserContext context) =>
		url.StartsWith('/') ? context.Build.DocumentationSourceDirectory.FullName : context.MarkdownSourcePath.Directory!.FullName;

	private static void ValidateInternalUrl(
		InlineProcessor processor,
		string url,
		string includeFrom,
		LinkInline link,
		ParserContext context
	)
	{
		if (string.IsNullOrWhiteSpace(url))
			return;

		var pathOnDisk = Path.GetFullPath(Path.Join(includeFrom, url.TrimStart('/')));
		// Synthetic files (e.g. generated CLI reference pages) don't exist on disk but ARE registered in the documentation set
		var relativeToSource = Path.GetRelativePath(context.Build.DocumentationSourceDirectory.FullName, pathOnDisk);
		var existsInSet = context.TryFindDocumentByRelativePath(relativeToSource) is not null;
		if (!context.Build.ReadFileSystem.File.Exists(pathOnDisk) && !existsInSet)
		{
			if (
				context.Configuration.Redirects is not null
				&& context.Configuration.Redirects.TryGetValue(url.TrimStart('/'), out var redirect)
			)
			{
				var name = redirect.To
					?? (redirect.Many is not null ? $"one of: {string.Join(", ", redirect.Many.Select(m => m.To))}" : "unknown");
				processor.EmitWarning(link, $"Local file `{url}` has a redirect, please update this reference to: {name}");
			}
			else if (
				!url.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && context.Build.ReadFileSystem.File.Exists(pathOnDisk + ".md")
			)
			{
				processor.EmitError(link, $"`{url}` is not a valid internal link. Did you forget to add the .md extension?");
			}
			else if (url.Contains("%20", StringComparison.Ordinal) && DecodedSpacesPathExists(context, includeFrom, url))
			{
				processor.EmitError(
					link,
					$"`{url}` does not exist: links are not URL-decoded, so `%20` is matched literally. " +
						"The file name contains spaces: write the link with spaces instead, e.g. `[text](<my file.png>)`, or rename the file to remove them. " +
						"Only markdown files and images are published, so for any other file type (such as a PDF) link to its raw GitHub URL " +
						"(https://raw.githubusercontent.com/<org>/<repo>/<branch>/<path>)."
				);
			}
			else
			{
				processor.EmitError(link, $"`{url}` does not exist. If it was recently removed add a redirect. resolved to `{pathOnDisk}`");
			}
		}
		else if (!existsInSet)
		{
			// The file is on disk but is not part of the documentation set: only markdown and images are published
			processor.EmitWarning(
				link,
				$"`{url}` exists in the repository but is not published with the documentation, so this link will be broken after deploy. " +
					"Only markdown files and images (png, jpg, jpeg, gif, svg) are published. " +
					"Link to the file using its raw GitHub URL instead (https://raw.githubusercontent.com/<org>/<repo>/<branch>/<path>)."
			);
		}
	}

	private static bool DecodedSpacesPathExists(ParserContext context, string includeFrom, string url)
	{
		var decoded = url.Replace("%20", " ", StringComparison.Ordinal);
		return context.Build.ReadFileSystem.File.Exists(Path.GetFullPath(Path.Join(includeFrom, decoded.TrimStart('/'))));
	}

	private static void ProcessLinkText(
		InlineProcessor processor,
		LinkInline link,
		MarkdownFile? markdown,
		string? anchor,
		string url,
		IFileInfo file
	)
	{
		if (link.FirstChild != null && string.IsNullOrEmpty(anchor))
			return;

		if (markdown is null && link.FirstChild == null)
		{
			processor.EmitWarning(
				link,
				$"'{url}' could not be resolved to a markdown file while creating an auto text link, '{file.FullName}' does not exist."
			);
			return;
		}

		var title = markdown?.Title;

		if (!string.IsNullOrEmpty(anchor))
		{
			if (markdown is not null)
				ValidateAnchor(processor, markdown, anchor, link);
			if (link.FirstChild == null && (markdown?.PageTableOfContent.TryGetValue(anchor, out var heading) ?? false))
				title += " > " + heading.Heading;
		}

		if (link.FirstChild == null && !string.IsNullOrEmpty(title))
			_ = link.AppendChild(new LiteralInline(title));
	}

	public static IFileInfo ResolveFile(ParserContext context, string url) =>
		string.IsNullOrWhiteSpace(url)
			? context.MarkdownSourcePath
			: url.StartsWith('/')
				? context
					.Build
					.ReadFileSystem
					.FileInfo
					.New(Path.Join(context.Build.DocumentationSourceDirectory.FullName, url.TrimStart('/')))
				: context.Build.ReadFileSystem.FileInfo.New(Path.Join(context.MarkdownSourcePath.Directory!.FullName, url));

	private static void ValidateAnchor(InlineProcessor processor, MarkdownFile markdown, string anchor, LinkInline link)
	{
		if (!markdown.Anchors.Contains(anchor))
			processor.EmitError(link, $"`{anchor}` does not exist in {markdown.RelativePath}.");
	}

	private static void UpdateLinkUrl(LinkInline link, MarkdownFile? linkMarkdown, string url, ParserContext context, string? anchor)
	{
		var newUrl = url;
		if (linkMarkdown is not null)
		{
			if (
				context.NavigationTraversable.NavigationDocumentationFileLookup.TryGetValue(linkMarkdown, out var navigationLookup)
				&& !string.IsNullOrEmpty(navigationLookup.Url)
			)
			{
				// Navigation URLs are absolute and start with /
				// Apply the same prefix handling as UpdateRelativeUrl would for absolute paths
				newUrl = navigationLookup.Url;
				var urlPathPrefix = context.Build.UrlPathPrefix ?? string.Empty;
				if (!string.IsNullOrWhiteSpace(urlPathPrefix) && !newUrl.StartsWith(urlPathPrefix))
					newUrl = $"{urlPathPrefix.TrimEnd('/')}{newUrl}";
			}
		}
		else
			newUrl = UpdateRelativeUrl(context, url);

		if (newUrl.EndsWith(".md"))
		{
			newUrl = newUrl.EndsWith($"{Path.DirectorySeparatorChar}index.md")
				? newUrl.Remove(newUrl.LastIndexOf("index.md", StringComparison.Ordinal), "index.md".Length)
				: newUrl.Remove(newUrl.LastIndexOf(".md", StringComparison.Ordinal), ".md".Length);
		}

		// TODO this is hardcoded should be part of extension system
		if (newUrl.EndsWith(".toml"))
			newUrl = newUrl[..^5];

		link.Url = !string.IsNullOrEmpty(anchor) ? newUrl == context.CurrentUrlPath ? $"#{anchor}" : $"{newUrl}#{anchor}" : newUrl;
	}

	// TODO revisit when we refactor our documentation set graph
	// This method grew too complex, we need to revisit our documentation set graph generation so we can ask these questions
	// on `DocumentationFile` that are mostly precomputed
	public static string UpdateRelativeUrl(ParserContext context, string url)
	{
		var urlPathPrefix = !string.IsNullOrWhiteSpace(context.Build.UrlPathPrefix) ? context.Build.UrlPathPrefix : "/";
		var baseUri = new UriBuilder("http", "localhost", 80, urlPathPrefix[^1] != '/' ? $"{urlPathPrefix}/" : urlPathPrefix).Uri;

		var fi = context.MarkdownSourcePath;

		var newUrl = url;
		if (!newUrl.StartsWith('/') && !string.IsNullOrEmpty(newUrl))
		{
			var path = Path.GetFullPath(fi.FileSystem.Path.Join(fi.Directory!.FullName, newUrl));
			var pathInfo = fi.FileSystem.FileInfo.New(path);
			pathInfo = pathInfo.EnsureSubPathOf(context.Configuration.ScopeDirectory, newUrl);
			var relativePath = fi
				.FileSystem
				.Path
				.GetRelativePath(context.Configuration.ScopeDirectory.FullName, pathInfo.FullName)
				.OptionalWindowsReplace();

			// if we are trying to resolve a relative url from a _snippet folder ensure we eat the _snippet folder
			// as it's not part of url by chopping of the extra parent navigation
			if (newUrl.StartsWith("../") && context.TryFindDocument(context.MarkdownSourcePath) is SnippetFile snippet)
			{
				//figure out how many nested folders inside `_snippets` we need to ignore.
				var d = snippet.SourceFile.Directory;
				var offset = 0;
				while (d is not null && d.Name != "_snippets")
				{
					d = d.Parent;
					if (d is not null && d.Name != "_snippets")
						offset++;
				}

				//Because we ignore these folders in the url structure we need to eat the relative paths
				while (offset >= 0 && newUrl.StartsWith("../"))
				{
					newUrl = newUrl[3..];
					offset--;
				}

				newUrl = new Uri(baseUri, $"{snippet.RelativeFolder.TrimEnd('/')}/{url.TrimStart('/')}").AbsolutePath;
			}
			else
				newUrl = new Uri(baseUri, relativePath).AbsolutePath;
		}

		if (context.Build.BuildType == BuildType.Assembler && context.TryFindDocument(fi) is MarkdownFile currentMarkdown)
		{
			// Acquire navigation-aware path
			if (context.NavigationTraversable.NavigationDocumentationFileLookup.TryGetValue(currentMarkdown, out var currentNavigation))
			{
				// Check if we're handling relative to an index file, which has an unique URL resolution rule
				var baseUrl = currentMarkdown.FileName.Equals("index.md", StringComparison.OrdinalIgnoreCase)
					? $"{currentNavigation.Url.TrimEnd('/')}/"
					: currentNavigation.Url;

				var uri = new Uri(new UriBuilder("http", "localhost", 80, baseUrl).Uri, url);
				newUrl = uri.AbsolutePath;
			}
			else
				context.EmitError(
					$"Failed to acquire navigation for current markdown file '{currentMarkdown.FileName}' while resolving relative url '{url}'."
				);
		}

		// When running on Windows, path traversal results must be normalized prior to being used in a URL
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			newUrl = newUrl.Replace('\\', '/');
			if (newUrl.Length > 2 && newUrl[1] == ':')
				newUrl = newUrl[2..];
		}

		if (!string.IsNullOrWhiteSpace(newUrl) && !string.IsNullOrWhiteSpace(urlPathPrefix) && !newUrl.StartsWith(urlPathPrefix))
			newUrl = new Uri(baseUri, newUrl.TrimStart('/')).AbsolutePath;

		// eat overall path prefix since its gets appended later
		return newUrl;
	}

	private static bool IsCrossLink([NotNullWhen(true)] Uri? uri) => CrossLinkValidator.IsCrossLink(uri);

	private static bool IsPassthroughCustomProtocolScheme(string scheme) =>
		scheme.Equals("cursor", StringComparison.OrdinalIgnoreCase) || scheme.StartsWith("vscode", StringComparison.OrdinalIgnoreCase);
}
