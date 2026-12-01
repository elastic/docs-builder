// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using Elastic.Documentation.Search.Contract;
using Generator.Equals;
using Nullean.Entities;
using SharpYaml.Serialization;

namespace Elastic.Documentation.Catalog;

/// <summary>Every product from <c>products.yml</c>, with lookups by repository and display name. Part of the <see cref="GlobalCatalog"/> aggregate.</summary>
/// <remarks>
/// Constructed with <c>CatalogLoader.Load</c> or <see cref="ProductCatalog.FromPublicProducts"/>. <c>PublicReferenceProducts</c> and <c>ProductDisplayNames</c> are computed from <c>Products</c>.
/// </remarks>
[Equatable]
public sealed partial record ProductCatalog : IProductNameLookup, IHaveConstraints<ProductCatalog>
{
	public static ConstraintSet<ProductCatalog> Constraints => ProductCatalogConstraints.All;

	[UnorderedEquality]
	public required FrozenDictionary<string, Product> Products { get; init; }

	/// <summary>Whether <c>Products</c> matches ids ignoring case: the comparer decides every lookup, so catalogs with the same products but another comparer are not equal.</summary>
	internal bool ProductIdsIgnoreCase => Products?.Comparer.Equals("a", "A") ?? false;

	/// <summary>A catalog of <paramref name="products"/>, every one of them a public reference product.</summary>
	public static ProductCatalog FromPublicProducts(IEnumerable<KeyValuePair<string, Product>> products) =>
		new() { Products = products.ToFrozenDictionary() };

	// A copy (a `with`) starts without the projections below: they are computed from the copy's own Products.
	private ProductCatalog(ProductCatalog original) => Products = original.Products;

	/// <summary>
	/// Products with the <c>public-reference</c> feature enabled: a projection of <see cref="Products"/>, computed once. These can appear in
	/// applies_to blocks, page frontmatter, and get display-name substitutions.
	/// When a product has no explicit <c>features</c> map, it is included here by default.
	/// </summary>
	[IgnoreEquality]
	public FrozenDictionary<string, Product> PublicReferenceProducts =>
		field ??= Products.Where(p => p.Value.Features.PublicReference).ToFrozenDictionary(Products.Comparer);

	/// <summary>
	/// Product id to display name mappings for fast lookups: a projection of <see cref="Products"/>, computed once.
	/// </summary>
	[IgnoreEquality]
	public FrozenDictionary<string, string> ProductDisplayNames =>
		field ??= Products.ToFrozenDictionary(p => p.Key, p => p.Value.DisplayName, Products.Comparer);

	private FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>>? _displayNameLookup;

	/// <summary>
	/// Gets the alternate lookup for span-based product id lookups.
	/// </summary>
	[IgnoreEquality]
	public FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> DisplayNameLookup =>
		_displayNameLookup ??= ProductDisplayNames.GetAlternateLookup<ReadOnlySpan<char>>();

	/// <summary>
	/// Returns every product that maps to <paramref name="repository"/>.
	/// A product matches when its ID equals the repo name, or when its explicit
	/// <c>repository:</c> field equals the repo name (case-insensitive).
	/// One repo → many products is valid (e.g., <c>cloud</c> → cloud-hosted / cloud-serverless / cloud-enterprise).
	/// </summary>
	public IReadOnlyList<Product> GetProductsByRepositoryName(string repository)
	{
		var tokens = repository.Split('/');
		var repositoryName = tokens.Last();
		if (Products.TryGetValue(repositoryName, out var direct))
			return [direct];
		return Products
			.Values
			.Where(p => p.Repository is not null && p.Repository.Equals(repositoryName, StringComparison.OrdinalIgnoreCase))
			.ToList();
	}

	/// <summary>
	/// Returns the single product that maps to <paramref name="repository"/>, or <c>null</c>
	/// when there is no match or more than one match. Use <see cref="GetProductsByRepositoryName"/>
	/// when a repo may host multiple products.
	/// </summary>
	public Product? GetProductByRepositoryName(string repository)
	{
		var matches = GetProductsByRepositoryName(repository);
		return matches.Count == 1 ? matches[0] : null;
	}

