// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Runtime.CompilerServices;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Model;

/// <summary>
/// Remembers what a pure function works out about one schema instance, for as long as the schema lives.
/// </summary>
/// <remarks>
/// A <c>$ref</c> schema resolves its target on every property it reads, which allocates a closure, a guard set and
/// the parsed reference each time. The same schema instance sits under many rows and pages, so a function that only
/// reads the schema runs once per instance instead. The function must depend on nothing but the schema, and the
/// schema must not change while pages are built. Pages render in parallel; two threads may both compute a value,
/// and the first one stored wins, so the function must give the same value each time.
/// </remarks>
internal sealed class SchemaMemo<T>(Func<IOpenApiSchema, T> compute)
{
	private readonly ConditionalWeakTable<IOpenApiSchema, Holder> _values = [];
	private readonly ConditionalWeakTable<IOpenApiSchema, Holder>.CreateValueCallback _create = s => new Holder(compute(s));

	public T Get(IOpenApiSchema schema) => _values.GetValue(schema, _create).Value;

	private sealed class Holder(T value)
	{
		public T Value { get; } = value;
	}
}
