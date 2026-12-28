// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Navigation.IdentityMenu;
using Elastic.Documentation.Site.Components.Navigation.LinkMenu;

namespace Elastic.Documentation.Site.Components.Navigation.RailHead;

/// <summary>The colour family of a section. The stylesheet maps each to a section-tone role.</summary>
public enum RailTone
{
	Default,
	Guides,
	Reference,
	Troubleshoot,
	ReleaseNotes,
	Apis
}

/// <summary>What the find field under the head does.</summary>
public enum RailFindKind
{
	None,

	/// <summary>Filters the rows of the tree below as you type. Script reveals it; the page is complete without it.</summary>
	Filter,

	/// <summary>The live finder: searches the navigation search service and lists matches beside the field.</summary>
	Finder
}

/// <param name="Title">The level's name.</param>
/// <param name="Url">Where the row leads: up to that level.</param>
/// <param name="Icon">An icon name from the icon set.</param>
public sealed record RailHeadLevel(string Title, string Url, string Icon = SectionIdentity.NeutralIcon, string? IconSvg = null);

public sealed record RailHeadFind(RailFindKind Kind, string Placeholder, string Label)
{
	public static RailHeadFind None { get; } = new(RailFindKind.None, string.Empty, string.Empty);
	public static RailHeadFind FilterSection { get; } = new(RailFindKind.Filter, "Filter this section", "Filter this section");
	public static RailHeadFind ExploreApis { get; } = new(RailFindKind.Finder, "Explore APIs", "Search the APIs");
}

/// <summary>
/// The top of the left rail, the same on every page: the levels above the current section as flat rows, the current section as one
/// highlighted row (icon, title, version menu), and a find field. The tree follows it.
/// </summary>
public sealed record RailHeadModel
{
	/// <summary>Prefix for ids, so a second head on one page never shares one.</summary>
	public string Id { get; init; } = "rail-head";

	/// <summary>The levels above the current one, outermost first. Each row links up to its level. All of them are shown.</summary>
	public IReadOnlyList<RailHeadLevel> Levels { get; init; } = [];

	public required string Title { get; init; }

	/// <summary>The section's own page. Null leaves the title as plain text.</summary>
	public string? Url { get; init; }

	public string? Icon { get; init; }

	/// <summary>A product mark as inline SVG, such as the Elastic mark of an API. It keeps its own colours and replaces <see cref="Icon"/>.</summary>
	public string? IconSvg { get; init; }

	/// <summary>Draws <see cref="Icon"/> as the Elastic mark does: a quiet tile that keeps the icon's own colours.</summary>
	public bool Mark { get; init; }

	public RailTone Tone { get; init; } = RailTone.Default;

	/// <summary>The text on the menu button, such as the version in use.</summary>
	public string? Chip { get; init; }

	/// <summary>What the menu offers: the versions, then the sibling sections. No groups, no button.</summary>
	public IReadOnlyList<IdentityMenuGroup> Groups { get; init; } = [];

	public RailHeadFind Find { get; init; } = RailHeadFind.None;

	/// <summary>A specimen of the open menu: drawn in the page and inert, so a style guide can show it without script.</summary>
	public bool Open { get; init; }

	public bool HasMenu => Groups.Count > 0;

	public string ToneSlug => Tone switch
	{
		RailTone.Guides => "guides",
		RailTone.Reference => "reference",
		RailTone.Troubleshoot => "troubleshoot",
		RailTone.ReleaseNotes => "release-notes",
		RailTone.Apis => "apis",
		_ => "default"
	};

	public string TriggerLabel => Chip is null ? $"{Title} menu" : $"{Title}, {Chip}. Change version or section";

	private static int? MajorOf(string label)
	{
		var dot = label.IndexOf('.', StringComparison.Ordinal);
		return dot > 0 && int.TryParse(label.AsSpan(0, dot), out var major) ? major : null;
	}

	/// <summary>Adds the site's sections to the menu, unless it already lists them. The sections of an assembled site live in the top navigation, not in the tree.</summary>
	public RailHeadModel WithSections(IReadOnlyList<IdentityMenuItem> sections) =>
		sections.Count < 2 || Groups.Any(g => g.Title == RailHeads.SiblingsTitle)
			? this
			: this with { Groups = [.. Groups, new IdentityMenuGroup(RailHeads.SiblingsTitle, sections)] };

	/// <summary>Names the version on a page that has none to choose from, such as an index page with no legacy mapping, so the head reads the same as its sub pages.</summary>
	public RailHeadModel WithVersionChip(string? version) =>
		Chip is null && !string.IsNullOrWhiteSpace(version) ? this with { Chip = version } : this;

	/// <summary>Puts a version choice first in the menu. The page knows its versions, the shared navigation does not.</summary>
	public RailHeadModel WithVersions(LinkMenuModel? versions)
	{
		if (versions is null || versions.Items.Count == 0)
			return this;

		var all = versions.Items.Select(v => new IdentityMenuItem(v.Title, v.Url, v.Active)).ToList();
		var topMajor = all.Max(v => MajorOf(v.Label));
		var items = all.Where(v => MajorOf(v.Label) is null || MajorOf(v.Label) == topMajor).ToList();
		if (versions.Footer is { } footer)
			items.Add(new IdentityMenuItem(footer.Title, footer.Url));
		// The current major stays in the list; every older major is one row that opens its versions.
		var folds = all
			.Where(v => MajorOf(v.Label) is { } major && major != topMajor)
			.GroupBy(v => MajorOf(v.Label)!.Value)
			.OrderByDescending(g => g.Key)
			.Select(g => new IdentityMenuFold($"{g.Key}.x", [.. g]))
			.ToList();
		var group = new IdentityMenuGroup(versions.Label, items) { Folds = folds };
		return this with { Chip = versions.TriggerText, Groups = [group, .. Groups] };
	}
}
