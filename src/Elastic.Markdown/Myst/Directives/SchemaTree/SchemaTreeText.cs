// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using Elastic.ApiExplorer.Components.PropertyTree;

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>Writes the field hierarchy as the nested list the API reference exports, for outputs that cannot show disclosures.</summary>
internal static class SchemaTreeText
{
	public static string Render(ApiPropertyList properties, IReadOnlyList<KeyValuePair<string, string>> metadata)
	{
		var markdown = new StringBuilder();
		foreach (var entry in metadata)
			_ = markdown.AppendLine($"Schema metadata: {entry.Key} = \"{entry.Value}\"".Replace("\r", "\\r").Replace("\n", "\\n"));
		ApiPropertyMarkdown.WriteList(markdown, properties, apiBaseUrl: "");
		return markdown.ToString();
	}
}
