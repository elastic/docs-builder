// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.Navigation.Floating;
using Elastic.Documentation.Navigation.Isolated.Leaf;
using Elastic.Documentation.Navigation.Isolated.Node;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Navigation.Assembler;

/// <summary>
/// Marks the assembled site-wide navigation root, allowing layouts to discover the
/// configured top nav without knowing the concrete assembler type.
/// </summary>
public interface ISiteNavigationRoot
{
	/// <summary>
	/// The site-wide top navigation when the <c>navigation-preview</c> feature flag is on,
	/// otherwise <c>null</c>. When null the layout falls back to its built-in links.
	/// </summary>
	TopNavRenderModel? TopNav { get; }
}

[DebuggerDisplay("{Url}")]
public class SiteNavigation : IRootNavigationItem<IDocumentationFile, INavigationItem>, INavigationTraversable, ISiteNavigationRoot
{
	private readonly string? _sitePrefix;

	/// <summary>The layouts a <c>layout:</c> entry of the navigation file can name.</summary>
	private static readonly string[] SupportedPageLayouts = ["directory"];

	public SiteNavigation(
		SiteNavigationDefinition siteNavigationFile,
		IDocumentationContext context,
		IReadOnlyCollection<IDocumentationSetNavigation> documentationSetNavigations,
		string? sitePrefix,
		bool navigationPreviewEnabled = false,
		FloatingSectionRegistry? floatingSections = null
	)
	{
		_floatingSections = floatingSections ?? FloatingSectionRegistry.Empty;
		// Normalize sitePrefix to ensure it has a leading slash and no trailing slash
		_sitePrefix = NormalizeSitePrefix(sitePrefix);
		// Initialize root properties
		NavigationRoot = this;
		Parent = null;
		Hidden = false;
		Id = ShortId.Create("site");
		IsUsingNavigationDropdown = false;
		Phantoms = siteNavigationFile.Phantoms;
		DeclaredPhantoms = [.. siteNavigationFile.Phantoms.Select(p => new Uri(p.Source))];
		DeclaredTableOfContents = SiteNavigationDefinition.GetAllDeclaredSources(siteNavigationFile);
		NavigationTitle = "Docs";

		_nodes = [];
		foreach (var setNavigation in documentationSetNavigations)
		{
			foreach (var (identifier, node) in setNavigation.TableOfContentNodes)
			{
				if (!_nodes.TryAdd(identifier, node))
				{
					//TODO configurationFileProvider navigation path
					context.EmitError(context.ConfigurationPath, $"Duplicate navigation identifier: {identifier} in navigation.yml");
				}
			}
		}
		UnseenNodes = [.. _nodes.Keys];
		// Build NavigationItems from SiteTableOfContentsRef items
		var items = new List<INavigationItem>();
		// The root file leafs of the narrative repository act as root leafs for the overall site
		if (_nodes.TryGetValue(new Uri($"{NarrativeRepository.RepositoryName}://"), out var root))
		{
			if (root is INavigationHomeAccessor accessor)
				accessor.HomeProvider = new NavigationHomeProvider(_sitePrefix ?? "/", this);
			root.Parent = this;
			root.Index.Parent = this;
			items.Add(root.Index);
			foreach (var narrativeChild in root.NavigationItems)
			{
				if (narrativeChild is not (ILeafNavigationItem<INavigationModel> or IFloatingSectionRoot))
					continue;
				narrativeChild.Parent = root;
				items.Add(narrativeChild);
			}
		}

		var index = items.Count;

		foreach (var entry in siteNavigationFile.TableOfContents)
		{
			if (
				entry.Value is SiteSectionRef { FloatingKind: { } floatingKind } floatingRef
				&& CreateFloatingHub(floatingRef, floatingKind, ref index) is { } hub
			)
			{
				items.Add(hub);
			}
			else if (entry.Value is SiteSectionRef sectionRef && !sectionRef.IsExternal && sectionRef.Children.Count > 0)
			{
				// Section with children becomes a real tree node (island) that groups its
				// toc roots. FindIslandRoot() and CreateBackLinks then emit the correct
				// "← Guides" back-link on any page within those roots.
				var sectionNav = new SectionNavigation(sectionRef.Title) { Parent = this };

				var sectionChildren = new List<INavigationItem>();
				foreach (var childRef in sectionRef.Children)
				{
					var childItem = CreateSiteTableOfContentsNavigation(childRef, index++, context, sectionNav, sectionNav);
					if (childItem is not null)
						sectionChildren.Add(childItem);
				}

				// Resolve section URL from first child once children are built.
				var firstChildUrl = sectionChildren.OfType<IRootNavigationItem<INavigationModel, INavigationItem>>().FirstOrDefault()?.Index.Url;
				if (firstChildUrl is not null)
					sectionNav.Url = firstChildUrl;

				((IAssignableChildrenNavigation)sectionNav).SetNavigationItems(sectionChildren);
				PromoteSectionListingIslands(sectionNav);
				items.Add(sectionNav);
			}
			else if (entry.Value is SiteTableOfContentsRef tocRef)
			{
				var navItem = CreateSiteTableOfContentsNavigation(tocRef, index++, context, this, null);
				if (navItem is not null)
				{
					if (navItem is IAssignableIslandNavigation assignable)
						assignable.IsIsland = true;
					items.Add(navItem);
				}
			}
		}

		var indexNavigation = items.QueryIndex<IDocumentationFile>(this, "/index.md", out var navigationItems);
		Index = indexNavigation;
		NavigationItems = navigationItems;
		_ = this.UpdateNavigationIndex(context);
		foreach (var node in UnseenNodes)
		{
			// impossible since unseen nodes are build from _nodes
			if (!_nodes.TryGetValue(node, out var value))
				continue;
			if (!DeclaredPhantoms.Contains(node))
				context.EmitHint(context.ConfigurationPath, $"Navigation does not explicitly declare: {node} as a phantom");

			// ensure the parent of phantom nodes is `SiteNavigation`
			value.Parent = this;
		}

		// Build positional navigation lookup tables from all navigation items in a single traversal
		NavigationDocumentationFileLookup = [];
		NavigationIndexedByOrder = this.BuildNavigationLookups(NavigationDocumentationFileLookup);

		// Top nav is only built when the navigation-preview flag is on.
		// Index.Url values are resolved above so SectionTopNavBuilder can read them here.
		TopNav = navigationPreviewEnabled ? SectionTopNavBuilder.Build(this, siteNavigationFile) : null;
	}

