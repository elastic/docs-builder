// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using Elastic.Markdown.Diagnostics;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>Adapts a structured schema to the shared field-tree representation.</summary>
public class SchemaTreeBlock(DirectiveBlockParser parser, ParserContext context) : DirectiveBlock(parser, context)
{
	public override string Directive => "schema";
	public IReadOnlyList<SchemaField> Fields { get; private set; } = [];

	public override void FinalizeAndValidate(ParserContext context)
	{
		if (!string.Equals(Arguments?.Trim(), "arrow", StringComparison.OrdinalIgnoreCase))
		{
			this.EmitError("schema requires a supported format (arrow).");
			return;
		}
		if (Count != 1 || this[0] is not FencedCodeBlock { Info: "json" } code)
		{
			this.EmitError("schema arrow requires one fenced json code block containing Arrow Schema.toJson() output.");
			return;
		}
		try
		{
			Fields = ArrowSchemaParser.Parse(code.Lines.ToString());
		}
		catch (JsonException e)
		{
			this.EmitError($"Invalid Arrow schema JSON: {e.Message}");
		}
	}
}
