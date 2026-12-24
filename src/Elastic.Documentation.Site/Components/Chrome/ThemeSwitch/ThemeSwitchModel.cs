// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Chrome.ThemeSwitch;

/// <summary>
/// One control for the reader's display preferences: a button that flips light and dark, and a chevron that opens the theme (including true black),
/// contrast and motion options in a popover. The options are radios; script stores the choice.
/// </summary>
public sealed record ThemeSwitchModel
{
	/// <summary>Prefix for the ids that tie each radio and the chevron to its menu. Unique per control on the page.</summary>
	public string Id { get; init; } = "theme";
}
