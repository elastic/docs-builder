// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.Icons;
using Elastic.Markdown.IO;

namespace Elastic.Markdown.Layout;

/// <summary>One tile of a directory page: an entry of the section's navigation with what its own index page says about it.</summary>
public sealed record DirectoryEntry(string Title, string Url, string? Description, string? IconSvg, IReadOnlyList<DirectoryChild> Children);

/// <summary>A section one level below a tile: it is listed on the tile so a reader can go straight to it.</summary>
public sealed record DirectoryChild(string Title, string Url);

/// <summary>Builds the tiles of a <see cref="MarkdownPageLayout.Directory"/> page from the navigation, so the page follows <c>navigation_preview.yml</c> instead of a list kept by hand.</summary>
public static class DirectoryEntries
{
	/// <summary>The visible entries one level below the page's own navigation node, in the order the navigation lists them.</summary>
	public static IReadOnlyList<DirectoryEntry> From(INavigationItem current)
	{
		if (current is not INodeNavigationItem<INavigationModel, INavigationItem> node)
			return [];
		return [
			.. node
				.NavigationItems
				.Where(item => !item.Hidden && item.Url != node.Url)
				.Select(item => new DirectoryEntry(item.NavigationTitle, item.Url, DescriptionOf(item), IconOf(item), ChildrenOf(item)))
		];
	}

	/// <summary>
	/// The layout of the page: the one the navigation file names for the section the page indexes, otherwise the one in its frontmatter.
	/// </summary>
	public static MarkdownPageLayout? LayoutOf(MarkdownPageLayout? frontMatter, INavigationItem current)
	{
		var node = current as IAssignablePageLayout
			?? (current.Parent is INodeNavigationItem<INavigationModel, INavigationItem> parent && ReferenceEquals(parent.Index, current)
				? parent as IAssignablePageLayout
				: null);
		return node?.PageLayoutOverride switch
		{
			"directory" => MarkdownPageLayout.Directory,
			_ => frontMatter
		};
	}

	/// <summary>The link to the site's API section when the navigation declares one, so a site without APIs shows no callout.</summary>
	public static string? ApiUrl(TopNavRenderModel? topNav) =>
		topNav?.Items.OfType<TopNavLinkItem>().FirstOrDefault(link => link.Title == "APIs")?.Url;

	/// <summary>The sections under a tile. Nested islands are the products and areas a reader looks for, so they replace plain folders when there are any.</summary>
	private static IReadOnlyList<DirectoryChild> ChildrenOf(INavigationItem item)
	{
		if (item is not INodeNavigationItem<INavigationModel, INavigationItem> node)
			return [];
		var visible = node.NavigationItems.Where(child => !child.Hidden && child.Url != node.Url).ToList();
		var islands = visible.Where(child => child.IsIsland).ToList();
		return [.. (islands.Count > 0 ? islands : visible).Select(child => new DirectoryChild(child.NavigationTitle, child.Url))];
	}

	private static string? DescriptionOf(INavigationItem item) => item switch
	{
		ILeafNavigationItem<IDocumentationFile> leaf => leaf.Model.Description,
		INodeNavigationItem<INavigationModel, INavigationItem> { Index.Model: IDocumentationFile doc } => doc.Description,
		_ => null
	};

	private static string? IconOf(INavigationItem item)
	{
		var model = item switch
		{
			ILeafNavigationItem<IDocumentationFile> leaf => leaf.Model,
			INodeNavigationItem<INavigationModel, INavigationItem> { Index.Model: IDocumentationFile doc } => doc,
			_ => null
		};
		var productId = (model as MarkdownFile)?.YamlFrontMatter?.Products?.FirstOrDefault()?.Id;
		return ProductIcons.Get(productId) ?? ProductIcons.ForTitle(item.NavigationTitle);
	}
}
