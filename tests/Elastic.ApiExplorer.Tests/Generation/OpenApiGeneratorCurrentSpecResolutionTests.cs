// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions;
using System.Net;
using AwesomeAssertions;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using FakeItEasy;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Tests.Generation;

public class OpenApiGeneratorCurrentSpecResolutionTests
{
	private static readonly Uri BaseUri = new("https://cdn.example/");

	private static ResolvedApiConfiguration ApiConfig(Product product, IFileInfo? localSpecFile = null) =>
		new() { ProductKey = product.Id, Product = product, SpecFileName = "elasticsearch-openapi.json", LocalSpecFile = localSpecFile };

	[Test]
	public async Task ResolveDocumentsForProduct_VersionlessLocalSpec_RendersLocalFileWithoutNetwork()
	{
		var collector = new DiagnosticsCollector([]);
		var versionless = TestHelpers.CreateVersionlessConfiguration();
		var product = TestHelpers.CreateProduct("cloud-serverless", versionless.GetVersioningSystem(VersioningSystemId.Serverless));
		var products = new ProductCatalog
		{
			Products = new Dictionary<string, Product> { [product.Id] = product }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase)
		};
		var context = TestHelpers.CreateScopedBuildContext(collector, versionless, products);
		var localFile = new FileSystem().FileInfo.New(Path.Combine(AppContext.BaseDirectory, "TestData", "elasticsearch-openapi.json"));
		var expectedDocument = SpecDocument();
		var reader = A.Fake<IOpenApiSpecificationReader>();
		A.CallTo(() => reader.ReadAsync(localFile, A<IDiagnosticsCollector?>._)).Returns(
			OpenApiReadTestExtensions.ReadSpec(expectedDocument)
		);

		var handler = new ThrowingHandler();
		using var versionIndexClient = new VersionIndexClient(BaseUri, handler);
		var generator = new OpenApiGenerator(
			NullLoggerFactory.Instance,
			context,
			NoopMarkdownStringRenderer.Instance,
			versionIndexClient,
			reader
		);

		var documents = (await generator.ResolveDocumentsForProduct(
			"cloud-serverless",
			ApiConfig(product, localFile),
			TestContext.Current!.Execution.CancellationToken
		)).Documents;

