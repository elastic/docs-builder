// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Site.Components.Navigation.LinkMenu;
using Elastic.Documentation.Site.Components.Navigation.NavSide;
using Elastic.Documentation.Site.Components.Navigation.RailHead;
using Elastic.Documentation.Site.Navigation;
using RazorSlices;

namespace Elastic.Documentation.Navigation.Tests.DesignSystem;

public class RailHeadRenderingTests
{
	private static readonly (string Name, RailHeadModel Model)[] Cases =
	[
		("SectionWithVersion", RailHeadExamples.SectionWithVersion),
		("DrilledIn", RailHeadExamples.DrilledIn),
		("Plain", RailHeadExamples.Plain),
		("Api", RailHeadExamples.Api),
		("FourLevels", RailHeadExamples.FourLevels),
		("MenuOpen", RailHeadExamples.MenuOpen)
	];

	public static IEnumerable<string> CaseNames() => Cases.Select(c => c.Name);

	[Test]
	[MethodDataSource(nameof(CaseNames))]
	public async Task Example_RendersTheHead(string name)
	{
		var model = Cases.First(c => c.Name == name).Model;
		var html = await _RailHead.Create(model).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchHtmlSnapshot(DocsHtml.Body(), options: new SnapshotOptions { NameReplacesArguments = true }, name: name);
	}

	private static NavigationRenderModel Nav(Func<NavigationRenderModel, NavigationRenderModel>? change = null) =>
		(change ?? (n => n))(NavSideExamples.Navigation);

	[Test]
	public void FromNavigation_Island_HasItsBackLinksAsLevelsWithTheSectionIcon()
	{
		var head = RailHeads.FromNavigation(
			Nav(n => n with { BackLinks = [new IslandBackLink("Reference", "/r"), new IslandBackLink("Elasticsearch", "/r/es")] })
		);

		head
			.Levels
			.Select(l => (l.Title, l.Url, l.Icon))
			.Should()
			.Equal(("Reference", "/r", "list_bullet"), ("Elasticsearch", "/r/es", SectionIdentity.NeutralIcon));
		head.Title.Should().Be("Elasticsearch");
	}

	[Test]
	public void FromNavigation_TitledTree_LinksTheTitleToTheIndexTheOverviewRowStandsFor()
	{
		var head = RailHeads.FromNavigation(NavSideExamples.Navigation);

		head.Url.Should().Be("#");
		RailHeads.FromNavigation(NavSideExamples.TopLevel).Url.Should().Be("#");
	}

	[Test]
	[Arguments("Guides", RailTone.Guides, "documentation")]
	[Arguments("Reference", RailTone.Reference, "list_bullet")]
	[Arguments("Troubleshoot", RailTone.Troubleshoot, "wrench")]
	[Arguments("Release notes", RailTone.ReleaseNotes, "refresh_time")]
	[Arguments("APIs", RailTone.Apis, "code")]
	[Arguments("Something else", RailTone.Default, SectionIdentity.NeutralIcon)]
	public void SectionIdentity_MapsASectionToItsToneAndIcon(string title, RailTone tone, string icon)
	{
		SectionIdentity.ToneFor(title).Should().Be(tone);
		SectionIdentity.IconFor(title).Should().Be(icon);
	}

	[Test]
	public void FromNavigation_IslandKeepsTheToneOfItsTopLevelSection()
	{
		var head = RailHeads.FromNavigation(Nav(n => n with { CurrentTopLevelNavigationTitle = "Troubleshoot" }));

		head.Tone.Should().Be(RailTone.Troubleshoot);
	}

	[Test]
	public void FromNavigation_Dropdown_ListsTheSiblingSectionsAndMarksTheCurrentOne()
	{
		var head = RailHeads.FromNavigation(
			Nav(
				n =>
					n with
					{
						IsUsingNavigationDropdown = true,
						DropdownItems =
						[
							new NavigationDropdownItem("Guides", "/g", false),
							new NavigationDropdownItem("Reference", "/r", true)
						]
					}
			)
		);

		var group = head.Groups.Should().ContainSingle().Subject;
		group.Title.Should().Be(RailHeads.SiblingsTitle);
		group.Items.Select(i => (i.Label, i.Selected)).Should().Equal(("Guides", false), ("Reference", true));
	}

