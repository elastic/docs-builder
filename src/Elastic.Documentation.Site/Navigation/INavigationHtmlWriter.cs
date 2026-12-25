// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Navigation;
using RazorSlices;

namespace Elastic.Documentation.Site.Navigation;

public interface INavigationHtmlWriter
{
	Task<NavigationRenderResult> RenderNavigation(
		IRootNavigationItem<INavigationModel, INavigationItem> currentRootNavigation,
		INavigationItem currentNavigationItem,
		Cancel ctx = default
	);

	async Task<NavigationRenderResult> Render(NavigationRenderModel model, Cancel ctx)
	{
		var slice = _TocTree.Create(model);
		var html = NavigationWhitespace.Collapse(await slice.RenderAsync(cancellationToken: ctx));
		return new NavigationRenderResult { Html = html, Id = model.ContentHash };
	}
}

public record NavigationRenderResult
{
	public static NavigationRenderResult Empty { get; } = new() { Html = string.Empty, Id = "empty-navigation" };

	private string? _html;
	private SidebarHtml? _sidebar;

	/// <summary>The tree as one string. A page-marked result builds it on first read; rendering a page does not need it.</summary>
	public string Html { get => _html ??= _sidebar?.ToString() ?? string.Empty; init => _html = value; }

	/// <summary>What a page writes: the shared tree, plus the edits that mark the page's own row.</summary>
	public SidebarHtml Sidebar { get => _sidebar ??= new SidebarHtml(_html ?? string.Empty); init => _sidebar = value; }

	public required string Id { get; init; }
}
