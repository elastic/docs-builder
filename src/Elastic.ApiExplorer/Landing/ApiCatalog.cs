// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Navigation;
using Elastic.ApiExplorer.Operations;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.Icons;
using RazorSlices;

namespace Elastic.ApiExplorer.Landing;

public sealed record ApiCatalogEntry(string Key, string Title, string Url, string? ProductId = null, string? Description = null)
{
	// A code mark for an API whose product has no logo, such as the docs API, so the catalog, the API menu and the landing page all show one.
	private const string FallbackIconSvg =
		"""<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m8 8-4 4 4 4M16 8l4 4-4 4M13.5 5 10.5 19"/></svg>""";

	public string IconSvg => IconFor(ProductId ?? Key);

	public static string IconFor(string? productId) => ProductIcons.Get(productId) ?? FallbackIconSvg;
}

public class ApiCatalog : IApiGroupingModel
{
	public const string PageTitle = "Elastic APIs";

	/// <summary>The line under the title.</summary>
	public const string PageLede =
		"Reference documentation for Elastic REST APIs. Use them to interact with the Elastic Stack and orchestrate your deployments.";

	/// <summary>Section the catalog view hands to its layout, rendered above the width-limited container.</summary>
	public const string HeroSection = "api-catalog-hero";
	public const string PageDescription =
		"Reference documentation for Elastic REST APIs, including Elasticsearch, Kibana and Elastic Cloud.";

	public required IReadOnlyList<ApiCatalogEntry> Entries { get; init; }

	public async Task RenderAsync(FileSystemStream stream, ApiRenderContext context, Cancel ctx = default)
	{
		var viewModel = ApiCatalogViewModel.FromEntries(context, Entries);
		await ApiCatalogView.Create(viewModel).RenderAsync(stream, cancellationToken: ctx);
	}

	public Task<string?> RenderCommonMarkAsync(ApiRenderContext context, Cancel ctx = default) =>
		Task.FromResult<string?>(LandingCommonMark.Catalog(Entries));

	public Task<string?> RenderCommonMarkAsync(ApiRenderContext context, object? pageModel, Cancel ctx = default) =>
		Task.FromResult<string?>(LandingCommonMark.Catalog(Entries));
}

public class ApiCatalogNavigationItem : IRootNavigationItem<ApiCatalog, INavigationItem>, INavigationItem
{
	public IRootNavigationItem<INavigationModel, INavigationItem> NavigationRoot { get; }
	public string Id { get; }
	public ILeafNavigationItem<ApiCatalog> Index { get; }
	public IReadOnlyCollection<INavigationItem> NavigationItems { get; set; } = [];
	public INodeNavigationItem<INavigationModel, INavigationItem>? Parent { get; set; }
	public int NavigationIndex { get; set; }
	public string Url => Index.Url;
	public bool Hidden => false;
	public Uri Identifier { get; } = new("about:blank");
	public string NavigationTitle => Index.NavigationTitle;

	public ApiCatalogNavigationItem(string url, IReadOnlyList<ApiCatalogEntry> entries)
	{
		NavigationRoot = this;
		Id = ShortId.Create("api-catalog");
		var catalog = new ApiCatalog { Entries = entries };
		Index = new ApiIndexLeafNavigation<ApiCatalog>(catalog, url, ApiCatalog.PageTitle, this);
	}

	/// <inheritdoc />
	public bool IsUsingNavigationDropdown => false;

	void IAssignableChildrenNavigation.SetNavigationItems(IReadOnlyCollection<INavigationItem> navigationItems) =>
		throw new NotSupportedException(
			$"{nameof(IAssignableChildrenNavigation.SetNavigationItems)} is not supported on {nameof(ApiCatalogNavigationItem)}."
		);
}
