// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.RailFacts;

/// <summary>Where the facts sit on an API page. The rail copy shows beside wide pages and the inline copy under the intro on narrow ones.</summary>
public enum RailFactsPlacement
{
	Plain,
	Rail,
	Inline
}

/// <summary>One value of a fact: plain text, a URL in a copy field, or a link.</summary>
public sealed record RailFactValue
{
	public required string Text { get; init; }

	/// <summary>Shows the text as code in a field with a copy button.</summary>
	public bool Copyable { get; init; }

	/// <summary>Said under a copyable value.</summary>
	public string? Description { get; init; }

	/// <summary>Makes the value a link to the reference documentation.</summary>
	public string? Href { get; init; }

	/// <summary>The link leaves the documentation, so it opens in a new tab.</summary>
	public bool External { get; init; }
}

/// <summary>A label and its values. A stacked fact puts one value under the other, which a list of URLs needs.</summary>
public sealed record RailFact(string Label, IReadOnlyList<RailFactValue> Values)
{
	public bool Stacked { get; init; }
}

public sealed record RailFactsModel
{
	public required IReadOnlyList<RailFact> Facts { get; init; }
	public RailFactsPlacement Placement { get; init; } = RailFactsPlacement.Plain;

	public string CssClass =>
		Placement == RailFactsPlacement.Plain
			? "api-rail-facts"
			: $"api-rail-facts api-rail-facts--{Placement.ToString().ToLowerInvariant()}";
}