		documents.Should().ContainSingle().Which.Document.Should().BeSameAs(expectedDocument);
		handler.CallCount.Should().Be(0, "a versionless local spec must short-circuit remote version resolution");
		A.CallTo(() => reader.ReadAsync(localFile, A<IDiagnosticsCollector?>._)).MustHaveHappenedOnceExactly();
	}

	[Test]
	public async Task ResolveDocumentsForProduct_VersionlessLocalSpecMissing_SkipsTheSpec()
	{
		var documents = await ResolveVersionlessLocalSpecAsync(new Missing());

		documents.Should().BeEmpty("a local spec that does not exist is skipped");
	}

	[Test]
	public async Task ResolveDocumentsForProduct_VersionlessLocalSpecUnreadable_SkipsTheSpec()
	{
		var documents = await ResolveVersionlessLocalSpecAsync(new Unreadable<OpenApiDocument>([]));

		documents.Should().BeEmpty("a local spec that cannot be parsed is skipped; the parse errors are already in the collector");
	}

	private static async Task<IReadOnlyList<VersionedOpenApiDocument>> ResolveVersionlessLocalSpecAsync(ReadResult<OpenApiDocument> read)
	{
		var collector = new DiagnosticsCollector([]);
		var versionless = TestHelpers.CreateVersionlessConfiguration();
		var product = TestHelpers.CreateProduct("cloud-serverless", versionless.GetVersioningSystem(VersioningSystemId.Serverless));
		var products = new ProductCatalog
		{
			Products = new Dictionary<string, Product> { [product.Id] = product }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase)
		};
		var context = TestHelpers.CreateScopedBuildContext(collector, versionless, products);
		var localFile = new FileSystem().FileInfo.New(Path.Combine(AppContext.BaseDirectory, "TestData", "elasticsearch-openapi.json"));
		var reader = A.Fake<IOpenApiSpecificationReader>();
		A.CallTo(() => reader.ReadAsync(localFile, A<IDiagnosticsCollector?>._)).Returns(read);
		using var versionIndexClient = new VersionIndexClient(BaseUri, new ThrowingHandler());
		var generator = new OpenApiGenerator(
			NullLoggerFactory.Instance,
			context,
			NoopMarkdownStringRenderer.Instance,
			versionIndexClient,
			reader
		);

		return (await generator.ResolveDocumentsForProduct(
			"cloud-serverless",
			ApiConfig(product, localFile),
			TestContext.Current!.Execution.CancellationToken
		)).Documents;
	}

	[Test]
	public async Task ResolveDocumentsForProduct_NoLocalSpec_ResolvesRemoteMainThroughVersionIndex()
	{
		var collector = new CapturingDiagnosticsCollector();
		var stack = TestHelpers.CreateStackVersionsConfiguration(currentMajor: 9);
		var product = TestHelpers.CreateProduct("elasticsearch", stack.GetVersioningSystem(VersioningSystemId.Stack));
		var git = new GitCheckoutInformation
		{
			Branch = "main",
			Remote = "https://github.com/elastic/elasticsearch.git",
			Ref = "refs/heads/main"
		};
		var context = TestHelpers.CreateScopedBuildContext(collector, stack, git: git);

		var handler = new StubHandler(
			request => request.RequestUri!.AbsolutePath.EndsWith("index.json", StringComparison.Ordinal)
				? IndexResponse(/*lang=json,strict*/
					"""
				{
					"elastic/elasticsearch": {
						"elasticsearch-openapi.json": {
							"main": { "version": "main" }
						}
					}
				}
				"""
				)
				: SpecResponse()
		);
		using var versionIndexClient = new VersionIndexClient(BaseUri, handler, sleep: (_, _) => Task.CompletedTask);
		var expectedDocument = SpecDocument();
		var reader = A.Fake<IOpenApiSpecificationReader>();
		A.CallTo(() => reader.ReadAsync(A<Stream>._, "elasticsearch-openapi.json", A<IDiagnosticsCollector?>._)).Returns(
			OpenApiReadTestExtensions.ParsedSpec(expectedDocument)
		);
		var generator = new OpenApiGenerator(
			NullLoggerFactory.Instance,
			context,
			NoopMarkdownStringRenderer.Instance,
			versionIndexClient,
			reader
		);

		var errorsBeforeResolution = collector.Errors;

		var documents = (await generator.ResolveDocumentsForProduct(
			"elasticsearch",
			ApiConfig(product),
			TestContext.Current!.Execution.CancellationToken
		)).Documents;

		documents.Should().ContainSingle().Which.Document.Should().BeSameAs(expectedDocument);
		handler.RequestedPaths.Should().BeEquivalentTo(["/index.json", "/elastic/elasticsearch/main/elasticsearch-openapi.json"]);
		collector.Errors.Should().Be(errorsBeforeResolution, string.Join("; ", collector.ErrorMessages));
		A.CallTo(
			() => reader.ReadAsync(A<Stream>._, "elasticsearch-openapi.json", A<IDiagnosticsCollector?>._)
		).MustHaveHappenedOnceExactly();
	}

	[Test]
	public async Task ResolveDocumentsForProduct_NoLocalSpecAndIndexUnreachable_ReturnsEmptyAndEmitsError()
	{
		var collector = new DiagnosticsCollector([]);
		var stack = TestHelpers.CreateStackVersionsConfiguration(currentMajor: 9);
		var product = TestHelpers.CreateProduct("elasticsearch", stack.GetVersioningSystem(VersioningSystemId.Stack));
		var git = new GitCheckoutInformation
		{
			Branch = "main",
			Remote = "https://github.com/elastic/elasticsearch.git",
			Ref = "refs/heads/main"
		};
		var context = TestHelpers.CreateScopedBuildContext(collector, stack, git: git);

		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		using var versionIndexClient = new VersionIndexClient(BaseUri, handler, maxAttempts: 1, sleep: (_, _) => Task.CompletedTask);
		var reader = A.Fake<IOpenApiSpecificationReader>();
		var generator = new OpenApiGenerator(
			NullLoggerFactory.Instance,
			context,
			NoopMarkdownStringRenderer.Instance,
			versionIndexClient,
			reader
		);
		var errorsBeforeResolution = collector.Errors;

		var documents = (await generator.ResolveDocumentsForProduct(
			"elasticsearch",
			ApiConfig(product),
			TestContext.Current!.Execution.CancellationToken
		)).Documents;

		documents.Should().BeEmpty();
		collector.Errors.Should().BeGreaterThan(errorsBeforeResolution);
		A.CallTo(() => reader.ReadAsync(A<IFileInfo>._, A<IDiagnosticsCollector?>._)).MustNotHaveHappened();
		A.CallTo(() => reader.ReadAsync(A<Stream>._, A<string>._, A<IDiagnosticsCollector?>._)).MustNotHaveHappened();
	}

	private static OpenApiDocument SpecDocument() => new() { Info = new OpenApiInfo { Title = "Elasticsearch API", Version = "9.4" } };

	private static HttpResponseMessage IndexResponse(string body) =>
		new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

	private static HttpResponseMessage SpecResponse() =>
		new(HttpStatusCode.OK)
		{
			Content = new StringContent(
				/*lang=json,strict*/
				"""{"openapi":"3.1.0","info":{"title":"Elasticsearch API","version":"9.4"},"paths":{}}""",
				System.Text.Encoding.UTF8,
				"application/json"
			)
		};

	private sealed class ThrowingHandler : HttpMessageHandler
	{
		public int CallCount { get; private set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			CallCount++;
			throw new InvalidOperationException("No network calls expected when a local spec file is present.");
		}
	}

	/// <summary>Bypasses the channel/background-reader machinery so tests can assert on emitted messages synchronously.</summary>
	private sealed class CapturingDiagnosticsCollector() : DiagnosticsCollector([])
	{
		private readonly List<Diagnostic> _captured = [];

		public IEnumerable<string> ErrorMessages => _captured.Where(d => d.Severity == Severity.Error).Select(d => d.Message);

		public override void Write(Diagnostic diagnostic)
		{
			IncrementSeverityCount(diagnostic);
			_captured.Add(diagnostic);
		}

		public override DiagnosticsCollector StartAsync(Cancel ctx) => this;
		public override Task StopAsync(Cancel cancellationToken) => Task.CompletedTask;
	}
}
