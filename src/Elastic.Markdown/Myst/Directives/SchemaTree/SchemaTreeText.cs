// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>Preserves the field hierarchy in exports that cannot render interactive disclosures.</summary>
internal static class SchemaTreeText
{
	public static IEnumerable<string> Lines(IReadOnlyList<SchemaField> fields, bool markdown) =>
		fields.SelectMany(field => Lines(field, 0, markdown));

	private static IEnumerable<string> Lines(SchemaField field, int depth, bool markdown)
	{
		var name = markdown ? $"`{field.Name.Replace("`", "\\`")}`" : field.Name;
		var type = markdown ? $"`{field.Type}`" : field.Type;
		yield return $"{new string(' ', depth * 2)}{(markdown ? "- " : "")}{name} — {type} — {(field.Nullable ? "nullable" : "non-null")}";
		foreach (var entry in field.Metadata)
			yield return $"{new string(' ', (depth + 1) * 2)}Metadata: {entry.Key} = \"{entry.Value}\"";
		foreach (var child in field.Children)
			foreach (var line in Lines(child, depth + 1, markdown))
				yield return line;
	}
}
