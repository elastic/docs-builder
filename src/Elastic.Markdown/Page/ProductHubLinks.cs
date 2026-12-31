// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation;
using Elastic.Documentation.Catalog;

namespace Elastic.Markdown.Page;

/// <summary>A link from a page to the documentation hub of one of its products.</summary>
public sealed record ProductHubLink(string ProductId, string ProductName, string Url);

public static class ProductHubLinks
{
	// An isolated build has no hub pages of its own, so it links to the published ones.
	private const string PublishedDocsRoot = "https://www.elastic.co/docs";

	/// <summary>
	/// The hubs of the page's products, in display-name order. A codex build gets none, and a hub never links to itself.
	/// </summary>
	public static IReadOnlyList<ProductHubLink> For(
		IEnumerable<Product> products,
		BuildType buildType,
		string? urlPathPrefix,
		string currentUrl
	)
	{
		if (buildType == BuildType.Codex)
			return [];

		var root = buildType == BuildType.Assembler ? (urlPathPrefix ?? string.Empty).TrimEnd('/') : PublishedDocsRoot;
		var current = currentUrl.TrimEnd('/');
		return products
			.Where(p => p.Hub is not null)
			.OrderBy(p => p.DisplayName, StringComparer.Ordinal)
			.Select(p => new ProductHubLink(p.Id, p.DisplayName, $"{root}/{p.Hub}"))
			.Where(l => !l.Url.Equals(current, StringComparison.OrdinalIgnoreCase))
			.ToList();
	}
}
