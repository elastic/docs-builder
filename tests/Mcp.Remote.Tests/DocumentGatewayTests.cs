// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text;
using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Search;
using Elastic.Documentation.Mcp.Remote.Gateways;
using Elastic.Documentation.Search.Common;
using Microsoft.Extensions.Logging.Abstractions;
using Nullean.Snapshots;

namespace Mcp.Remote.Tests;

public class DocumentGatewayTests
{
	// The indexed endpoint keys are lowercased, slash-stripped search variants; the response must not expose them.
	private const string ApiHit =
		"""
		{
		  "took": 1,
		  "timed_out": false,
		  "hits": {
		    "total": { "value": 1, "relation": "eq" },
		    "hits": [
		      {
		        "_index": "test-index",
		        "_id": "/docs/api/logstash/operation/operation-nodestats",
		        "_source": {
		          "path": "/docs/api/logstash/operation/operation-nodestats",
		          "title": "Get node statistics",
		          "search_title": "Get node statistics",
		          "content_type": "api",
		          "section": "api",
		          "api": {
		            "key": "logstash",
		            "method": "GET",
		            "path": "/_node/stats",
		            "operation_id": "nodestats",
		            "deprecated": false,
		            "endpoints": ["_node/stats", "node/stats"],
		            "routes": [ { "path": "/_node/stats", "methods": ["GET"] } ]
		          }
		        }
		      }
		    ]
		  }
		}
		""";

	private const string ApiLandingHit =
		"""
		{
		  "took": 1,
		  "timed_out": false,
		  "hits": {
		    "total": { "value": 1, "relation": "eq" },
		    "hits": [
		      {
		        "_index": "test-index",
		        "_id": "/docs/api/logstash",
		        "_source": {
		          "path": "/docs/api/logstash",
		          "title": "Logstash API",
		          "search_title": "Logstash API",
		          "content_type": "api",
		          "section": "api",
		          "api": {
		            "key": "logstash",
		            "landing": true,
		            "method": "",
		            "path": "",
		            "operation_id": "",
		            "endpoints": [],
		            "routes": []
		          }
		        }
		      }
		    ]
		  }
		}
		""";

	// The issue's example page: stack "preview 9.3-9.4, ga 9.5+" and serverless "ga", as the indexer writes them.
	private const string AppliesToHit =
		"""
		{
		  "took": 1,
		  "timed_out": false,
		  "hits": {
		    "total": { "value": 1, "relation": "eq" },
		    "hits": [
		      {
		        "_index": "test-index",
		        "_id": "/docs/reference/query-languages/esql/esql-unmapped-fields",
		        "_source": {
		          "path": "/docs/reference/query-languages/esql/esql-unmapped-fields",
		          "title": "Unmapped fields",
		          "search_title": "Unmapped fields",
		          "content_type": "docs",
		          "applies_to": [
		            { "type": "stack", "sub_type": "stack", "lifecycle": "ga", "version": "9.5+" },
		            { "type": "stack", "sub_type": "stack", "lifecycle": "preview", "version": "9.3-9.4" },
		            { "type": "serverless", "sub_type": "elasticsearch", "lifecycle": "ga", "version": "all" },
		            { "type": "serverless", "sub_type": "observability", "lifecycle": "ga", "version": "all" },
		            { "type": "serverless", "sub_type": "security", "lifecycle": "ga", "version": "all" },
		            { "type": "serverless", "sub_type": "vectordb", "lifecycle": "ga", "version": "all" }
		          ]
		        }
		      }
		    ]
		  }
		}
		""";

	private const string NarrativeHit =
		"""
		{
		  "took": 1,
		  "timed_out": false,
		  "hits": {
		    "total": { "value": 1, "relation": "eq" },
		    "hits": [
		      {
		        "_index": "test-index",
		        "_id": "/docs/some-page",
		        "_source": { "path": "/docs/some-page", "title": "Some Page", "search_title": "Some Page", "section": "reference" }
		      }
		    ]
		  }
		}
		""";

