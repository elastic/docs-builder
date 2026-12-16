// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using Elastic.ApiExplorer.Components.PropertyTree;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation.Extensions;
using Microsoft.AspNetCore.Html;

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>Reads the JSON produced by Arrow Java's Schema.toJson() into the property tree the API reference renders.</summary>
internal static class ArrowSchemaParser
{
	public static ArrowSchema Parse(string json, string anchorPrefix)
	{
		using var document = JsonDocument.Parse(json);
		try
		{
			var fields = Require(document.RootElement, "fields");
			if (fields.ValueKind != JsonValueKind.Array || fields.GetArrayLength() == 0)
				throw new JsonException("Arrow schema requires a non-empty fields array.");
			return new ArrowSchema(
				new ApiPropertyList(ParseFields(fields, new FieldScope(anchorPrefix, "", 0))),
				ParseMetadata(document.RootElement)
			);
		}
		catch (InvalidOperationException e)
		{
			throw new JsonException("Arrow schema contains a field with an invalid value.", e);
		}
		catch (FormatException e)
		{
			throw new JsonException("Arrow schema contains a field with an invalid number.", e);
		}
	}

	/// <param name="AnchorPrefix">The anchor id of the parent row, or the schema's own id at the top.</param>
	/// <param name="Path">The dotted path of the parent; empty at the top.</param>
	private readonly record struct FieldScope(string AnchorPrefix, string Path, int Depth);

	private static ApiProperty[] ParseFields(JsonElement fields, FieldScope scope)
	{
		var elements = fields.EnumerateArray().ToArray();
		return elements.Select((field, index) => ParseField(field, scope, index == elements.Length - 1)).ToArray();
	}

