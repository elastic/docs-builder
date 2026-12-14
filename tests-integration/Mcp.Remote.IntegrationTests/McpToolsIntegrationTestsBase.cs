// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Mcp.Remote.Gateways;
using Elastic.Documentation.Mcp.Remote.Tools;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.ApiReference;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Search.Queries;
using Elastic.Documentation.ServiceDefaults;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mcp.Remote.IntegrationTests;

/// <summary>
/// Base class for MCP Lambda integration tests providing shared configuration and factory methods.
/// </summary>
public abstract class McpToolsIntegrationTestsBase
{
	protected void LogDiagnostics(ElasticsearchClientAccessor? clientAccessor)
	{
		if (clientAccessor is null)
			return;

		TestContext.Current?.Output.WriteLine($"Endpoint: {clientAccessor.Endpoint.Uri}");
		TestContext.Current?.Output.WriteLine($"SearchIndex: {clientAccessor.SearchIndex}");
		TestContext.Current?.Output.WriteLine($"RulesetName: {clientAccessor.RulesetName ?? "(none)"}");
	}

	protected async Task LogIndexCount(ElasticsearchClientAccessor clientAccessor, CancellationToken ctx)
	{
		var countResponse = await clientAccessor.Client.CountAsync(c => c.Indices(clientAccessor.SearchIndex), ctx);
		TestContext.Current?.Output.WriteLine(
			countResponse.IsValidResponse
				? $"Index document count: {countResponse.Count}"
				: $"Index count ERROR: {countResponse.ElasticsearchServerError?.Error?.Reason}"
		);
	}

	/// <summary>
	/// Creates SearchTools with all required dependencies.
	/// </summary>
	protected (SearchTools Tools, ElasticsearchClientAccessor? ClientAccessor) CreateSearchTools()
	{
		var clientAccessor = CreateElasticsearchClientAccessor();

		var productsConfig = CreateProductsConfiguration();
		var fullSearchGateway = BuildFullSearchAdapter(clientAccessor, productsConfig);

		var searchTools = new SearchTools(fullSearchGateway, Versions, NullLogger<SearchTools>.Instance);
		return (searchTools, clientAccessor);
	}

	/// <summary>
	/// Creates DocumentTools with all required dependencies.
	/// </summary>
	protected (DocumentTools Tools, ElasticsearchClientAccessor? ClientAccessor) CreateDocumentTools()
	{
		var clientAccessor = CreateElasticsearchClientAccessor();

		var documentGateway = new DocumentGateway(clientAccessor, Versions, NullLogger<DocumentGateway>.Instance);
		var documentTools = new DocumentTools(documentGateway, NullLogger<DocumentTools>.Instance);
		return (documentTools, clientAccessor);
	}

	protected (ApiTools Tools, ElasticsearchClientAccessor ClientAccessor) CreateApiTools()
	{
		var clientAccessor = CreateElasticsearchClientAccessor();
		var apiGateway = new ApiGateway(clientAccessor, NullLogger<ApiGateway>.Instance);
		return (new ApiTools(new ApiReferenceService(apiGateway), NullLogger<ApiTools>.Instance), clientAccessor);
	}

	/// <summary>
	/// Creates CoherenceTools with all required dependencies.
	/// </summary>
	protected (CoherenceTools Tools, ElasticsearchClientAccessor? ClientAccessor) CreateCoherenceTools()
	{
		var clientAccessor = CreateElasticsearchClientAccessor();

		var productsConfig = CreateProductsConfiguration();
		var fullSearchGateway = BuildFullSearchAdapter(clientAccessor, productsConfig);
		var coherenceTools = new CoherenceTools(fullSearchGateway, NullLogger<CoherenceTools>.Instance);
		return (coherenceTools, clientAccessor);
	}

	private static FullSearchService BuildFullSearchAdapter(ElasticsearchClientAccessor clientAccessor, ProductCatalog productsConfig)
	{
		var queryConfig = new SearchQueryConfiguration
		{
			SynonymBiDirectional = clientAccessor.SynonymBiDirectional,
			DiminishTerms = clientAccessor.DiminishTerms,
			RulesetName = clientAccessor.RulesetName,
			SemanticEnabled = true
		};
		var inner = new DefaultSearchService<DocumentationDocument>(
			clientAccessor.Client,
			clientAccessor.SearchIndex,
			queryConfig,
			NullLogger<DefaultSearchService<DocumentationDocument>>.Instance,
			productsConfig
		);
		return new FullSearchService(inner, productsConfig, NullLogger<FullSearchService>.Instance);
	}

	/// <summary>
	/// Creates an ElasticsearchClientAccessor using configuration from user secrets and environment variables.
	/// </summary>
	private static ElasticsearchClientAccessor CreateElasticsearchClientAccessor()
	{
		var endpoints = ElasticsearchEndpointFactory.Create(buildType: "assembler");

		var searchConfig = new SearchTuning { Synonyms = [], Rules = [], DiminishTerms = ["plugin", "client", "integration", "glossary"] };

		return new ElasticsearchClientAccessor(endpoints, searchConfig);
	}

	private static VersioningSystemCatalog Versions { get; } = LoadEmbeddedVersions();

	private static VersioningSystemCatalog LoadEmbeddedVersions()
	{
		using var provider = new ConfigurationFileProvider(
			NullLoggerFactory.Instance,
			new ConfigurationFileSystem(),
			configurationSource: ConfigurationSource.Embedded
		);
		return CatalogLoader.Load(provider).OrThrow().VersioningSystems;
	}

	/// <summary>
	/// Creates a minimal ProductCatalog for testing.
	/// </summary>
	private static ProductCatalog CreateProductsConfiguration()
	{
		var products = new Dictionary<string, Product>
		{
			["elasticsearch"] = new() { Id = "elasticsearch", DisplayName = "Elasticsearch" },
			["kibana"] = new() { Id = "kibana", DisplayName = "Kibana" },
			["logstash"] = new() { Id = "logstash", DisplayName = "Logstash" },
			["beats"] = new() { Id = "beats", DisplayName = "Beats" },
			["cloud"] = new() { Id = "cloud", DisplayName = "Elastic Cloud" },
			["fleet"] = new() { Id = "fleet", DisplayName = "Fleet" },
			["apm"] = new() { Id = "apm", DisplayName = "APM" }
		};

		var productDisplayNames = products.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.DisplayName);

		return new ProductCatalog { Products = products.ToFrozenDictionary() };
	}
}
