// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using Elastic.ApiExplorer.Components.PropertyTree;
using Elastic.Markdown.Diagnostics;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>Reads a structured schema into the property tree the API reference renders.</summary>
public class SchemaTreeBlock(DirectiveBlockParser parser, ParserContext context) : DirectiveBlock(parser, context)
{
	public override string Directive => "schema";
	public ApiPropertyList Tree { get; private set; } = new([]);
	public IReadOnlyList<KeyValuePair<string, string>> Metadata { get; private set; } = [];

	public override void FinalizeAndValidate(ParserContext context)
	{
		if (!string.Equals(Arguments?.Trim(), "arrow-json", StringComparison.OrdinalIgnoreCase))
		{
			this.EmitError("schema requires a supported format (arrow-json).");
			return;
		}
		if (Count != 1 || this[0] is not FencedCodeBlock { Info: "json" } code)
		{
			this.EmitError("schema arrow-json requires one fenced json code block containing Arrow Schema.toJson() output.");
			return;
		}
		try
		{
			var schema = ArrowSchemaParser.Parse(code.Lines.ToString(), Prop("id") ?? $"schema-{GetUniqueLineIndex()}");
			Tree = schema.Tree;
			Metadata = schema.Metadata;
		}
		catch (JsonException e)
		{
			this.EmitError($"Invalid Arrow schema JSON: {e.Message}");
		}
	}
}
