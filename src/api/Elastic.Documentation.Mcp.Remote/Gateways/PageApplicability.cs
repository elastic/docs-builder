// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Search.Contract;
using Elastic.Markdown.Myst.Renderers.LlmMarkdown;
using ContractJson = Elastic.Documentation.Search.Contract.SourceGenerationContext;
using DocsJson = Elastic.Documentation.Serialization.SourceGenerationContext;

namespace Elastic.Documentation.Mcp.Remote.Gateways;

/// <summary>Turns a page's indexed <c>applies_to</c> entries into the readable text the <c>.md</c> export writes.</summary>
public static class PageApplicability
{
	public static string? Describe(IReadOnlyCollection<AppliesToEntry>? entries, VersioningSystemCatalog versions)
	{
		if (entries is not { Count: > 0 })
			return null;

		// The index holds the wire shape of ApplicableToJsonConverter, so it reads back into an ApplicableTo.
		using var buffer = new MemoryStream();
		using (var writer = new Utf8JsonWriter(buffer))
		{
			writer.WriteStartArray();
			foreach (var entry in entries)
				JsonSerializer.Serialize(writer, entry, ContractJson.Default.AppliesToEntry);
			writer.WriteEndArray();
		}

		try
		{
			var appliesTo = JsonSerializer.Deserialize(buffer.ToArray(), DocsJson.Default.ApplicableTo);
			var text = LlmApplicabilityHelper.RenderForLlm(appliesTo, versions, useInlineTag: false);
			return text.Length > 0 ? text : null;
		}
		// A page indexed by a newer build can name a versioning system this server's versions.yml lacks; drop the field, not the page.
		catch (ArgumentException)
		{
			return null;
		}
	}
}
