// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.ApiExplorer.Components.PropertyTree;
using Elastic.ApiExplorer.Components.PropertyTree._Partials;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation;
using Nullean.Snapshots;
using RazorSlices;
using static Elastic.ApiExplorer.Tests.TestSpecs;

namespace Elastic.ApiExplorer.Tests.Schemas;

/// <summary>A row's name tells where the field sits in the body: dots for objects, <c>[]</c> for array items, <c>&lt;string&gt;</c> for map keys.</summary>
public partial class JsonPathTests
{
	private const string Spec =
		"""
		{
		  "openapi": "3.0.3",
		  "info": { "title": "t", "version": "1" },
		  "paths": {},
		  "components": {
		    "schemas": {
		      "Match": { "type": "object", "properties": { "field": { "type": "string" } } },
		      "Bool": { "type": "object", "properties": { "must": { "type": "array", "items": { "$ref": "#/components/schemas/Match" } } } },
		      "Agg": { "type": "object", "properties": { "terms": { "type": "string" } } },
		      "Odd": { "type": "object", "properties": { "settings": { "type": "object", "properties": { "value<string>": { "type": "string" } } } } },
		      "Bag": { "type": "object", "additionalProperties": { "$ref": "#/components/schemas/Agg" } },
		      "Many": { "type": "array", "items": { "$ref": "#/components/schemas/Match" } },
		      "Cat": { "type": "object", "properties": { "kind": { "type": "string", "enum": ["cat"] }, "lives": { "type": "integer" } } },
		      "Dog": { "type": "object", "properties": { "kind": { "type": "string", "enum": ["dog"] }, "barks": { "type": "boolean" } } },
		      "Pets": { "type": "array", "items": { "oneOf": [ { "$ref": "#/components/schemas/Cat" }, { "$ref": "#/components/schemas/Dog" } ] } },
		      "Root": {
		        "type": "object",
		        "properties": {
		          "pets": { "type": "array", "items": { "oneOf": [ { "$ref": "#/components/schemas/Cat" }, { "$ref": "#/components/schemas/Dog" } ] } },
		          "bool": { "$ref": "#/components/schemas/Bool" },
		          "aggs": { "type": "object", "additionalProperties": { "$ref": "#/components/schemas/Agg" } }
		        }
		      }
		    }
		  }
		}
		""";

	private static async Task<ApiPropertyList> BuildAsync(string? jsonPath)
	{
		var document = await LoadSpecAsync(Spec);
		return BuilderFor(document).BuildPropertyList(
			document.Components!.Schemas!["Root"],
			new PropertyTreeScope { Prefix = "req", JsonPath = jsonPath }
		)!;
	}

	[Test]
	public async Task BuildPropertyList_NestedObjectAndArrayItems_ChainsPath()
	{
		var list = await BuildAsync("");

		var bool_ = list.Items.Single(p => p.Name == "bool");
		var must = bool_.Children.Properties!.Items.Single();
		var field = must.Children.Properties!.Items.Single();

		bool_.JsonPath.Should().Be("bool");
		must.JsonPath.Should().Be("bool.must");
		field.JsonPath.Should().Be("bool.must[].field");
	}

	[Test]
	public async Task BuildPropertyList_MapValue_PathNamesTheKey()
	{
		var list = await BuildAsync("");

		var aggs = list.Items.Single(p => p.Name == "aggs");
		var key = aggs.Children.Dictionary!;

		aggs.JsonPath.Should().Be("aggs");
		key.JsonPath.Should().Be("aggs.<string>");
		key.Properties.Items.Single().JsonPath.Should().Be("aggs.<string>.terms");
	}

	[Test]
	public async Task BuildPropertyList_MapValue_TooltipReadsTheKeyAsTheJsonPathWildcard()
	{
		var list = await BuildAsync("");

		var key = list.Items.Single(p => p.Name == "aggs").Children.Dictionary!;

		key.TooltipPath.Should().Be("aggs.*");
		key.Properties.Items.Single().TooltipPath.Should().Be("aggs.*.terms");
	}

	[Test]
	public async Task BuildPropertyList_MapValue_PermalinkReadsTheKeyAsWords()
	{
		var list = await BuildAsync("");

		var terms = list.Items.Single(p => p.Name == "aggs").Children.Dictionary!.Properties.Items.Single();

		terms.PermalinkLabel.Should().Be("aggs.additional property.terms");
	}

	[Test]
	public async Task BuildPropertyList_FieldNameContainingTheMarker_KeepsItsNameInThePermalink()
	{
		var document = await LoadSpecAsync(Spec);
		var list =
			BuilderFor(document).BuildPropertyList(
				document.Components!.Schemas!["Odd"],
				new PropertyTreeScope { Prefix = "req", JsonPath = "" }
			)!;

		var value = list.Items.Single().Children.Properties!.Items.Single();

		value.PermalinkLabel.Should().Be("settings.value<string>", "only a whole <string> segment is a map key");
	}

	[Test]
	public async Task Build_RootMapBody_PermalinkNamesTheKeyRowInWords()
	{
		var document = await LoadSpecAsync(Spec);

		var body = ApiBodyContent.Build(
			document.Components!.Schemas!["Bag"],
			new PropertyTreeScope { Prefix = "req", JsonPath = "", IsRequest = true },
			new SchemaAnalyzer(document),
			BuilderFor(document)
		);

		body.Properties!.Items.Single().PermalinkLabel.Should().Be("additional property", "a lone * can be read as nothing");
	}

	[Test]
	public async Task BuildPropertyList_WithoutRootPath_HasNoPaths()
	{
		var list = await BuildAsync(null);

		list.Items.Select(p => p.JsonPath).Should().AllBeEquivalentTo((string?)null);
		list.Items.Single(p => p.Name == "bool").Children.Properties!.Items.Single().JsonPath.Should().BeNull();
	}

