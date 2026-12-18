// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Testing;
using Elastic.Markdown.Exporters;
using Elastic.Markdown.Myst.Directives.SchemaTree;
using Nullean.Snapshots;
using Nullean.Snapshots.Html;

namespace Elastic.Markdown.Tests.Directives;

[InheritsTests]
public class SchemaTreeTests() : DirectiveTest<SchemaTreeBlock>(
	"""
:::{schema} arrow-json
```json
{
  "fields": [{
    "name": "value",
    "nullable": true,
    "type": {"name": "list"},
    "children": [{
      "name": "$data$",
      "nullable": false,
      "type": {"name": "struct"},
      "children": [{
        "name": "from",
        "nullable": true,
        "type": {"name": "timestamp", "unit": "MILLISECOND", "timezone": null},
        "children": []
      }]
    }],
    "metadata": [{"key": "elastic:type", "value": "date_range"}]
  }]
}
```
:::
"""
)
{
	[Test]
	public void Render_NestedFields_UsesThePropertyList() => Html.Should().MatchHtmlSnapshot(DocsHtml.Body());

	[Test]
	public void Export_Search_PreservesTheFieldList() =>
		PlainTextExporter.ConvertToPlainText(Document, Set.Context).Should().MatchSnapshot();

	[Test]
	public void Export_Markdown_PreservesTheFieldList() =>
		LlmMarkdownExporter.ConvertToLlmMarkdown(Document, Set.Context).Should().MatchSnapshot();

	[Test]
	public void Export_Markdown_EmptyFieldName_DoesNotBreakAdjacentCodeSpans() =>
		SchemaTreeText
			.Render(
				ArrowSchemaParser.Parse(
					"""{"fields":[{"name":"","nullable":true,"type":{"name":"custom","detail":"a`b"},"children":[]}]}""",
					"schema"
				).Tree,
				[]
			)
			.Should()
			.MatchInlineSnapshot("""
			- `""` (custom[detail="a\`b"]) — nullable

			""");

	[Test]
	public void Parse_ArrowJson_EmitsNoErrors() => Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");

	[Test]
	public void Parse_ArrowPhysicalTypes_PreservesWidthAndPrecision()
	{
		const string json =
			"""
			{"fields":[
			  {"name":"unsigned","nullable":false,"type":{"name":"int","bitWidth":64,"isSigned":false},"children":[]},
			  {"name":"float","nullable":true,"type":{"name":"floatingpoint","precision":"DOUBLE"},"children":[]},
			  {"name":"timestamp","nullable":true,"type":{"name":"timestamp","unit":"NANOSECOND","timezone":null},"children":[]},
			  {"name":"decimal128","nullable":true,"type":{"name":"decimal","precision":18,"scale":2,"bitWidth":128},"children":[]},
			  {"name":"decimal256","nullable":true,"type":{"name":"decimal","precision":18,"scale":2,"bitWidth":256},"children":[]}
			]}
			""";

		ArrowSchemaParser
			.Parse(json, "schema")
			.Tree
			.Items
			.Select(field => field.Type.Text)
			.Should()
			.Equal("UInt64", "Float64", "TimeStampNano", "Decimal[18, 2, 128]", "Decimal[18, 2, 256]");
	}

	[Test]
	public void Parse_ArrowSchema_PreservesDictionaryMapTimezoneAndMetadata()
	{
		const string json =
			"""
			{"fields":[
			  {"name":"event","nullable":true,"type":{"name":"timestamp","unit":"MILLISECOND","timezone":"America/New_York"},"children":[]},
			  {"name":"naive","nullable":true,"type":{"name":"timestamp","unit":"MILLISECOND","timezone":""},"children":[]},
			  {"name":"tags","nullable":true,"type":{"name":"map","keysSorted":true},"children":[]},
			  {"name":"encoded","nullable":false,"type":{"name":"utf8"},"children":[],"dictionary":{"id":42,"indexType":{"name":"int","bitWidth":16,"isSigned":true},"isOrdered":true}}
			],"metadata":[{"key":"owner","value":"analytics"}]}
			""";

		var schema = ArrowSchemaParser.Parse(json, "schema");
		schema
			.Tree
			.Items
			.Select(field => field.Type.Text)
			.Should()
			.Equal(
				"TimeStampMilliTZ[America/New_York]",
				"TimeStampMilli",
				"Map[keysSorted=true]",
				"VarChar [dictionary: id=42, indexType=Int16, isOrdered=true]"
			);
		schema.Metadata.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, string>("owner", "analytics"));
	}

	[Test]
	public void Parse_InvalidTimezone_ReportsAnError()
	{
		const string json =
			"""
			{"fields":[{"name":"event","nullable":true,"type":{"name":"timestamp","unit":"MILLISECOND","timezone":12},"children":[]}]}
			""";

		Action parse = () => ArrowSchemaParser.Parse(json, "schema");
		parse.Should().Throw<System.Text.Json.JsonException>().WithMessage("*timezone must be a string or null*");
	}
}

[InheritsTests]
public class SchemaTreeAnchorTests() : DirectiveTest<SchemaTreeBlock>(
	"""
:::{schema} arrow-json
:id: first
```json
{"fields":[{"name":"value","nullable":true,"type":{"name":"struct"},"children":[{"name":"inner","nullable":false,"type":{"name":"utf8"},"children":[]}]}]}
```
:::
"""
)
{
	[Test]
	public void Parse_IdOption_PrefixesEveryAnchor() =>
		Block!
			.Tree
			.Items
			.SelectMany(row => row.Children.NestedRows.Prepend(row))
			.Select(row => row.AnchorId)
			.Should()
			.Equal("first-value", "first-value-inner");
}

