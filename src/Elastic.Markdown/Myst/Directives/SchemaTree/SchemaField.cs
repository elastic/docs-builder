// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>A renderer-independent description of a field in a schema.</summary>
public sealed record SchemaField(
	string Name,
	string Type,
	bool Nullable,
	IReadOnlyList<KeyValuePair<string, string>> Metadata,
	IReadOnlyList<SchemaField> Children
);
