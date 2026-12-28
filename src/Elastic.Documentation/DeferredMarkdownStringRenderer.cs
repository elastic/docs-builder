// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;

namespace Elastic.Documentation;

/// <summary>
/// A renderer that is handed to a component before the renderer exists, so the component can start work that does not
/// render yet. It renders through the renderer given to <see cref="Attach"/>.
/// </summary>
public sealed class DeferredMarkdownStringRenderer : IMarkdownStringRenderer
{
	private volatile IMarkdownStringRenderer? _inner;

	public void Attach(IMarkdownStringRenderer renderer) => _inner = renderer;

	private IMarkdownStringRenderer Inner =>
		_inner ?? throw new InvalidOperationException("The markdown renderer was used before it was attached.");

	public string Render(string markdown, IFileInfo? source) => Inner.Render(markdown, source);

	public string RenderPreservingFirstHeading(string markdown, IFileInfo? source) => Inner.RenderPreservingFirstHeading(markdown, source);

	public MarkdownRenderResult RenderPreservingFirstHeadingWithMetadata(string markdown, IFileInfo? source) =>
		Inner.RenderPreservingFirstHeadingWithMetadata(markdown, source);

	public string RenderApiDescription(string markdown, IFileInfo? source, ApiDescriptionOrigin? origin) =>
		Inner.RenderApiDescription(markdown, source, origin);

	public IReadOnlyList<HeadingItem> ReadApiDescriptionHeadings(string markdown, IFileInfo? source) =>
		Inner.ReadApiDescriptionHeadings(markdown, source);
}