	[Test]
	public async Task Render_Row_PrintsPathOnce()
	{
		var list = await BuildAsync("");

		var html = await _PropertyList.Create(list).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		// The name's tooltip reads the path from the permalink label (tooltip.ts), so the row does not print it twice.
		html.Split("bool.must[].field").Should().HaveCount(2);
	}

	private const string TooltipSpec =
		"""
		{
		  "openapi": "3.0.3",
		  "info": { "title": "t", "version": "1" },
		  "paths": {},
		  "components": {
		    "schemas": {
		      "Agg": { "type": "object", "properties": { "terms": { "type": "string" } } },
		      "Root": {
		        "type": "object",
		        "properties": {
		          "query": { "type": "object", "properties": { "must": { "type": "array", "items": { "type": "object", "properties": { "field": { "type": "string" } } } } } },
		          "aggs": { "type": "object", "additionalProperties": { "$ref": "#/components/schemas/Agg" } },
		          "settings": { "type": "object", "properties": { "additional property": { "type": "string" } } }
		        }
		      }
		    }
		  }
		}
		""";

	[Test]
	public async Task Render_EveryRow_ShowsItsPathThroughTheTooltipRule() =>
		(await ShownTooltipsAsync(jsonPath: "")).Should().MatchInlineSnapshot(
			"""
			query -> (none)
			must -> query.must
			field -> query.must[].field
			aggs -> (none)
			terms -> aggs.*.terms
			settings -> (none)
			additional property -> settings.additional property
			"""
		);

	[Test]
	public async Task Render_EveryRowWithoutPaths_ShowsNoTooltip() =>
		(await ShownTooltipsAsync(jsonPath: null)).Should().MatchInlineSnapshot(
			"""
			query -> (none)
			must -> (none)
			field -> (none)
			aggs -> (none)
			terms -> (none)
			settings -> (none)
			additional property -> (none)
			"""
		);

	/// <summary>What tooltip.ts shows on each rendered name: its own data-tooltip, else the permalink label after "Link to ", unless that is the name.</summary>
	private static async Task<string> ShownTooltipsAsync(string? jsonPath)
	{
		var document = await LoadSpecAsync(TooltipSpec);
		var list =
			BuilderFor(document).BuildPropertyList(
				document.Components!.Schemas!["Root"],
				new PropertyTreeScope { Prefix = "req", JsonPath = jsonPath }
			)!;
		var html = await _PropertyList.Create(list).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		return string.Join('\n', RowPattern()
			.Matches(html)
			.Select(row =>
			{
				var (label, name) = (WebUtility.HtmlDecode(row.Groups["label"].Value), WebUtility.HtmlDecode(row.Groups["name"].Value));
				var tooltip = row.Groups["tooltip"].Success
					? WebUtility.HtmlDecode(row.Groups["tooltip"].Value)
					: label == name ? "" : label;
				return $"{name} -> {(tooltip == "" ? "(none)" : tooltip)}";
			}));
	}

	[GeneratedRegex("""aria-label="Link to (?<label>[^"]*)" data-tooltip="Copy link"></a>\s*<code(?: data-tooltip="(?<tooltip>[^"]*)")?>(?<name>[^<]*)</code>""", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex RowPattern();

	[Test]
	public async Task Render_TopLevelRow_HasNoTooltip()
	{
		var list = await BuildAsync("");

		var html = await _PropertyList.Create(list).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().Contain("<code>bool</code>", "a top-level path would only repeat the name");
	}

	[Test]
	public async Task Render_RowWithoutPaths_HasNoTooltip()
	{
		var list = await BuildAsync(null);

		var html = await _PropertyList.Create(list).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().Contain("<code>bool</code>").And.NotContain("data-tooltip-theme");
	}

	[Test]
	public async Task BuildPropertyList_ArrayOfUnion_VariantFieldsReadAsItems()
	{
		var list = await BuildAsync("");

		var pets = list.Items.Single(p => p.Name == "pets");
		var cat = pets.Children.Variants!.Variants.First(v => v.Properties!.Items.Any(p => p.Name == "lives"));

		cat.Properties!.Items.Single(p => p.Name == "lives").JsonPath.Should().Be("pets[].lives");
	}

	[Test]
	public async Task Build_RootArrayOfUnion_PathStartsWithItems()
	{
		var document = await LoadSpecAsync(Spec);

		var body = ApiBodyContent.Build(
			document.Components!.Schemas!["Pets"],
			new PropertyTreeScope { Prefix = "res-200", JsonPath = "", IsResponse = true },
			new SchemaAnalyzer(document),
			BuilderFor(document)
		);

		body.UnionVariants!.Variants.SelectMany(v => v.Properties!.Items).Select(p => p.JsonPath).Should().Contain("[].lives");
	}

	[Test]
	public async Task Build_RootArrayOfObjects_PathStartsWithItems()
	{
		var document = await LoadSpecAsync(Spec);

		var body = ApiBodyContent.Build(
			document.Components!.Schemas!["Many"],
			new PropertyTreeScope { Prefix = "req", JsonPath = "", IsRequest = true },
			new SchemaAnalyzer(document),
			BuilderFor(document)
		);

		body.Properties!.Items.Single().JsonPath.Should().Be("[].field");
	}

	[Test]
	public async Task Render_Permalink_AnnouncesPath()
	{
		var list = await BuildAsync("");

		var html = await _PropertyList.Create(list).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().Contain("""aria-label="Link to bool.must[].field" """.TrimEnd());
	}
}