	[Test]
	public async Task GetByUrl_ApiDocument_ReturnsApiTypeAndVerbatimRoutes()
	{
		using var stub = ElasticsearchStub.Start(ApiHit);
		var gateway = new DocumentGateway(stub.Accessor, EmbeddedVersions.Catalog, NullLogger<DocumentGateway>.Instance);

		var result = await gateway.GetByUrlAsync(
			"/docs/api/logstash/operation/operation-nodestats",
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().NotBeNull();
		result.Type.Should().Be("api");
		result.Api.Should().NotBeNull();
		result.Api.Method.Should().Be("GET");
		result.Api.Path.Should().Be("/_node/stats");
		result.Api.OperationId.Should().Be("nodestats");
		result.Api.Endpoints.Should().Equal("GET /_node/stats");
	}

	[Test]
	public async Task GetByUrl_ApiLandingPage_ReturnsApiTypeAndNoOperation()
	{
		using var stub = ElasticsearchStub.Start(ApiLandingHit);
		var gateway = new DocumentGateway(stub.Accessor, EmbeddedVersions.Catalog, NullLogger<DocumentGateway>.Instance);

		var result = await gateway.GetByUrlAsync("/docs/api/logstash", TestContext.Current!.Execution.CancellationToken);

		result.Should().NotBeNull();
		result.Type.Should().Be("api");
		result.Api.Should().BeNull();
	}

	[Test]
	public async Task GetByUrl_RequestsContentTypeAndApiFromSource()
	{
		using var stub = ElasticsearchStub.Start(ApiHit);
		var gateway = new DocumentGateway(stub.Accessor, EmbeddedVersions.Catalog, NullLogger<DocumentGateway>.Instance);

		_ = await gateway.GetByUrlAsync(
			"/docs/api/logstash/operation/operation-nodestats",
			TestContext.Current!.Execution.CancellationToken
		);

		stub.LastRequestBody.Should().Contain("\"content_type\"").And.Contain("\"api\"");
	}

	[Test]
	public async Task GetByUrl_NarrativeDocument_ReturnsDocsTypeAndNoApi()
	{
		using var stub = ElasticsearchStub.Start(NarrativeHit);
		var gateway = new DocumentGateway(stub.Accessor, EmbeddedVersions.Catalog, NullLogger<DocumentGateway>.Instance);

		var result = await gateway.GetByUrlAsync("/docs/some-page", TestContext.Current!.Execution.CancellationToken);

		result.Should().NotBeNull();
		result.Type.Should().Be("docs");
		result.Api.Should().BeNull();
	}

	[Test]
	public async Task GetByUrl_PageWithAppliesTo_ReturnsReadableApplicability()
	{
		using var stub = ElasticsearchStub.Start(AppliesToHit);
		var gateway = new DocumentGateway(stub.Accessor, EmbeddedVersions.Catalog, NullLogger<DocumentGateway>.Instance);

		var result = await gateway.GetByUrlAsync(
			"/docs/reference/query-languages/esql/esql-unmapped-fields",
			TestContext.Current!.Execution.CancellationToken
		);

		stub.LastRequestBody.Should().Contain("\"applies_to\"");
		result.Should().NotBeNull();
		result
			.AppliesTo
			.Should()
			.MatchInlineSnapshot(
				"Elastic Cloud Serverless: Generally available, Elastic Stack: Generally available since 9.5, Elastic Stack: Preview from 9.3 to 9.4"
			);
	}

	[Test]
	public async Task GetByUrl_PageWithoutAppliesTo_HasNoApplicability()
	{
		using var stub = ElasticsearchStub.Start(NarrativeHit);
		var gateway = new DocumentGateway(stub.Accessor, EmbeddedVersions.Catalog, NullLogger<DocumentGateway>.Instance);

		var result = await gateway.GetByUrlAsync("/docs/some-page", TestContext.Current!.Execution.CancellationToken);

		result.Should().NotBeNull();
		result.AppliesTo.Should().BeNull();
	}
}
