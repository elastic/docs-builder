// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text;
using AwesomeAssertions;
using Elastic.ApiExplorer;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Operations;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.ApiExplorer.Tests.Generation;

public class ReaderTests
{
	private static IFileInfo LocalSpecFile()
	{
		var fileSystem = new FileSystem();
		var path = fileSystem.Path.Combine(AppContext.BaseDirectory, "TestData", "elasticsearch-openapi.json");
		return fileSystem.FileInfo.New(path);
	}

	[Test]
	public async Task Reads()
	{
		var x = await OpenApiReader.Instance.ReadAsync(LocalSpecFile()).DocumentOrNullAsync();

		x.Should().NotBeNull();
		x.BaseUri.Should().NotBeNull();
	}

	[Test]
	[Arguments("json", /*lang=json,strict*/ """{"openapi":"3.1.0","info":{"title":"Test","version":"1.0"},"paths":{}}""")]
	[Arguments("yaml", "openapi: 3.1.0\ninfo:\n  title: Test\n  version: 1.0\npaths: {}")]
	[Arguments("json", /*lang=json,strict*/ """{"swagger":"2.0","info":{"title":"Test","version":"1"},"paths":{},"host":"example.com","basePath":"/"}""")]
	[Arguments("yaml", "swagger: \"2.0\"\ninfo:\n  title: Test\n  version: \"1\"\nhost: example.com\nbasePath: /\npaths: {}")]
	public async Task ReadsStream(string extension, string specification)
	{
		var stream = new ReadOnlyMemoryStream(Encoding.UTF8.GetBytes(specification));

		var document = await OpenApiReader.Instance.ReadAsync(stream, $"openapi.{extension}").DocumentOrNullAsync();

		document.Should().NotBeNull();
		document.Info.Title.Should().Be("Test");
	}

	[Test]
	public async Task ReadsSwagger20Fixture()
	{
		var path = Path.Combine(AppContext.BaseDirectory, "TestData", "swagger-2.0-sample.json");
		var fileSystem = new FileSystem();
		var fileInfo = fileSystem.FileInfo.New(path);

		var document = await OpenApiReader.Instance.ReadAsync(fileInfo).DocumentOrNullAsync();

		document.Should().NotBeNull();
		document.Info.Title.Should().Be("Sample API");
		document.Paths.Should().ContainKey("/deployments");
		document.Paths.Should().ContainKey("/deployments/{id}");
		document.Paths.Should().ContainKey("/users/login");
		document.Components?.SecuritySchemes.Should().ContainKey("apiKey");
		document.Components?.SecuritySchemes.Should().ContainKey("basicAuth");
	}

	[Test]
	[Arguments("not valid host")]
	[Arguments("api{{prod.example.com")] // opening brace only — not a complete template placeholder
	[Arguments("{{hostname}}suffix")] // does not end with }}
	public async Task ReadsSwagger20WithInvalidHost_EmitsError(string host)
	{
		// Genuinely malformed hosts must remain hard errors. Only a host value that is itself
		// a complete {{...}} template placeholder (starts with {{ and ends with }}) is downgraded.
		var spec = $$$"""{"swagger":"2.0","info":{"title":"T","version":"1"},"host":"{{{host}}}","basePath":"/","paths":{}}""";
		var stream = new ReadOnlyMemoryStream(Encoding.UTF8.GetBytes(spec));
		var collector = new DiagnosticsCollector([]);

		var document = await OpenApiReader.Instance.ReadAsync(stream, "spec.json", collector).DocumentOrNullAsync();

		document.Should().NotBeNull();
		collector.Errors.Should().BeGreaterThan(0, "a non-placeholder invalid host must remain a hard error");
		collector.Warnings.Should().Be(0);
	}

	[Test]
	public async Task ReadAsync_Yaml_QuotedNumericVersion_NotCoercedToNumber()
	{
		// Regression: a quoted "2.0" YAML scalar was coerced to the JSON number 2 by WriteScalar,
		// causing Microsoft.OpenApi's version detector to see "2" instead of "2.0" and fail to parse
		// the document as Swagger 2.0.
		const string yaml = "swagger: \"2.0\"\ninfo:\n  title: QuotedVersion\n  version: \"1\"\nhost: h\nbasePath: /\npaths: {}";
		var stream = new ReadOnlyMemoryStream(Encoding.UTF8.GetBytes(yaml));

		var doc = await OpenApiReader.Instance.ReadAsync(stream, "spec.yaml").DocumentOrNullAsync();

		doc.Should().NotBeNull("a quoted '2.0' YAML scalar must not be coerced to the JSON number 2");
		doc.Info.Title.Should().Be("QuotedVersion");
	}

