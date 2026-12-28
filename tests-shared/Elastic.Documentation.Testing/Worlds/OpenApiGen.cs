// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json.Nodes;
using CsCheck;

namespace Elastic.Documentation.Testing.Worlds;

/// <summary>
/// Generates OpenAPI 3 documents as JSON text: paths with path parameters, operations with query parameters,
/// request bodies, responses, security, tags and deprecation, over schemas that nest, repeat and branch into unions.
/// The text is what an API reference is built from, so it goes through the same reader as a real spec.
/// </summary>
public static class OpenApiGen
{
	private static readonly string[] Words =
	[
		"items",
		"users",
		"_cluster",
		"_search",
		"indices",
		"snapshots",
		"rules",
		"alerts",
		"café",
		"a-b"
	];

	// Descriptions are Markdown that the page renders, so they carry the constructs the renderer has to survive.
	private static readonly string[] Descriptions =
	[
		"Plain text.",
		"**Bold** and `code` with a [link](https://example.com).",
		"- one\n- two\n- three",
		"A <script>alert(1)</script> tag, & an ampersand, and \"quotes\".",
		"Line one.\n\n```json\n{ \"a\": 1 }\n```\n\nLine two.",
		"> **Warning**\n> Be careful."
	];

	private static readonly string[] Methods = ["get", "post", "put", "delete", "patch"];
	private static readonly string[] Tags = ["search", "documents", "admin", "misc"];
	private static readonly string[] Scalars = ["string", "integer", "number", "boolean"];

	private enum Shape
	{
		Scalar,
		Enum,
		Object,
		Array,
		Map,
		Union
	}

	private sealed record SchemaSpec(Shape Shape, string Description, bool Deprecated, int Count, IReadOnlyList<SchemaSpec> Children);

	private sealed record OperationSpec(
		string Method,
		string Description,
		string Tag,
		bool Deprecated,
		IReadOnlyList<string> QueryTypes,
		SchemaSpec Body,
		bool SendsBody,
		int Security
	);

	private sealed record PathSpec(string Path, IReadOnlyList<string> Parameters, IReadOnlyList<OperationSpec> Operations);

	private static Gen<SchemaSpec> Leaf { get; } = Gen.Select(
		Gen.Bool,
		Gen.Int[1, 4],
		Gen.OneOf(Descriptions),
		(isEnum, count, description) => new SchemaSpec(isEnum ? Shape.Enum : Shape.Scalar, description, false, count, [])
	);

	private static Gen<SchemaSpec> Schema(int depth)
	{
		if (depth <= 0)
			return Leaf;
		var child = Schema(depth - 1);
		return Gen.Frequency(
			(4, Leaf),
			(3, Gen.Select(
				Gen.OneOf(Descriptions),
				Gen.Bool,
				child.List[1, 4],
				(d, deprecated, kids) => new SchemaSpec(Shape.Object, d, deprecated, 0, kids)
			)),
			(2, child.Select(c => new SchemaSpec(Shape.Array, "", false, 0, [c]))),
			(1, child.Select(c => new SchemaSpec(Shape.Map, "", false, 0, [c]))),
			(1, Gen.Select(child, child, (a, b) => new SchemaSpec(Shape.Union, "", false, 0, [a, b])))
		);
	}

	private static Gen<string> PathText { get; } = Gen.Select(
		Gen.OneOf(Words).List[1, 3],
		Gen.Bool,
		(words, trailing) => "/" + string.Join('/', trailing ? [.. words, "{id}"] : words)
	);

	private static Gen<OperationSpec> Operation { get; } = Gen.Select(
		Gen.OneOf(Methods),
		Gen.OneOf(Descriptions),
		Gen.OneOf(Tags),
		Gen.Bool,
		Gen.OneOf(Scalars).List[0, 2],
		Schema(2),
		Gen.Bool,
		Gen.Int[0, 2],
		(method, description, tag, deprecated, query, body, sendsBody, security) => new OperationSpec(
			method,
			description,
			tag,
			deprecated,
			query,
			body,
			sendsBody,
			security
		)
	);

	private static Gen<PathSpec> Path { get; } = Gen.Select(
		PathText,
		Operation.List[1, 3],
		(path, operations) => new PathSpec(
			path,
			path.Contains("{id}", StringComparison.Ordinal) ? ["id"] : [],
			[.. operations.DistinctBy(o => o.Method)]
		)
	);