	[Test]
	public void WithVersions_PutsTheVersionListFirstAndNamesTheCurrentOneOnTheButton()
	{
		var versions = new LinkMenuModel
		{
			Id = "v",
			Label = "Version",
			Current = "9.0",
			Items = [new LinkMenuItem("9.0", "/9", true), new LinkMenuItem("8.19", "/8")],
			Footer = new LinkMenuItem("All versions", "/all")
		};
		var head = RailHeadExamples
			.Plain
			.WithVersions(versions)
			.WithSections(
				RailHeads.SectionsOf(
					new TopNavRenderModel([
						new TopNavLinkItem("Guides", "/g", false, "g"),
						new TopNavLinkItem("Reference", "/r", false, "r"),
						new TopNavLinkItem("Elastic", "https://elastic.co", true)
					]),
					"r"
				)
			);

		head.Chip.Should().Be("9.0");
		head.Groups.Select(g => g.Title).Should().Equal("Version", RailHeads.SiblingsTitle);
		head.Groups[0].Items.Select(i => i.Label).Should().Equal("9.0", "All versions");
		head.Groups[0].Folds.Select(f => (f.Label, f.Items.Count)).Should().Equal(("8.x", 1));
		head.Groups[1].Items.Select(i => (i.Label, i.Selected)).Should().Equal(("Guides", false), ("Reference", true));
	}

	[Test]
	public void WithVersions_FoldsOlderMajorsAndOpensTheOneHoldingTheCurrentVersion()
	{
		var versions = new LinkMenuModel
		{
			Id = "v",
			Label = "Version",
			Current = "8.18",
			Items =
			[
				new LinkMenuItem("9.1", "/91"),
				new LinkMenuItem("8.19", "/819"),
				new LinkMenuItem("8.18", "/818", true),
				new LinkMenuItem("7.17", "/717")
			]
		};

		var group = RailHeadExamples.Plain.WithVersions(versions).Groups[0];

		group.Items.Select(i => i.Label).Should().Equal("9.1");
		group.Folds.Select(f => (f.Label, f.Open)).Should().Equal(("8.x", true), ("7.x", false));
	}

	[Test]
	public void WithVersionChip_NamesTheVersionOfAPageWithNoneToChoose_AndLeavesAChoiceAlone()
	{
		RailHeadExamples.Plain.WithVersionChip("9.0+").Chip.Should().Be("9.0+");
		RailHeadExamples.SectionWithVersion.WithVersionChip("8.0").Chip.Should().Be(RailHeadExamples.SectionWithVersion.Chip);
		RailHeadExamples.Plain.WithVersionChip(null).Chip.Should().BeNull();
	}

	[Test]
	public void Head_WithoutAnythingToChoose_HasNoMenuButton()
	{
		RailHeadExamples.Plain.HasMenu.Should().BeFalse();
		RailHeadExamples.SectionWithVersion.HasMenu.Should().BeTrue();
	}

	[Test]
	public void Sidebar_CarriesTheHeadThroughMarkingThePage()
	{
		var rendered = new NavigationRenderResult
		{
			Id = "x",
			Html = "<ul class=\"nav-tree\"><li class=\"nav-tree__item\"><a class=\"nav-tree__link\" href=\"/a\"></a></li></ul>",
			RailHead = RailHeadExamples.SectionWithVersion
		};

		NavigationCurrentMarker.Apply(rendered, "/a").Sidebar.Head.Should().BeSameAs(RailHeadExamples.SectionWithVersion);
		new NavigationRenderResult { Id = "y", Html = "<ul></ul>" }.Sidebar.Head.Should().BeNull();
	}
}