	private static ApiProperty ParseField(JsonElement field, FieldScope scope, bool isLast)
	{
		var name = String(field, "name");
		var nullable = Require(field, "nullable");
		if (nullable.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
			throw new JsonException($"Field '{name}' requires a boolean nullable value.");
		var type = Require(field, "type");
		var children = Require(field, "children");
		if (children.ValueKind != JsonValueKind.Array)
			throw new JsonException($"Field '{name}' requires a children array.");

		var metadata = ParseMetadata(field)
			.Select(entry => new ConstraintDisplay($"{SingleLine(entry.Key)}: ", SingleLine(entry.Value)))
			.ToArray();

		var path = scope.Path.Length == 0 ? name : $"{scope.Path}.{name}";
		var anchorId = $"{scope.AnchorPrefix}-{name.Slugify()}";
		var typeName = String(type, "name");
		var nested = ParseFields(children, new FieldScope(anchorId, path, scope.Depth + 1));
		return new ApiProperty
		{
			Name = SingleLine(name),
			AnchorId = anchorId,
			JsonPath = path,
			Depth = scope.Depth,
			IsRequired = false,
			IsNullable = nullable.GetBoolean(),
			IsLast = isLast,
			IsRecursive = false,
			IsRequest = false,
			Type = new TypeAnnotation([
				new TypeSpan(SingleLine(FormatType(type) + FormatDictionary(field)), CssClassOf(typeName))
			]).WithConstraints(metadata),
			DescriptionHtml = HtmlString.Empty,
			DescriptionMarkdown = null,
			ShowDeprecatedBadge = false,
			IsCollapsible = nested.Length > 0,
			DefaultExpanded = true,
			NestedCount = nested.Length,
			Children = nested.Length == 0
				? ApiPropertyChildren.None
				: new ApiPropertyChildren { Kind = ChildKind.PropertyList, UseHidden = false, Properties = new ApiPropertyList(nested) }
		};
	}

	// A field stays on one line in every output, so line breaks in schema data are shown escaped.
	private static string SingleLine(string value) => value.Replace("\r", "\\r").Replace("\n", "\\n");

	private static IReadOnlyList<KeyValuePair<string, string>> ParseMetadata(JsonElement owner)
	{
		if (!owner.TryGetProperty("metadata", out var entries))
			return [];
		if (entries.ValueKind != JsonValueKind.Array)
			throw new JsonException("Arrow schema requires a metadata array.");
		return entries
			.EnumerateArray()
			.Select(entry => new KeyValuePair<string, string>(String(entry, "key"), String(entry, "value")))
			.ToArray();
	}

	private static string FormatDictionary(JsonElement field)
	{
		if (!field.TryGetProperty("dictionary", out var dictionary) || dictionary.ValueKind == JsonValueKind.Null)
			return "";
		var id = Require(dictionary, "id").GetInt64();
		var indexType = FormatType(Require(dictionary, "indexType"));
		var ordered = Require(dictionary, "isOrdered").GetBoolean();
		return $" [dictionary: id={id}, indexType={indexType}, isOrdered={ordered.ToString().ToLowerInvariant()}]";
	}

	// Containers read as wrappers, like an array or a map on an API page; everything else is a primitive.
	private static string CssClassOf(string typeName) =>
		typeName is "struct" or "list" or "largelist" or "listview" or "largelistview" or "fixedsizelist" or "map" or "union"
			? SchemaHelpers.WrapperCssClass
			: SchemaHelpers.PrimitiveCssClass;

	private static string FormatType(JsonElement type)
	{
		var name = String(type, "name");
		return name switch
		{
			"null" => "Null",
			"struct" => "Struct",
			"list" => "List",
			"largelist" => "LargeList",
			"listview" => "ListView",
			"map" => "Map[keysSorted=" + Require(type, "keysSorted").GetBoolean().ToString().ToLowerInvariant() + "]",
			"bool" => "Boolean",
			"utf8" => "VarChar",
			"largeutf8" => "LargeVarChar",
			"utf8view" => "ViewVarChar",
			"binary" => "VarBinary",
			"largebinary" => "LargeVarBinary",
			"binaryview" => "ViewVarBinary",
			"int" => $"{(Require(type, "isSigned").GetBoolean() ? "Int" : "UInt")}{Require(type, "bitWidth").GetInt32()}",
			"floatingpoint" => String(type, "precision") switch
			{
				"HALF" => "Float16",
				"SINGLE" => "Float32",
				"DOUBLE" => "Float64",
				var precision => throw new JsonException($"Unknown Arrow floating-point precision '{precision}'.")
			},
			"timestamp" => FormatTimestamp(type),
			"date" => String(type, "unit") switch
			{
				"DAY" => "DateDay",
				"MILLISECOND" => "DateMilli",
				var unit => throw new JsonException($"Unknown Arrow date unit '{unit}'.")
			},
			"time" => "Time" + TimeUnit(type),
			"duration" => "Duration[" + String(type, "unit") + "]",
			"fixedsizebinary" => "FixedSizeBinary[" + Require(type, "byteWidth").GetInt32() + "]",
			"fixedsizelist" => "FixedSizeList[" + Require(type, "listSize").GetInt32() + "]",
			"decimal" =>
				"Decimal["
					+ Require(type, "precision").GetInt32()
					+ ", "
					+ Require(type, "scale").GetInt32()
					+ ", "
					+ Require(type, "bitWidth").GetInt32()
					+ "]",
			_ => FormatOtherType(type, name)
		};
	}

	private static string FormatTimestamp(JsonElement type)
	{
		var timestamp = "TimeStamp" + TimeUnit(type);
		if (!type.TryGetProperty("timezone", out var zone) || zone.ValueKind == JsonValueKind.Null)
			return timestamp;
		if (zone.ValueKind != JsonValueKind.String)
			throw new JsonException("Arrow timestamp timezone must be a string or null.");
		var timezone = zone.GetString();
		return string.IsNullOrEmpty(timezone) ? timestamp : $"{timestamp}TZ[{timezone}]";
	}

	// Preserve unfamiliar Arrow type parameters rather than silently presenting a different physical type.
	private static string FormatOtherType(JsonElement type, string name)
	{
		var parameters = type
			.EnumerateObject()
			.Where(property => property.Name != "name")
			.Select(property => $"{property.Name}={property.Value.GetRawText()}");
		var suffix = string.Join(", ", parameters);
		return suffix.Length == 0 ? name : $"{name}[{suffix}]";
	}

	private static string TimeUnit(JsonElement type) => String(type, "unit") switch
	{
		"SECOND" => "Sec",
		"MILLISECOND" => "Milli",
		"MICROSECOND" => "Micro",
		"NANOSECOND" => "Nano",
		var unit => throw new JsonException($"Unknown Arrow time unit '{unit}'.")
	};

	private static JsonElement Require(JsonElement value, string name) =>
		value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property)
			? property
			: throw new JsonException($"Arrow schema is missing '{name}'.");

	private static string String(JsonElement value, string name)
	{
		var property = Require(value, name);
		return property.ValueKind == JsonValueKind.String
			? property.GetString()!
			: throw new JsonException($"Arrow schema '{name}' must be a string.");
	}
}

internal sealed record ArrowSchema(ApiPropertyList Tree, IReadOnlyList<KeyValuePair<string, string>> Metadata);
