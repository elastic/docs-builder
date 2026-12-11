// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

/// <summary>Adapts the JSON produced by Arrow Java's Schema.toJson() to renderable fields.</summary>
internal static class ArrowSchemaParser
{
	public static ArrowSchema Parse(string json)
	{
		using var document = JsonDocument.Parse(json);
		try
		{
			var fields = Require(document.RootElement, "fields");
			if (fields.ValueKind != JsonValueKind.Array || fields.GetArrayLength() == 0)
				throw new JsonException("Arrow schema requires a non-empty fields array.");
			return new ArrowSchema(fields.EnumerateArray().Select(ParseField).ToArray(), ParseMetadata(document.RootElement));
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

	private static SchemaField ParseField(JsonElement field)
	{
		var name = String(field, "name");
		var nullable = Require(field, "nullable");
		if (nullable.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
			throw new JsonException($"Field '{name}' requires a boolean nullable value.");
		var type = Require(field, "type");
		var children = Require(field, "children");
		if (children.ValueKind != JsonValueKind.Array)
			throw new JsonException($"Field '{name}' requires a children array.");

		return new SchemaField(
			name,
			FormatType(type) + FormatDictionary(field),
			nullable.GetBoolean(),
			ParseMetadata(field),
			children.EnumerateArray().Select(ParseField).ToArray()
		);
	}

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

internal sealed record ArrowSchema(IReadOnlyList<SchemaField> Fields, IReadOnlyList<KeyValuePair<string, string>> Metadata);