	/// <inheritdoc cref="ISiteNavigationRoot.TopNav"/>
	public TopNavRenderModel? TopNav { get; }

	private readonly FloatingSectionRegistry _floatingSections;
	private readonly List<IFloatingSection> _mountedFloatingSections = [];

	/// <summary>The floating sections that <c>navigation.yml</c> mounts, in navigation order.</summary>
	public IReadOnlyList<IFloatingSection> FloatingSections => _mountedFloatingSections;

	/// <summary>
	/// Fills the children of every mounted floating section. The roots exist from construction, so this can run
	/// when the content is ready, but it must run before anything walks the children, such as the sitemap.
	/// </summary>
	public Task ResolveFloatingSectionsAsync(Cancel ctx) =>
		Task.WhenAll(_mountedFloatingSections.Select(section => section.ResolveAsync(ctx)));

	/// <summary>
	/// A <c>floating: &lt;kind&gt;</c> section becomes a node whose children are the roots of every floating section of
	/// that kind the build offers. It returns <c>null</c> when there are none, so the section keeps its other
	/// behaviour, such as an external link, and a build without those sections is unchanged.
	/// </summary>
	private SectionNavigation? CreateFloatingHub(SiteSectionRef sectionRef, string kind, ref int index)
	{
		var sections = _floatingSections.GetSections(kind);
		if (sections.Count == 0)
			return null;

		var hub = new SectionNavigation(sectionRef.Title) { Parent = this, IsFloatingHub = true };
		var roots = new List<INavigationItem>(sections.Count);
		foreach (var section in sections)
		{
			var root = section.CreateRoot(hub);
			root.NavigationIndex = index++;
			if (root is IAssignableIslandNavigation island)
				island.IsIsland = true;
			_mountedFloatingSections.Add(section);
			roots.Add(root);
		}

		var hubPath = _floatingSections.HubPath(kind);
		hub.Url = hubPath is null ? roots[0].Url : $"{Url.TrimEnd('/')}/{hubPath.Trim('/')}";
		((IAssignableChildrenNavigation)hub).SetNavigationItems(roots);
		return hub;
	}

	public HashSet<Uri> DeclaredPhantoms { get; }

	/// <summary> All the table of contents explicitly declared in the navigation</summary>
	public ImmutableHashSet<Uri> DeclaredTableOfContents { get; set; }

	private readonly Dictionary<Uri, IRootNavigationItem<IDocumentationFile, INavigationItem>> _nodes;
	public IReadOnlyDictionary<Uri, IRootNavigationItem<IDocumentationFile, INavigationItem>> Nodes => _nodes;

