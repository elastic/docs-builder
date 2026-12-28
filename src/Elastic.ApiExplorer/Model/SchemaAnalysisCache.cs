// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Model;

/// <summary>
/// What <see cref="SchemaAnalyzer"/> works out about a schema from the schema alone, kept for every page of one generation unit.
/// The same schemas sit under many operations, and each page builds its own analyzer, so without this each page redoes the folding
/// of <c>allOf</c> members and the walk for enum values. Keys are schema instances; the results never depend on the page.
/// </summary>
/// <remarks>Pages of a unit render in parallel, so the dictionaries are concurrent. Cached values are never changed after they are stored.</remarks>
public sealed class SchemaAnalysisCache
{
	public ConcurrentDictionary<IOpenApiSchema, EffectiveSchema> Flattened { get; } = new(ReferenceEqualityComparer.Instance);

	public ConcurrentDictionary<IOpenApiSchema, IReadOnlyList<string>> EnumValues { get; } = new(ReferenceEqualityComparer.Instance);

	/// <summary>Type information of schemas read from a page that is not a type page; a type page links differently, so it keeps its own.</summary>
	public ConcurrentDictionary<IOpenApiSchema, TypeInfo> TypeInfos { get; } = new(ReferenceEqualityComparer.Instance);

	/// <summary>The union a schema lists, or none; shared and kept apart like <see cref="TypeInfos"/>.</summary>
	public ConcurrentDictionary<IOpenApiSchema, (UnionKeyword Keyword, List<UnionOption> Options)?> ListedUnions { get; } = new(
		ReferenceEqualityComparer.Instance
	);

	public ConcurrentDictionary<IOpenApiSchema, string[]> PropertyNames { get; } = new(ReferenceEqualityComparer.Instance);

	public ConcurrentDictionary<IOpenApiSchema, Dictionary<string, string>> ConstantFields { get; } = new(
		ReferenceEqualityComparer.Instance
	);
}
