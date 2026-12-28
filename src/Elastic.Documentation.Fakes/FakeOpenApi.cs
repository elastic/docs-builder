// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text;

namespace Elastic.Documentation.Fakes;

/// <summary>One generated API: the key it is mounted at, the product it belongs to and its OpenAPI document.</summary>
public sealed record FakeApi(string Key, string Product, string SpecFile, string Json, int Operations);

/// <summary>
/// Generates OpenAPI 3 documents from the seed: tags, paths with a few verbs, parameters, request and response bodies that
/// <c>$ref</c> shared schemas, enums, examples and deprecated operations. The names come from the same vocabulary as the pages.
/// </summary>
public static class FakeOpenApi
{
	public const string Repository = "elastic/fake-specification";

	private static readonly string[] Keys = ["elasticsearch", "kibana", "apm", "apm-agent"];

	/// <summary>The APIs of a world of this size: one small API, then more and bigger ones. Each belongs to one of the <paramref name="products"/>, which the world's catalog holds.</summary>
	public static IReadOnlyList<FakeApi> For(int seed, WorldSize size, IReadOnlyList<string> products)
	{
		var (apis, tags) = size switch
		{
			WorldSize.Small => (1, 2),
			WorldSize.Medium => (2, 5),
			WorldSize.Large => (3, 16),
			_ => (4, 40)
		};
		return [.. Enumerable.Range(0, Math.Min(apis, products.Count)).Select(i => Generate(seed, Keys[i], products[i], tags))];
	}

	public static FakeApi Generate(int seed, string key, string product, int tags)
	{
		var names = Enumerable
			.Range(1, tags)
			.Select(i => $"{WorldGenerator.Words[FakeText.RandomFor(seed, key, i, -6).Next(WorldGenerator.Words.Length)]}-{i}")
			.ToArray();
		var paths = new StringBuilder();
		var schemas = new StringBuilder();
		var operations = 0;
		for (var i = 0; i < names.Length; i++)
		{
			var tag = names[i];
			var schema = Pascal(tag);
			var deprecated = i % 4 == 3;
			if (i > 0)
			{
				_ = paths.Append(',');
				_ = schemas.Append(',');
			}
			_ = paths.Append(Path(tag, schema, deprecated, i % SampleLanguages.Length));
			_ = schemas.Append(Schema(schema));
			operations += 5;
		}
		var json =
			$$"""
			{
			  "openapi": "3.0.3",
			  "info": { "title": "{{Pascal(key)}} fake API", "version": "1.0", "description": "A generated API for the {{product}} product." },
			  "servers": [{ "url": "https://localhost:9200" }],
			  "tags": [{{string.Join(",", names.Select(n => $$"""{ "name": "{{n}}", "description": "Operations on {{n}}." }"""))}}],
			  "paths": { {{paths}} },
			  "components": { "schemas": { {{schemas}}, "Error": { "type": "object", "properties": { "message": { "type": "string" } } } } }
			}
			""";
		return new FakeApi(key, product, $"{key}.json", json, operations);
	}

	private const string VersionEntries = "\"main\":{\"version\":\"9.5\"},\"9.4\":{\"version\":\"9.4\"}";

	/// <summary>The version index with every spec, as the real index lists them.</summary>
	public static string IndexJson(IReadOnlyList<FakeApi> apis) =>
		"{\"" + Repository + "\":{" + string.Join(",", apis.Select(a => "\"" + a.SpecFile + "\":{" + VersionEntries + "}")) + "}}";

