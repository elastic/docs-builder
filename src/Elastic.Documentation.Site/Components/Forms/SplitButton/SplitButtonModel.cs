// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Navigation.LinkMenu;

namespace Elastic.Documentation.Site.Components.Forms.SplitButton;

/// <summary>How loud a split button is: the main action of a page, a supporting one, or one that stays quiet until pointed at.</summary>
public enum SplitButtonVariant
{
	Primary,
	Secondary,
	Tertiary
}

/// <summary>A primary action with a menu of related actions beside it. The menu is a popover the browser opens and closes.</summary>
public sealed record SplitButtonModel
{
	/// <summary>The id of the menu popover. Unique per control on the page.</summary>
	public string Id { get; init; } = "split-button-menu";

	public SplitButtonVariant Variant { get; init; } = SplitButtonVariant.Primary;

	public required string Label { get; init; }
	public required string Href { get; init; }
	public required string MenuLabel { get; init; }
	public required IReadOnlyList<LinkMenuItem> Items { get; init; }
}
