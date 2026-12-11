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
			.Items
			.Select(field => field.Type.Text)
			.Should()
			.Equal("UInt64", "Float64", "TimeStampNano", "Decimal[18, 2, 128]", "Decimal[18, 2, 256]");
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
}