	/// <summary>
	/// Gets the display name for a product id. Returns the id if not found.
	/// </summary>
	public string GetDisplayName(string productId) =>
		ProductDisplayNames.TryGetValue(productId, out var displayName) ? displayName : productId;

	/// <summary>
	/// Gets the display name for a product id using span-based lookup. Returns the span as string if not found.
	/// </summary>
	public string GetDisplayName(ReadOnlySpan<char> productId) =>
		DisplayNameLookup.TryGetValue(productId, out var displayName) ? displayName : productId.ToString();

	/// <inheritdoc />
	public bool TryGetProductName(string productId, out string displayName)
	{
		if (ProductDisplayNames.TryGetValue(productId, out var name))
		{
			displayName = name;
			return true;
		}
		displayName = productId;
		return false;
	}
}

/// <summary>
/// The release-notes onboarding path a product follows, declared via <c>features.release-notes</c>
/// in <c>products.yml</c>. A product either ships via the Elastic DRA pipeline
/// (<see cref="DailyReleasableArtifacts"/>) or cuts bundles at release time
/// (<see cref="OnRelease"/>, the default).
/// </summary>
public enum ReleaseNotesPath
{
	/// <summary>Product does not participate in release notes automation (<c>release-notes: false</c>).</summary>
	None,

	/// <summary>Final bundles are built and uploaded at release time (<c>release-notes</c> omitted, <c>true</c>, or <c>on-release</c>).</summary>
	OnRelease,

	/// <summary>
	/// Release bundles are generated from the DRA (Daily Releasable Artifacts) build manifest
	/// and reviewed before GA (<c>release-notes: dra</c>; <c>prestage</c> accepted as an alias).
	/// </summary>
	DailyReleasableArtifacts
}

/// <summary>Declares which docs-builder subsystems a product participates in.</summary>
/// <remarks>
/// Constructed through <c>Product</c>.
/// </remarks>
public sealed record ProductFeatures
{
	/// <summary>Product can be referenced in applies_to blocks, page frontmatter, and gets display-name substitutions.</summary>
	public bool PublicReference { get; init; }

	/// <summary>
	/// The product's release-notes onboarding path. <see cref="ReleaseNotesPath.OnRelease"/> when
	/// <c>features.release-notes</c> is omitted or <c>true</c> (preserving the historical boolean
	/// participation default), <see cref="ReleaseNotesPath.None"/> when <c>false</c>,
	/// <see cref="ReleaseNotesPath.DailyReleasableArtifacts"/> when <c>dra</c>.
	/// </summary>
	public ReleaseNotesPath ReleaseNotes { get; init; }

	/// <summary>Whether the product participates in the changelog / release-notes system at all.</summary>
	public bool ParticipatesInReleaseNotes => ReleaseNotes != ReleaseNotesPath.None;

	/// <summary>All features enabled -- the implicit default when no <c>features</c> map is present in YAML.</summary>
	[YamlIgnore]
	public static ProductFeatures All => new() { PublicReference = true, ReleaseNotes = ReleaseNotesPath.OnRelease };

	public static readonly FrozenSet<string> KnownKeys = FrozenSet.ToFrozenSet(
		["public-reference", "release-notes"],
		StringComparer.OrdinalIgnoreCase
	);
}

/// <summary>A product from <c>products.yml</c>. Its versioning system is resolved while loading the <see cref="GlobalCatalog"/>.</summary>
/// <remarks>
/// Constructed through <c>ProductCatalog</c>.
/// </remarks>
public sealed record Product
{
	public required string Id { get; init; }
	public required string DisplayName { get; init; }
	public VersioningSystem? VersioningSystem { get; init; }
	public string? Repository { get; init; }

	/// <summary>
	/// The key used to look up this product in the DRA build manifest.
	/// When null the manifest lookup falls back to <see cref="Repository"/> then <see cref="Id"/>.
	/// Set this when the artifact name in the DRA manifest differs from the repository name.
	/// </summary>
	public string? DraArtifact { get; init; }

	public ProductFeatures Features { get; init; } = ProductFeatures.All;
}
