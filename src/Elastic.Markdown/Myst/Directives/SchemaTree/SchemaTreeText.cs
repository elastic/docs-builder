// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>Preserves the field hierarchy in exports that cannot render interactive disclosures.</summary>
internal static class SchemaTreeText
{
	public static IEnumerable<string> Lines(
		IReadOnlyList<SchemaField> fields,
		IReadOnlyList<KeyValuePair<string, string>> metadata,
		bool markdown
	)
	{
		foreach (var entry in metadata)
			yield return MetadataLine(entry, 0, markdown, schema: true);
		foreach (var field in fields)
			foreach (var line in Lines(field, 0, markdown))
				yield return line;
	}

	private static IEnumerable<string> Lines(SchemaField field, int depth, bool markdown)
	{
		var name = markdown ? CodeSpan(field.Name) : SingleLine(field.Name);
		var type = markdown ? CodeSpan(field.Type) : SingleLine(field.Type);
		yield return $"{new string(' ', depth * 2)}{(markdown ? "- " : "")}{name} — {type} — {(field.Nullable ? "nullable" : "non-null")}";
		foreach (var entry in field.Metadata)
			yield return MetadataLine(entry, depth + 1, markdown, schema: false);
		foreach (var child in field.Children)
			foreach (var line in Lines(child, depth + 1, markdown))
				yield return line;
	}

	private static string MetadataLine(KeyValuePair<string, string> entry, int depth, bool markdown, bool schema)
	{
		var value = SingleLine($"{entry.Key} = \"{entry.Value}\"");
		return $"{new string(' ', depth * 2)}{(schema ? "Schema metadata" : "Metadata")}: {(markdown ? CodeSpan(value) : value)}";
	}

	private static string SingleLine(string value) => value.Replace("\r", "\\r").Replace("\n", "\\n");

	private static string CodeSpan(string value)
	{
		value = SingleLine(value);
		if (value.Length == 0)
			return "`\"\"`";
		var longestRun = 0;
		var run = 0;
		foreach (var c in value)
		{
			run = c == '`' ? run + 1 : 0;
			longestRun = System.Math.Max(longestRun, run);
		}
		var fence = new string('`', longestRun + 1);
		var padded = value.Length > 0 && (value[0] is '`' or ' ' || value[^1] is '`' or ' ');
		return padded ? $"{fence} {value} {fence}" : $"{fence}{value}{fence}";
	}
}
