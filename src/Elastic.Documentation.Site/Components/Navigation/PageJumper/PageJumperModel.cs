// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Navigation.PageJumper;

/// <summary>What a page jumper is showing. Only <see cref="Closed" /> is the live field; the others are open specimens of a state.</summary>
public enum PageJumperState
{
	Closed,
	Idle,
	Loading,
	Results,
	NoResults
}

/// <param name="Group">The section the result belongs to, such as Guides or APIs.</param>
/// <param name="Excerpt">Markup with the matched words in <c>mark</c> elements.</param>
public sealed record PageJumperResult(string Group, string Path, string Title, string Excerpt, bool Selected = false);

/// <summary>A search field that lists matching pages in a panel under it as you type, with no dialog. Without script it submits to the search page.</summary>
public sealed record PageJumperModel
{
	public string Id { get; init; } = "page-jumper";
	public string Label { get; init; } = "Jump to a page";
	public string Placeholder { get; init; } = "Jump to a page";
	public string Action { get; init; } = "/search";

	/// <summary>Anything but <see cref="PageJumperState.Closed" /> draws the panel open and inert, to show that state.</summary>
	public PageJumperState State { get; init; } = PageJumperState.Closed;

	public string Query { get; init; } = string.Empty;
	public IReadOnlyList<PageJumperResult> Results { get; init; } = [];

	public bool Live => State is PageJumperState.Closed;

	public bool PanelOpen => State is not (PageJumperState.Closed or PageJumperState.Idle);

	public string StatusText => State switch
	{
		PageJumperState.Loading => "Searching…",
		PageJumperState.Results => $"{Results.Count} {(Results.Count == 1 ? "page" : "pages")}.",
		PageJumperState.NoResults => "No pages match.",
		_ => string.Empty
	};
}
