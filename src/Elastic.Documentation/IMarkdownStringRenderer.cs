// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;

namespace Elastic.Documentation;

public readonly record struct MarkdownRenderResult(string Html, string? Title, string? MetaTitle);

/// <summary>Where an API description comes from: the spec file and branch it is read from, and the page it renders on.</summary>
public sealed record ApiDescriptionOrigin(string SpecFile, string Branch, string PageUrl);

public interface IMarkdownStringRenderer
{
	string Render(string markdown, IFileInfo? source);

	/// <summary>
	/// Renders markdown without removing the first level-1 heading. <see cref="Render"/> strips it so the layout can render the title separately; API intro/outro pages keep the hash heading as the main title in HTML.
	/// </summary>
	string RenderPreservingFirstHeading(string markdown, IFileInfo? source) => Render(markdown, source);

	/// <summary>
	/// Renders markdown without removing the first level-1 heading and returns its page metadata.
	/// </summary>
	MarkdownRenderResult RenderPreservingFirstHeadingWithMetadata(string markdown, IFileInfo? source) =>
		new(RenderPreservingFirstHeading(markdown, source), null, null);

	/// <summary>
	/// Renders OpenAPI description fragments without docset link or code-block validation. Hints about its links point at
	/// <paramref name="origin"/> when given, because <paramref name="source"/> is a file the build makes up.
	/// </summary>
	string RenderApiDescription(string markdown, IFileInfo? source, ApiDescriptionOrigin? origin) => Render(markdown, source);

	/// <summary>
	/// Returns the headings that <see cref="RenderApiDescription"/> renders for the same markdown, with the slugs of their anchor ids.
	/// </summary>
	IReadOnlyList<HeadingItem> ReadApiDescriptionHeadings(string markdown, IFileInfo? source) => [];
}

public class NoopMarkdownStringRenderer : IMarkdownStringRenderer
{
	private NoopMarkdownStringRenderer() { }

	public static NoopMarkdownStringRenderer Instance { get; } = new();

	/// <inheritdoc />
	public string Render(string markdown, IFileInfo? source) => string.Empty;
}
