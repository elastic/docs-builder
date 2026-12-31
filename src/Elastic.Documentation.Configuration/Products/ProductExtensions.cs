// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using Elastic.Documentation.Catalog;
using SharpYaml.Serialization;

namespace Elastic.Documentation.Configuration.Products;

internal static class ProductExtensions
{
	public static ProductCatalog CreateProducts(this ConfigurationFileProvider provider, VersioningSystemCatalog versionsConfiguration)
	{
		using var reader = provider.ProductsFile.OpenText();
		return CreateProducts(reader, versionsConfiguration, provider.ProductsFile.FullName);
	}

	internal static ProductCatalog CreateProducts(
		TextReader reader,
		VersioningSystemCatalog versionsConfiguration,
		string? sourceName = null
	) => ToCatalog(ConfigurationFileProvider.Deserialize<ProductConfigDto>(reader, sourceName), versionsConfiguration);

	internal static ProductCatalog ToCatalog(ProductConfigDto productsDto, VersioningSystemCatalog versionsConfiguration)
	{
		var products = productsDto.Products.ToDictionary(kvp => kvp.Key, kvp =>
		{
			var features = ResolveFeatures(kvp.Key, kvp.Value.Features);
			var versioningSystem = ResolveVersioningSystem(versionsConfiguration, kvp.Value.Versioning ?? kvp.Key);

			versioningSystem ??= !features.PublicReference
				? VersioningSystem.None
				: throw new InvalidOperationException(
					$"Product '{kvp.Key}' has invalid or missing versioning '{kvp.Value.Versioning ?? kvp.Key}' while 'public-reference' is enabled."
				);

			return new Product
			{
				Id = kvp.Key,
				DisplayName = kvp.Value.Display,
				VersioningSystem = versioningSystem,
				Repository = kvp.Value.Repository ?? kvp.Key,
				DraArtifact = kvp.Value.DraArtifact,
				Hub = NormalizeHub(kvp.Key, kvp.Value.Hub),
				Features = features
			};
		});

		return new ProductCatalog { Products = products.ToFrozenDictionary() };
	}

	// A hub is a path inside the site, so a page can prefix it with the site's own path. Slashes around it are dropped.
	private static string? NormalizeHub(string productId, string? hub)
	{
		if (hub is null)
			return null;
		var path = hub.Trim().Trim('/');
		if (path.Length == 0 || path.Contains("://", StringComparison.Ordinal))
			throw new InvalidOperationException(
				$"Product '{productId}' has invalid 'hub' value '{hub}'. Use a path relative to the site root, such as 'products/{productId}'."
			);
		return path;
	}

	private static VersioningSystem? ResolveVersioningSystem(VersioningSystemCatalog versionsConfiguration, string id) =>
		VersioningSystemId.TryParse(id, out var versioningSystemId)
			&& versionsConfiguration.VersioningSystems.TryGetValue(versioningSystemId, out var versioningSystem) ? versioningSystem : null;

	private static ProductFeatures ResolveFeatures(string productId, Dictionary<string, string>? featuresDto)
	{
		if (featuresDto is null)
			return ProductFeatures.All;

		var unknownKeys = featuresDto.Keys.Where(k => !ProductFeatures.KnownKeys.Contains(k)).ToList();

		if (unknownKeys is { Count: > 0 })
		{
			var known = string.Join(", ", ProductFeatures.KnownKeys.Order());
			throw new InvalidOperationException(
				$"Product '{productId}' has unknown feature key(s): {string.Join(", ", unknownKeys)}. Known features: {known}."
			);
		}

		var (releaseNotes, warning) = ResolveReleaseNotesPath(productId, featuresDto);
		if (warning is not null)
			Console.Error.WriteLine(warning);

		return new ProductFeatures
		{
			PublicReference = ResolveBooleanFeature(productId, featuresDto, "public-reference"),
			ReleaseNotes = releaseNotes
		};
	}

	private static bool ResolveBooleanFeature(string productId, Dictionary<string, string> featuresDto, string key)
	{
		if (!featuresDto.TryGetValue(key, out var value))
			return true;
		if (string.IsNullOrWhiteSpace(value))
			throw new InvalidOperationException($"Product '{productId}' has an empty '{key}' value. Allowed values: true, false.");
		if (bool.TryParse(value, out var enabled))
			return enabled;
		throw new InvalidOperationException($"Product '{productId}' has invalid '{key}' value '{value}'. Allowed values: true, false.");
	}

	/// <summary>
	/// Resolves <c>features.release-notes</c> into an onboarding path. Backward compatible with the
	/// historical boolean flag: omitted/<c>true</c> mean on-release participation, <c>false</c> opts
	/// out; <c>dra</c> (or the legacy alias <c>prestage</c>) and <c>on-release</c> select the path
	/// explicitly. Unknown future values are tolerated and treated as <c>on-release</c> so that a
	/// newer <c>config/products.yml</c> does not crash an older released binary.
	/// </summary>
	/// <returns>The resolved path and an optional warning message for unknown values.</returns>
	private static (ReleaseNotesPath Path, string? Warning) ResolveReleaseNotesPath(
		string productId,
		Dictionary<string, string> featuresDto
	)
	{
		if (!featuresDto.TryGetValue("release-notes", out var value))
			return (ReleaseNotesPath.OnRelease, null);

		if (string.IsNullOrWhiteSpace(value))
			throw new InvalidOperationException(
				$"Product '{productId}' has an empty 'release-notes' value. Allowed values: true, false, dra, on-release."
			);

		if (bool.TryParse(value, out var enabled))
			return (enabled ? ReleaseNotesPath.OnRelease : ReleaseNotesPath.None, null);

		return value.ToLowerInvariant() switch
		{
			"dra" or "prestage" => (ReleaseNotesPath.DailyReleasableArtifacts, null), // prestage = legacy alias

			"on-release" => (ReleaseNotesPath.OnRelease, null),
			_ =>
				(ReleaseNotesPath.OnRelease, $"Product '{productId}' has unrecognised 'release-notes' value '{value}'; treating as 'on-release'. Allowed values: true, false, dra, on-release.")
		};
	}
}

// Private DTOs for deserialization. These match the YAML structure directly.

public sealed record ProductConfigDto
{
	[YamlPropertyName("products")]
	public Dictionary<string, ProductDto> Products { get; set; } = [];
}

public sealed record ProductDto
{
	[YamlPropertyName("display")]
	public string Display { get; set; } = string.Empty;

	[YamlPropertyName("versioning")]
	public string? Versioning { get; set; }

	public string? Repository { get; set; }

	/// <summary>
	/// The DRA manifest artifact key. When set, the bundle command looks up this key in the build
	/// manifest instead of <c>repository ?? id</c>. Leave unset when the artifact name matches the
	/// repository name.
	/// </summary>
	public string? DraArtifact { get; set; }

	/// <summary>Path of the product's documentation hub, relative to the site root, such as <c>products/kibana</c>.</summary>
	[YamlPropertyName("hub")]
	public string? Hub { get; set; }

	/// <summary>
	/// Feature values are strings so <c>release-notes</c> accepts both the historical booleans and
	/// the <c>dra</c>/<c>on-release</c> path names; parsing happens in <see cref="ProductExtensions"/>.
	/// </summary>
	[YamlPropertyName("features")]
	public Dictionary<string, string>? Features { get; set; }
}
