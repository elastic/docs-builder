// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Text;
using AwesomeAssertions;
using Elastic.Documentation.Assembler;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Indexing.Exporters.Elasticsearch;
using Elastic.Transport;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The Elasticsearch exporter talks to the transport of its endpoint, so a world can answer for Elasticsearch in memory.</summary>
public class ElasticsearchExporterTransportTests
{
	private sealed class Recording : IRequestInvoker
	{
		private readonly InMemoryRequestInvoker _inner = new(
			Encoding.UTF8.GetBytes("""{"acknowledged":true}"""),
			200,
			null,
			"application/json",
			new Dictionary<string, IEnumerable<string>> { ["x-elastic-product"] = ["Elasticsearch"] }
		);

		public List<string> Requests { get; } = [];
		public ResponseFactory ResponseFactory => _inner.ResponseFactory;

		public TResponse Request<TResponse>(
			Endpoint endpoint,
			BoundConfiguration boundConfiguration,
			PostData? postData
		) where TResponse : TransportResponse, new()
		{
			lock (Requests)
				Requests.Add($"{endpoint.Method} {endpoint.Uri.PathAndQuery}");
			return _inner.Request<TResponse>(endpoint, boundConfiguration, postData);
		}

		public Task<TResponse> RequestAsync<TResponse>(
			Endpoint endpoint,
			BoundConfiguration boundConfiguration,
			PostData? postData,
			Cancel cancellationToken
		) where TResponse : TransportResponse, new()
		{
			lock (Requests)
				Requests.Add($"{endpoint.Method} {endpoint.Uri.PathAndQuery}");
			return _inner.RequestAsync<TResponse>(endpoint, boundConfiguration, postData, cancellationToken);
		}

		public void Dispose() { }
	}

	[Test]
	public async Task StartAsync_SendsItsRequestsToTheTransportOfTheEndpoint()
	{
		var fileSystem = new MockFileSystem();
		var content = FakeRepositories.Default;
		var configurationContext = InMemoryAssemblerSite.CreateConfigurationContext(fileSystem, content);
		var collector = new DiagnosticsCollector([]);
		var checkouts = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New("/checkouts"),
			output: fileSystem.DirectoryInfo.New("/output"),
			inner: fileSystem
		);
		var context = new AssembleContext(
			AssemblyLoader.Create(configurationContext.ConfigurationFileProvider),
			configurationContext,
			InMemoryAssemblerSite.Environment,
			collector,
			checkouts,
			"/checkouts",
			"/output"
		);
		var invoker = new Recording();
		context.Endpoints.Elasticsearch.Transport = new DistributedTransport(
			new TransportConfiguration(new SingleNodePool(new Uri("https://es.example.test:9200")), invoker)
		);
		using var exporter = new ElasticsearchMarkdownExporter(NullLoggerFactory.Instance, collector, context.Endpoints, context);

		await exporter.StartAsync(TestContext.Current!.Execution.CancellationToken);

		invoker
			.Requests
			.Should()
			.Contain([
				"PUT /_index_template/docs-assembler.lexical-prod-template",
				"PUT /_index_template/docs-assembler.semantic-prod-template"
			]);
		collector.Errors.Should().Be(0);
	}
}
