// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Primitives.CopyButton;

/// <summary>An icon button that copies <see cref="Text"/> to the clipboard. The page script finds it by <c>data-copy</c>.</summary>
public sealed record CopyButtonModel
{
	public required string Text { get; init; }

	/// <summary>The accessible name; the tooltip always reads "Copy".</summary>
	public string Label { get; init; } = "Copy";

	/// <summary>Extra classes, for a caller that styles or binds to its own copy button.</summary>
	public string? ExtraClass { get; init; }

	/// <summary>Draws the copied state, which a script sets with <c>data-copied</c>.</summary>
	public bool Copied { get; init; }

	public string CssClass => string.Join(' ', new[] { "copybtn", ExtraClass }.Where(c => !string.IsNullOrEmpty(c)));
}