	private HashSet<Uri> UnseenNodes { get; }

	public IReadOnlyCollection<PhantomRegistration> Phantoms { get; }

	/// <inheritdoc />
	public Uri Identifier { get; } = new Uri("site://");

	//TODO Obsolete?
	public IReadOnlyCollection<INodeNavigationItem<INavigationModel, INavigationItem>> TopLevelItems =>
		NavigationItems.OfType<INodeNavigationItem<INavigationModel, INavigationItem>>().ToList();

	/// <inheritdoc />
	public string Url => string.IsNullOrEmpty(_sitePrefix) ? "/" : _sitePrefix;

	/// <inheritdoc />
	public string NavigationTitle { get; }

	/// <inheritdoc />
	public IRootNavigationItem<INavigationModel, INavigationItem> NavigationRoot { get; }

	/// <inheritdoc />
	public INodeNavigationItem<INavigationModel, INavigationItem>? Parent { get; set; }

	/// <inheritdoc />
	public bool Hidden { get; }

	/// <inheritdoc />
	public int NavigationIndex { get; set; }

	/// <inheritdoc />
	public string Id { get; }

	/// <inheritdoc />
	public ILeafNavigationItem<IDocumentationFile> Index { get; }

	/// <inheritdoc />
	public bool IsUsingNavigationDropdown { get; }

	/// <inheritdoc />
	public IReadOnlyCollection<INavigationItem> NavigationItems { get; }

	void IAssignableChildrenNavigation.SetNavigationItems(IReadOnlyCollection<INavigationItem> navigationItems) =>
		throw new NotSupportedException("SetNavigationItems is not supported on SiteNavigation");

	/// <inheritdoc />
	public ConditionalWeakTable<IDocumentationFile, INavigationItem> NavigationDocumentationFileLookup { get; }

	/// <inheritdoc />
	public FrozenDictionary<int, INavigationItem> NavigationIndexedByOrder { get; }

	/// <summary>
	/// Normalizes the site prefix to ensure it has a leading slash and no trailing slash.
	/// Returns null for null or empty/whitespace input.
	/// </summary>
	private static string? NormalizeSitePrefix(string? sitePrefix)
	{
		if (string.IsNullOrWhiteSpace(sitePrefix))
			return null;

		var normalized = sitePrefix.Trim();

		// Ensure leading slash
		if (!normalized.StartsWith('/'))
			normalized = "/" + normalized;

		// Remove trailing slash
		normalized = normalized.TrimEnd('/');

		return normalized;
	}

	/// <summary>
	/// Reference / Troubleshoot / Release notes: a section whose only child is a toc
	/// listing. Mark that listing's group children as islands so the sidebar is
	/// heading + Overview + stubs (arrow), not an ancestor folder tree.
	/// </summary>
	private static void PromoteSectionListingIslands(SectionNavigation section)
	{
		INodeNavigationItem<INavigationModel, INavigationItem>? listing = null;
		foreach (var item in section.NavigationItems)
		{
			if (item.Hidden)
				continue;
			if (listing is not null)
				return;
			if (item is not INodeNavigationItem<INavigationModel, INavigationItem> { NavigationItems.Count: > 0 } node)
				return;
			listing = node;
		}

		if (listing is null)
			return;

		foreach (var item in listing.NavigationItems)
		{
			if (item.Hidden)
				continue;
			if (
				item is IAssignableIslandNavigation island and INodeNavigationItem<INavigationModel, INavigationItem>
				{
					NavigationItems.Count: > 0
				}
			)
				island.IsIsland = true;
		}
	}