	private static JsonNode SchemaJson(SchemaSpec spec)
	{
		switch (spec.Shape)
		{
			case Shape.Scalar:
				return new JsonObject { ["type"] = Scalars[spec.Count - 1], ["description"] = spec.Description };
			case Shape.Enum:
				return new JsonObject
				{
					["type"] = "string",
					["description"] = spec.Description,
					["enum"] = new JsonArray([.. Enumerable.Range(1, spec.Count).Select(i => (JsonNode)JsonValue.Create($"value-{i}"))])
				};
			case Shape.Array:
				return new JsonObject { ["type"] = "array", ["items"] = SchemaJson(spec.Children[0]) };
			case Shape.Map:
				return new JsonObject { ["type"] = "object", ["additionalProperties"] = SchemaJson(spec.Children[0]) };
			case Shape.Union:
				return new JsonObject { ["oneOf"] = new JsonArray(SchemaJson(spec.Children[0]), SchemaJson(spec.Children[1])) };
			case Shape.Object:
			default:
				var properties = new JsonObject();
				for (var i = 0; i < spec.Children.Count; i++)
				{
					var property = SchemaJson(spec.Children[i]);
					if (i == 0 && spec.Deprecated)
						property["deprecated"] = true;
					properties[$"field{i}"] = property;
				}
				return new JsonObject
				{
					["type"] = "object",
					["description"] = spec.Description,
					["properties"] = properties,
					["required"] = new JsonArray("field0")
				};
		}
	}

	private static JsonNode OperationJson(PathSpec path, OperationSpec spec, int index)
	{
		var operation = new JsonObject
		{
			["operationId"] = $"{spec.Method}-{index}",
			["summary"] = $"{spec.Method.ToUpperInvariant()} {path.Path}",
			["description"] = spec.Description,
			["tags"] = new JsonArray(spec.Tag),
			["deprecated"] = spec.Deprecated
		};
		var parameters = new JsonArray();
		foreach (var name in path.Parameters)
			parameters.Add(new JsonObject
			{
				["name"] = name,
				["in"] = "path",
				["required"] = true,
				["schema"] = new JsonObject { ["type"] = "string" }
			});
		for (var i = 0; i < spec.QueryTypes.Count; i++)
			parameters.Add(new JsonObject
			{
				["name"] = $"query-{i}",
				["in"] = "query",
				["schema"] = new JsonObject { ["type"] = spec.QueryTypes[i] }
			});
		if (parameters.Count > 0)
			operation["parameters"] = parameters;
		if (spec.SendsBody && spec.Method is "post" or "put" or "patch")
		{
			operation["requestBody"] = new JsonObject
			{
				["required"] = true,
				["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = SchemaJson(spec.Body) } }
			};
		}
		operation["responses"] = new JsonObject
		{
			["200"] = new JsonObject
			{
				["description"] = "OK",
				["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = SchemaJson(spec.Body) } }
			},
			["404"] = new JsonObject { ["description"] = "Not found" }
		};
		if (spec.Security == 1)
			operation["security"] = new JsonArray(new JsonObject { ["apiKeyAuth"] = new JsonArray() });
		else if (spec.Security == 2)
			operation["security"] = new JsonArray();
		return operation;
	}

	private static string ToJson(IReadOnlyList<PathSpec> paths, bool documentSecurity)
	{
		var pathsNode = new JsonObject();
		var index = 0;
		foreach (var path in paths.DistinctBy(p => p.Path))
		{
			var item = new JsonObject();
			foreach (var operation in path.Operations)
				item[operation.Method] = OperationJson(path, operation, index++);
			pathsNode[path.Path] = item;
		}
		var document = new JsonObject
		{
			["openapi"] = "3.0.3",
			["info"] = new JsonObject { ["title"] = "Generated API", ["version"] = "1.0.0", ["description"] = Descriptions[1] },
			["servers"] = new JsonArray(new JsonObject { ["url"] = "https://generated.example.test" }),
			["tags"] = new JsonArray([.. Tags.Select(t => (JsonNode)new JsonObject { ["name"] = t, ["description"] = Descriptions[0] })]),
			["paths"] = pathsNode,
			["components"] = new JsonObject
			{
				["securitySchemes"] = new JsonObject
				{
					["apiKeyAuth"] = new JsonObject { ["type"] = "apiKey", ["in"] = "header", ["name"] = "Authorization" }
				}
			}
		};
		if (documentSecurity)
			document["security"] = new JsonArray(new JsonObject { ["apiKeyAuth"] = new JsonArray() });
		return document.ToJsonString();
	}

	/// <summary>An OpenAPI document with one to four paths, each with one to three operations.</summary>
	public static Gen<string> Documents { get; } = Gen.Select(Path.List[1, 4], Gen.Bool, ToJson);
}
