// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Navigation.IdentityMenu;

/// <param name="IconSvg">The item's mark, as inline SVG; null shows none.</param>
public sealed record IdentityMenuItem(string Label, string Url, bool Selected = false, string? IconSvg = null);

/// <param name="Title">The label above the group; null for a group that needs none.</param>
/// <param name="Id">An element id for a group a script finds again after a page swap, such as the versions.</param>
public sealed record IdentityMenuGroup(string? Title, IReadOnlyList<IdentityMenuItem> Items, string? Id = null)
{
	/// <summary>Older entries folded behind a row each, such as every 8.x version behind "8.x". A fold that holds the selected item opens.</summary>
	public IReadOnlyList<IdentityMenuFold> Folds { get; init; } = [];
}

public sealed record IdentityMenuFold(string Label, IReadOnlyList<IdentityMenuItem> Items)
{
	public bool Open => Items.Any(i => i.Selected);
}

public sealed record IdentityMenuModel
{
	/// <summary>The id of the menu popover. Unique per menu on the page.</summary>
	public string Id { get; init; } = "identity-menu";

	/// <summary>What this is, as the trigger names it: the product or API.</summary>
	public required string Title { get; init; }

	/// <summary>The mark beside the title, as inline SVG.</summary>
	public string? IconSvg { get; init; }

	/// <summary>The chip after the title, such as the version in use.</summary>
	public string? Chip { get; init; }

	/// <summary>The choices: versions, products, anything that moves the reader to another page. An empty list leaves a plain heading with no menu.</summary>
	public IReadOnlyList<IdentityMenuGroup> Groups { get; init; } = [];

	/// <summary>A last link below the groups, such as "All APIs".</summary>
	public IdentityMenuItem? Footer { get; init; }

	public bool HasMenu => Groups.Count > 0 || Footer is not null;

	public string TriggerLabel => Chip is null ? Title : $"{Title}, {Chip}";
}