	private static string Pascal(string name) =>
		string.Concat(name.Split('-').Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));

	private static readonly (string Lang, string Source)[] SampleLanguages =
	[
		("Console", "POST /_{0}\n{{ \"name\": \"{0}\" }}"),
		("curl", "curl -X POST \"${{ELASTICSEARCH_URL}}/_{0}\" -H \"Content-Type: application/json\" -d '{{\"name\": \"{0}\"}}'"),
		("Python", "client.create(index=\"{0}\", document={{\"name\": \"{0}\"}})"),
		("JavaScript", "await client.create({{ index: '{0}', document: {{ name: '{0}' }} }});"),
		("Java", "client.create(c -> c.index(\"{0}\").document(Map.of(\"name\", \"{0}\")));"),
		("Ruby", "client.create(index: '{0}', body: {{ name: '{0}' }})")
	];

	/// <summary>
	/// The <c>x-codeSamples</c> of an operation that carries <paramref name="count"/> of them. Zero leaves the page to the generated
	/// sample, so across a world the rail shows one card, none (operations without a body) and two to five.
	/// </summary>
	private static string CodeSamples(string tag, int count) =>
		count < 2 ? "" : ", \"x-codeSamples\": [" + string.Join(",", SampleLanguages.Take(count).Select(s => SampleJson(s, tag))) + "]";

	private static string SampleJson((string Lang, string Source) sample, string tag)
	{
		var source = string
			.Format(CultureInfo.InvariantCulture, sample.Source, tag)
			.Replace("\\", "\\\\")
			.Replace("\"", "\\\"")
			.Replace("\n", "\\n");
		return $"{{ \"lang\": \"{sample.Lang}\", \"source\": \"{source}\" }}";
	}

	private static string Path(string tag, string schema, bool deprecated, int samples)
	{
		var id = tag.Replace('-', '_');
		var item = $"#/components/schemas/{schema}";
		var error = "#/components/schemas/Error";
		var flag = deprecated ? "true" : "false";
		return $$"""
			"/_{{tag}}": {
			  "get": {
			    "operationId": "{{id}}.list", "summary": "List {{tag}}", "tags": ["{{tag}}"],
			    "parameters": [{ "name": "size", "in": "query", "description": "How many to return.", "schema": { "type": "integer", "default": 10 } }],
			    "responses": { "200": { "description": "OK", "content": { "application/json": { "schema": { "type": "array", "items": { "$ref": "{{item}}" } } } } } }
			  },
			  "post": {
			    "operationId": "{{id}}.create", "summary": "Create {{tag}}", "tags": ["{{tag}}"]{{CodeSamples(tag, samples)}},
			    "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "{{item}}" }, "example": { "name": "{{tag}}", "status": "active" } } } },
			    "responses": { "201": { "description": "Created", "content": { "application/json": { "schema": { "$ref": "{{item}}" } } } }, "400": { "description": "Bad request", "content": { "application/json": { "schema": { "$ref": "{{error}}" } } } } }
			  }
			},
			"/_{{tag}}/{id}": {
			  "get": {
			    "operationId": "{{id}}.get", "summary": "Get one of {{tag}}", "tags": ["{{tag}}"],
			    "parameters": [{ "name": "id", "in": "path", "required": true, "schema": { "type": "string" } }],
			    "responses": { "200": { "description": "OK", "content": { "application/json": { "schema": { "$ref": "{{item}}" } } } } }
			  },
			  "put": {
			    "operationId": "{{id}}.update", "summary": "Update one of {{tag}}", "tags": ["{{tag}}"],
			    "parameters": [{ "name": "id", "in": "path", "required": true, "schema": { "type": "string" } }],
			    "requestBody": { "content": { "application/json": { "schema": { "$ref": "{{item}}" } } } },
			    "responses": { "200": { "description": "OK" } }
			  },
			  "delete": {
			    "operationId": "{{id}}.delete", "summary": "Delete one of {{tag}}", "tags": ["{{tag}}"], "deprecated": {{flag}},
			    "parameters": [{ "name": "id", "in": "path", "required": true, "schema": { "type": "string" } }],
			    "responses": { "204": { "description": "Deleted" } }
			  }
			}
			""";
	}

	private static string Schema(string schema) =>
		$$"""
		"{{schema}}": { "type": "object", "required": ["name"], "properties": {
		  "id": { "type": "string", "example": "abc123" },
		  "name": { "type": "string", "description": "The name of the {{schema}}." },
		  "status": { "type": "string", "enum": ["active", "paused", "archived"] },
		  "count": { "type": "integer", "format": "int32", "example": 3 },
		  "created": { "type": "string", "format": "date-time" }
		} }
		""";
}

/// <summary>Serves the version index and the specs of the APIs, so the assembler never reaches the real distribution.</summary>
public sealed class FakeOpenApiHandler(IReadOnlyList<FakeApi> apis) : HttpMessageHandler
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath;
		if (path.EndsWith("index.json", StringComparison.Ordinal))
			return Task.FromResult(Json(FakeOpenApi.IndexJson(apis)));
		var api = apis.FirstOrDefault(a => path.EndsWith("/" + a.SpecFile, StringComparison.Ordinal));
		return Task.FromResult(api is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json(api.Json));
	}

	private static HttpResponseMessage Json(string body) =>
		new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