	[Test]
	[Arguments("spec.json", "{\"swagger\":\"2.0\",\"info\":{\"title\":\"T\",\"version\":\"1\"},\"host\":\"example.com\",\"basePath\":\"/v1\",\"paths\":{}}")]
	[Arguments("spec.yaml", "swagger: '2.0'\ninfo:\n  title: T\n  version: '1'\nhost: example.com\nbasePath: /v1\npaths: {}")]
	[Arguments("spec.json", "{\"swagger\":\"2.0\",\"info\":{\"title\":\"T\",\"version\":\"1\"},\"host\":\"example.com\",\"basePath\":\"/v1\",\"schemes\":[],\"paths\":{}}")]
	[Arguments("spec.yaml", "swagger: '2.0'\ninfo:\n  title: T\n  version: '1'\nhost: example.com\nbasePath: /v1\nschemes: []\npaths: {}")]
	public async Task ReadAsync_Swagger20HostWithoutSchemes_DefaultsToHttps(string fileName, string content)
	{
		// Microsoft.OpenApi assigns UriBuilder.Host = "//host" when schemes is missing, which .NET 11 rejects.
		var stream = new ReadOnlyMemoryStream(Encoding.UTF8.GetBytes(content));
		var collector = new DiagnosticsCollector([]);

		var doc = await OpenApiReader.Instance.ReadAsync(stream, fileName, collector).DocumentOrNullAsync();

		doc.Should().NotBeNull();
		collector.Errors.Should().Be(0);
		doc.Servers.Should().ContainSingle().Which.Url.Should().Be("https://example.com/v1");
	}

	[Test]
	public async Task ReadsYamlSpec_WithQuotedPathKeys()
	{
		// Quoted mapping keys ('/path/{id}') must reach Microsoft.OpenApi as the bare path, not as the
		// quoted YAML representation, otherwise every path is rejected as "not a valid property".
		const string yaml =
			"openapi: 3.0.3\ninfo:\n  title: Quoted\n  version: '1'\npaths:\n  '/items/{item_id}':\n    get:\n      responses:\n        '200':\n          description: ok\n";
		var stream = new ReadOnlyMemoryStream(Encoding.UTF8.GetBytes(yaml));
		var collector = new DiagnosticsCollector([]);

		var document = await OpenApiReader.Instance.ReadAsync(stream, "spec.yaml", collector).DocumentOrNullAsync();

		document.Should().NotBeNull();
		document.Paths.Should().ContainKey("/items/{item_id}");
		collector.Errors.Should().Be(0);
	}

	[Test]
	[Arguments("ece-template-host.json")]
	[Arguments("ece-template-host.yaml")]
	public async Task ReadsSwagger20WithTemplateHost_EmitsHintNotError(string fixture)
	{
		// Swagger 2.0 specs such as the ECE API use {{hostname}} as a placeholder value.
		// Microsoft.OpenApi treats that as an invalid host, but the document still parses
		// correctly. The reader must downgrade this to a hint so generation is not blocked.
		// Both JSON and YAML variants are tested because the YAML path converts to JSON first.
		var path = Path.Combine(AppContext.BaseDirectory, "TestData", fixture);
		var fileSystem = new FileSystem();
		var fileInfo = fileSystem.FileInfo.New(path);
		var collector = new DiagnosticsCollector([]);

		var document = await OpenApiReader.Instance.ReadAsync(fileInfo, collector).DocumentOrNullAsync();

		document.Should().NotBeNull();
		document.Info.Title.Should().Be("Elastic Cloud Enterprise API");
		document.Paths.Should().ContainKey("/account");
		collector.Errors.Should().Be(0, "an invalid-host placeholder must not be treated as a hard error");
		collector.Hints.Should().BeGreaterThan(0, "the invalid-host diagnostic must be emitted as a hint");
	}

	[Test]
	public async Task Navigation()
	{
		var collector = new DiagnosticsCollector([]);
		var context = TestHelpers.CreateBuildContext(collector);
		var generator = new OpenApiGenerator(NullLoggerFactory.Instance, context, NoopMarkdownStringRenderer.Instance);

		var openApiDocument = await OpenApiReader.Instance.ReadAsync(LocalSpecFile()).DocumentOrNullAsync();
		openApiDocument.Should().NotBeNull();
		var navigation = generator.CreateNavigation("elasticsearch", openApiDocument);

		navigation.Should().NotBeNull();
	}
}
