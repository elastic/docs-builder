// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Site.Components.Navigation.IdentityMenu;
using Elastic.Documentation.Site.Icons;
using Elastic.Documentation.Site.Navigation;

namespace Elastic.Documentation.Site.Components.Navigation.RailHead;

/// <summary>Builds the rail head of a docs page from the navigation model the tree is rendered from.</summary>
public static class RailHeads
{
	public const string SiblingsTitle = "In this section";

	public static RailHeadModel FromNavigation(NavigationRenderModel nav)
	{
		// A titled tree (an island, or a section such as Reference) is named by its heading. Without one the head names the top-level section.
		var titled = nav.TreeHeading is not null;
		var title = nav.TreeHeading ?? nav.CurrentTopLevelNavigationTitle;
		return new RailHeadModel
		{
			Levels =
			[
				.. nav.BackLinks.Select(
					b => new RailHeadLevel(
						b.Title,
						b.Url,
						SectionIdentity.IconFor(b.Title),
						SectionIdentity.TryIconFor(b.Title) is null ? ProductIcons.ForTitle(b.Title) : null
					)
				)
			],
			Title = title,
			Url = titled ? TitleUrl(nav) : nav.CurrentTopLevelUrl,
			Icon = SectionIdentity.TryIconFor(title),
			// A section named like a product shows the product's mark, as its tile on the directory page does.
			IconSvg = SectionIdentity.TryIconFor(title) is null ? ProductIcons.ForTitle(title) : null,
			// An island keeps the colour of the section it sits in, so a reader sees which part of the docs they are in.
			Tone = SectionIdentity.ToneFor(nav.CurrentTopLevelNavigationTitle),
			Groups = Siblings(nav),
			Find = RailHeadFind.FilterSection
		};
	}

	/// <summary>The page a titled tree's heading leads to when the head has no menu to be a button: the index its Overview row also leads to.</summary>
	public static string? TitleUrl(NavigationRenderModel nav)
	{
		if (nav.TreeHeading is null)
			return null;
		var overview = nav.Tree is [{ Kind: NavigationRenderNodeKind.Leaf, NavigationTitle: NavigationRenderModel.OverviewTitle } first, ..]
			? first
			: null;
		return overview?.Url ?? nav.RootIndex?.Url;
	}

	/// <summary>The sections of an assembled site, from its top navigation. A dropdown holds products, not sections, so only links count.</summary>
	public static IReadOnlyList<IdentityMenuItem> SectionsOf(TopNavRenderModel? topNav, string? currentSectionId) =>
		topNav is null
			? []
			: [
				.. topNav
					.Items
					.OfType<TopNavLinkItem>()
					.Where(l => !l.IsExternal)
					.Select(l => new IdentityMenuItem(l.Title, l.Url, l.IsActive(currentSectionId)))
			];

	private static IReadOnlyList<IdentityMenuGroup> Siblings(NavigationRenderModel nav) =>
		nav is { IsUsingNavigationDropdown: true, DropdownItems.Count: > 0 }
			? [
				new IdentityMenuGroup(
					SiblingsTitle,
					[.. nav.DropdownItems.Select(i => new IdentityMenuItem(i.NavigationTitle, i.Url, i.IsActive))]
				)
			]
			: [];
}
