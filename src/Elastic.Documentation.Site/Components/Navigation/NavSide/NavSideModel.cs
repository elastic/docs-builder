// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Navigation.RailHead;
using Elastic.Documentation.Site.Navigation;

namespace Elastic.Documentation.Site.Components.Navigation.NavSide;

public sealed record NavSideModel
{
	public required NavigationRenderModel Navigation { get; init; }

	/// <summary>
	/// The head to draw above the tree, for a sample of the whole sidebar. A page draws the head from <see cref="SidebarHtml.Head"/> in its
	/// layout, so the tree it shares with the rest of its island stays the same for every page.
	/// </summary>
	public RailHeadModel? Head { get; init; }
}
