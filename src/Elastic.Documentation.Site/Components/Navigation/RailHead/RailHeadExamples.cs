// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Navigation.IdentityMenu;

namespace Elastic.Documentation.Site.Components.Navigation.RailHead;

public static class RailHeadExamples
{
	private static readonly IdentityMenuGroup Versions = new(
		"Version",
		[new("9.0+", "#", Selected: true), new("8.19", "#"), new("7.17", "#"), new("All versions", "#")]
	);

	private static readonly string[] SectionNames = ["Guides", "Reference", "Troubleshoot", "Release notes"];

	private static IdentityMenuGroup Sections(string current) =>
		new(RailHeads.SiblingsTitle, [.. SectionNames.Select(t => new IdentityMenuItem(t, "#", t == current))]);

	public static RailHeadModel SectionWithVersion { get; } = new()
	{
		Id = "rail-head-section",
		Title = "Reference",
		Url = "#",
		Icon = SectionIdentity.IconFor("Reference"),
		Tone = RailTone.Reference,
		Chip = "9.0+",
		Groups = [Versions, Sections("Reference")],
		Find = RailHeadFind.FilterSection
	};

	public static RailHeadModel DrilledIn { get; } = new()
	{
		Id = "rail-head-drilled",
		Levels = [new("Troubleshoot", "#", SectionIdentity.IconFor("Troubleshoot"))],
		Title = "Observability",
		Url = "#",
		Tone = RailTone.Troubleshoot,
		Chip = "9.0+",
		Groups = [Versions, Sections("Troubleshoot")],
		Find = RailHeadFind.FilterSection
	};

	/// <summary>A section with no versions and no siblings to choose from: the row is plain text and carries no menu.</summary>
	public static RailHeadModel Plain { get; } = new()
	{
		Id = "rail-head-plain",
		Title = "Troubleshoot",
		Icon = SectionIdentity.IconFor("Troubleshoot"),
		Tone = RailTone.Troubleshoot,
		Find = RailHeadFind.FilterSection
	};

	public static RailHeadModel Api { get; } = new()
	{
		Id = "rail-head-api",
		Levels = [new("APIs", "#", SectionIdentity.IconFor("APIs"))],
		Title = "Elasticsearch",
		Icon = "logo_elastic",
		Mark = true,
		Tone = RailTone.Apis,
		Chip = "v9",
		Groups =
		[
			new("Version", [new("v9 (latest)", "#", Selected: true), new("v8", "#")], "api-version-switcher"),
			new("Products", [new("Elasticsearch API", "#", Selected: true), new("Kibana API", "#"), new("Elastic Cloud API", "#")]),
			new(null, [new("All APIs", "#")])
		],
		Find = RailHeadFind.ExploreApis
	};

	/// <summary>Every level is shown, not capped: the head is as tall as the nesting is deep, and a deep tree is rare.</summary>
	public static RailHeadModel FourLevels { get; } = new()
	{
		Id = "rail-head-deep",
		Levels = [new("Reference", "#", SectionIdentity.IconFor("Reference")), new("Elasticsearch", "#"), new("Query DSL", "#")],
		Title = "Compound queries",
		Url = "#",
		Tone = RailTone.Reference,
		Chip = "9.0+",
		Groups = [Versions],
		Find = RailHeadFind.FilterSection
	};

	public static RailHeadModel MenuOpen { get; } = SectionWithVersion with { Id = "rail-head-open", Open = true };

	/// <summary>The current major's versions are listed; every older major is one row that opens its versions, and the one holding the selected version is open.</summary>
	public static RailHeadModel VersionFolds { get; } = SectionWithVersion with
	{
		Id = "rail-head-folds",
		Open = true,
		Groups =
		[
			new("Version", [new("9.1", "#", Selected: true), new("9.0", "#"), new("All versions", "#")])
			{
				Folds = [new("8.x", [new("8.19", "#"), new("8.18", "#")]), new("7.x", [new("7.17", "#")])]
			},
			Sections("Troubleshoot")
		]
	};

	public static ComponentSection Heads { get; } = new(
		"Rail head",
		"The top of the left rail, the same on every page. The levels above the current section are flat rows on one edge, each leading up to its level. The current section is one row with nothing around it at rest: its icon when it has one, the version as a small line over the title, and a chevron. With a menu the whole row is the button that opens the versions (older majors fold behind a row each) and the sibling sections. Then one find field, and the tree.",
		"rail-head",
		[
			ComponentExample.Of("Section with a version", _RailHead.Create, SectionWithVersion),
			ComponentExample.Of("Drilled in, one level up", _RailHead.Create, DrilledIn),
			ComponentExample.Of("Plain section", _RailHead.Create, Plain),
			ComponentExample.Of("API product", _RailHead.Create, Api),
			ComponentExample.Of("Four levels deep", _RailHead.Create, FourLevels),
			ComponentExample.Of("Menu open", _RailHead.Create, MenuOpen),
			ComponentExample.Of("Version folds", _RailHead.Create, VersionFolds)
		]
	);
}