	private INavigationItem? CreateSiteTableOfContentsNavigation(
		SiteTableOfContentsRef tocRef,
		int index,
		IDocumentationContext context,
		INodeNavigationItem<INavigationModel, INavigationItem> parent,
		IRootNavigationItem<INavigationModel, INavigationItem>? root
	)
	{
		var pathPrefix = tocRef.PathPrefix;
		// Validate that path_prefix is set
		if (string.IsNullOrWhiteSpace(pathPrefix))
		{
			// we allow not setting path prefixes for toc references from the narrative repository
			if (tocRef.Source.Scheme != NarrativeRepository.RepositoryName)
			{
				context.EmitError(context.ConfigurationPath, $"path_prefix is required for TOC reference: {tocRef.Source}");
				pathPrefix += $"bad-mapping-{tocRef.Source.Scheme}-{tocRef.Source.Host}-{tocRef.Source.AbsolutePath}".TrimEnd('/').TrimEnd(
					'-'
				);
				pathPrefix += "/";
			}
			else
			{
				if (!string.IsNullOrEmpty(tocRef.Source.Host))
					pathPrefix += $"/{tocRef.Source.Host}";
				if (!string.IsNullOrEmpty(tocRef.Source.AbsolutePath) && tocRef.Source.AbsolutePath != "/")
					pathPrefix += $"/{tocRef.Source.AbsolutePath}";
			}
		}

		// Normalize pathPrefix to remove leading/trailing slashes for a consistent combination
		pathPrefix = pathPrefix.Trim('/');

		// Combine with site prefix if present, otherwise ensure leading slash
		pathPrefix = !string.IsNullOrWhiteSpace(_sitePrefix) ? $"{_sitePrefix}/{pathPrefix}" : "/" + pathPrefix;

		// Look up the node in the collected nodes
		if (!_nodes.TryGetValue(tocRef.Source, out var node))
		{
			context.EmitError(
				context.ConfigurationPath,
				$"Could not find navigation node for identifier: {tocRef.Source} (from source: {tocRef.Source})"
			);
			return null;
		}
		if (node is not INavigationHomeAccessor homeAccessor)
		{
			context.EmitError(
				context.ConfigurationPath,
				$"Navigation contains an node navigation that does not implement: {nameof(INavigationHomeAccessor)} (from source: {tocRef.Source})"
			);
			return null;
		}

		root ??= node;

		_ = UnseenNodes.Remove(tocRef.Source);
		if (tocRef.NavigationTitle is not null && node is IAssignableNavigationTitle titled)
			titled.NavigationTitleOverride = tocRef.NavigationTitle;
		if (tocRef.PageLayout is not null && node is IAssignablePageLayout layoutNode)
		{
			if (SupportedPageLayouts.Contains(tocRef.PageLayout))
				layoutNode.PageLayoutOverride = tocRef.PageLayout;
			else
				context.EmitError(
					context.ConfigurationPath,
					$"Invalid layout '{tocRef.PageLayout}' on {tocRef.Source}. Expected one of: {string.Join(", ", SupportedPageLayouts)}."
				);
		}
		// Apply assembler-level island override (OR semantics — can enable, never disable)
		if (tocRef.Island && node is IAssignableIslandNavigation islandNode)
			islandNode.IsIsland = true;
		// Set the navigation index
		node.Parent = parent;
		node.NavigationIndex = index;
		homeAccessor.HomeProvider = new NavigationHomeProvider(pathPrefix, root);

		var children = new List<INavigationItem>();

		// Always start with the node's existing children and update their HomeProvider
		INavigationItem[] nodeChildren = [node.Index, .. node.NavigationItems];
		foreach (var nodeChild in nodeChildren)
		{
			nodeChild.Parent = node;
			if (nodeChild is INavigationHomeAccessor childAccessor)
				childAccessor.HomeProvider = homeAccessor.HomeProvider;

			// roots are only added if configured by navigation.yml (tocRef); floating sections are mounted by the docset itself
			if (nodeChild is IRootNavigationItem<INavigationModel, INavigationItem> and not IFloatingSectionRoot)
				continue;

			children.Add(nodeChild);
		}

		// If there are additional children defined in the site navigation, add those too
		if (tocRef.Children.Count > 0)
		{
			var childIndex = 0;
			foreach (var child in tocRef.Children)
			{
				var childItem = CreateSiteTableOfContentsNavigation(child, childIndex++, context, node, root);
				if (childItem != null)
					children.Add(childItem);
			}
		}

		// Check for any undeclared nested TOCs in the node's children
		INavigationItem[] allNodeChildren = [.. node.NavigationItems, node.Index];
		foreach (var nodeChild in allNodeChildren)
		{
			if (nodeChild is IFloatingSectionRoot or not IRootNavigationItem<INavigationModel, INavigationItem>)
				continue;
			var rootChild = (IRootNavigationItem<INavigationModel, INavigationItem>)nodeChild;
			if (DeclaredTableOfContents.Contains(rootChild.Identifier) || DeclaredPhantoms.Contains(rootChild.Identifier))
				continue;

			context.EmitWarning(context.ConfigurationPath, $"Navigation does not explicitly declare: {rootChild.Identifier}");
		}

		switch (node)
		{
			case SiteNavigation:
				break;
			case IAssignableChildrenNavigation documentationSetNavigation:
				documentationSetNavigation.SetNavigationItems(children);
				break;
			default:
				throw new Exception($"node is not a known type: {node.GetType().Name}");
		}
		return node;
	}
}