[InheritsTests]
public class SchemaTreeEscapingTests() : DirectiveTest<SchemaTreeBlock>(
	"""
:::{schema} arrow-json
```json
{"fields":[{"name":"<img src=x onerror=alert(1)>","nullable":false,"type":{"name":"utf8"},"children":[],"metadata":[{"key":"<script>key</script>","value":"<script>value</script>"}]}]}
```
:::
"""
)
{
	[Test]
	public void Render_FieldAndMetadata_EncodeHtml() => Html.Should().MatchHtmlSnapshot(DocsHtml.Body());
}

[InheritsTests]
public class SchemaTreeLiteralJsonTests() : DirectiveTest<SchemaTreeBlock>(
	"""
:::{schema} arrow-json
```json subs=true
{"fields":[{"name":"a`b\nsecond","nullable":false,"type":{"name":"utf8"},"children":[],"metadata":[{"key":"<script>key</script>","value":"<script>value</script>\nnext"}]},{"name":"{{a-variable}}","nullable":true,"type":{"name":"utf8"},"children":[]},{"name":"future","nullable":true,"type":{"name":"custom","detail":"a`b"},"children":[]}],"metadata":[{"key":"source","value":"raw`json"}]}
```
:::
"""
)
{
	[Test]
	public void Parse_CodeBlockSubstitutions_DoNotChangeSchemaData()
	{
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
		Block!.Tree.Items[1].Name.Should().Be("{{a-variable}}");
	}

	[Test]
	public void Render_SchemaMetadata_IsVisible() => Html.Should().MatchHtmlSnapshot(DocsHtml.Body());

	[Test]
	public void Export_Markdown_EncodesSpecialCharacters() =>
		LlmMarkdownExporter.ConvertToLlmMarkdown(Document, Set.Context).Should().MatchSnapshot();

	[Test]
	public void Export_Search_KeepsEachFieldOnOneLine() =>
		PlainTextExporter.ConvertToPlainText(Document, Set.Context).Should().MatchSnapshot();
}

[InheritsTests]
public class SchemaTreeMetadataRowTests() : DirectiveTest<SchemaTreeBlock>(
	"""
:::{schema} arrow-json
```json
{"fields":[{"name":"value","nullable":true,"type":{"name":"utf8"},"children":[],"metadata":[{"key":"ARROW:extension:metadata","value":""},{"key":"ARROW:extension:name","value":"arrow.json"},{"key":"elastic:type","value":"_source"}]}]}
```
:::
"""
)
{
	[Test]
	public void Render_FieldMetadata_ShowsBelowHeaderWithQuotedEmptyValue() =>
		Html.Should().MatchInlineHtmlSnapshot(
			"""
		<div class="schema-tree" role="group" aria-label="Arrow schema">
			<dl class="property-list">
				<div class="property-item depth-0 last-sibling  ">
					<dt id="schema-2-value">
						<a class="property-anchor" href="#schema-2-value" aria-label="Link to value" data-tooltip="Copy link"></a>
						<code>value</code>
						<code class="schema-type">
							<span class="type-primitive" data-tooltip="">VarChar</span>
						</code>
						<span class="nullable-badge type-status" data-tooltip="This value can be null">nullable</span>
					</dt>
					<dd class="property-metadata">
						<span class="property-metadata-entry">ARROW:extension:metadata: ""</span>
						<span class="schema-type-sep">
							·
						</span>
						<span class="property-metadata-entry">ARROW:extension:name: arrow.json</span>
						<span class="schema-type-sep">
							·
						</span>
						<span class="property-metadata-entry">elastic:type: _source</span>
					</dd>
				</div>
			</dl>
		</div>
		""",
			DocsHtml.Body()
		);

	[Test]
	public void Export_Markdown_QuotesEmptyMetadataValue() =>
		LlmMarkdownExporter
			.ConvertToLlmMarkdown(Document, Set.Context)
			.Should()
			.MatchInlineSnapshot(
				"""
			- `value` (VarChar · ARROW:extension:metadata: "" · ARROW:extension:name: arrow.json · elastic:type: _source) — nullable

			"""
			);
}

[InheritsTests]
public class SchemaTreeValidationTests() : DirectiveTest<SchemaTreeBlock>(
	"""
:::{schema} avro
```json
{"fields":[]}
```
:::

:::{schema} arrow-json
{"fields":[]}
:::

:::{schema} arrow-json
```json
{"fields":[{"name":"value","nullable":"yes","type":{"name":"list"},"children":[]}]}
```
:::

:::{schema} arrow-json
```json
{"fields":[{"name":"value","nullable":true,"type":{"name":"int","isSigned":true,"bitWidth":32},"children":[}
```
:::
"""
)
{
	[Test]
	public void Parse_InvalidArrowJson_EmitsErrors() => Collector.Diagnostics.ToSnapshotText().Should().MatchSnapshot();

	[Test]
	public void Render_InvalidArrowJson_DoesNotAddEmptyCards() => Html.Should().NotContain("class=\"schema-tree\"");
}
