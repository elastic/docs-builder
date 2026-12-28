// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Microsoft.AspNetCore.Html;

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.SectionLinks;

public sealed record SectionLink(string Label, string Anchor);

/// <summary>
/// One row above an operation's description that stays under the header as the reader scrolls; the scroll-spy of the
/// page marks the part in view. Once it pins, a row above it says which operation this is.
/// </summary>
public sealed record SectionLinksModel
{
	public required IReadOnlyList<SectionLink> Links { get; init; }

	/// <summary>The operation's title, shown once the bar pins. Empty for no title row.</summary>
	public string? Title { get; init; }

	/// <summary>Rendered markup shown before the title, such as the operation's methods.</summary>
	public HtmlString? TitleLead { get; init; }

	/// <summary>Rendered markup at the end of the row, such as the Expand all button.</summary>
	public HtmlString? Action { get; init; }
}
