// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Primitives.Method;

namespace Elastic.Documentation.Site.Components.Navigation.Finder;

/// <summary>What the finder is showing. <see cref="Live"/> is the working control; the others are open, inert specimens of a state.</summary>
public enum FinderState
{
	Live,
	Results,
	NoResults
}

/// <param name="Path">The breadcrumb of the page, such as "Elasticsearch API / Security".</param>
/// <param name="Title">Markup with the matched words in <c>mark</c> elements.</param>
/// <param name="Method">The HTTP method of an API operation; null for a page.</param>
/// <param name="Route">The route of an API operation; null for a page.</param>
public sealed record FinderResult(string Path, string Title, HttpVerb? Method = null, string? Route = null, bool Selected = false);

/// <summary>Where a finder asks. <see cref="Navigation" /> is the navigation search, narrowed by <see cref="FinderModel.Type" />; <see cref="Site" /> is the docs search across the whole site, which an isolated build answers from its own index.</summary>
public enum FinderSource
{
	Navigation,
	Site
}

public sealed record FinderModel
{
	/// <summary>Prefix for ids, so a second finder on one page never shares an id.</summary>
	public string Id { get; init; } = "finder";

	public string Label { get; init; } = "Search the APIs";
	public string Placeholder { get; init; } = "Explore APIs";

	/// <summary>What the finder searches: <c>api</c>, <c>docs</c> or <c>all</c>. Sent to the navigation search as its type filter.</summary>
	public string Type { get; init; } = "api";

	public FinderSource Source { get; init; } = FinderSource.Navigation;

	/// <summary>The key that focuses the field, shown at its end and wired by the script.</summary>
	public IReadOnlyList<string> Shortcut { get; init; } = ["/"];

	/// <summary>The large field of a landing page hero, against the compact one of a sidebar.</summary>
	public bool Large { get; init; }

	public FinderState State { get; init; } = FinderState.Live;
	public string Query { get; init; } = string.Empty;
	public IReadOnlyList<FinderResult> Results { get; init; } = [];

	public bool Live => State is FinderState.Live;

	public string StatusText => State switch
	{
		FinderState.Results => $"{Results.Count} {(Results.Count == 1 ? "result" : "results")}.",
		FinderState.NoResults => "No results.",
		_ => string.Empty
	};
}
