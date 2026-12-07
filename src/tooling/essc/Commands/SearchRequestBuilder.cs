// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json.Nodes;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Search.Queries;
using Elastic.Documentation.ServiceDefaults;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.SiteSearch.Cli.Commands;

/// <summary>The request the documentation site's search sends for a query, on one of its three paths.</summary>
internal sealed record BuiltSearchRequest(string Index, JsonNode Dsl, IReadOnlyList<JsonNode> Retries);

/// <summary>
/// Builds the Elasticsearch request of the documentation search by running the real search services against a <see cref="SearchRequestRecorder"/>,
/// so the request is whatever the product sends and cannot drift from it.
/// </summary>
internal sealed class SearchRequestBuilder : IDisposable
{
	public const string Full = "full";
	public const string Navigation = "navigation";
	public const string Api = "api";

	/// <summary>The fields a judge reads to decide whether a page answers a query, beyond the ones the search already returns.</summary>
	private static readonly string[] TextFields = ["description", "body"];

	private readonly SearchRequestRecorder _recorder = new();
	private readonly ElasticsearchClientAccessor _accessor;
	private readonly Dictionary<(SearchWeights Search, ApiWeights Api, NavigationWeights Navigation), (DefaultSearchService<DocumentationDocument> Search, NavigationSearchService Navigation)> _services = [];

	public SearchRequestBuilder(DocumentationEndpoints endpoints, SearchTuning tuning)
	{
		_accessor = new ElasticsearchClientAccessor(endpoints, tuning, _recorder);
		_recorder.Configuration = _accessor.Client.ElasticsearchClientSettings;
	}

	/// <summary>The services that build a request with these weights. One set per distinct weights, made when first asked for.</summary>
	private (DefaultSearchService<DocumentationDocument> Search, NavigationSearchService Navigation) ServicesFor(
		SearchWeights weights,
		ApiWeights api,
		NavigationWeights navigation
	)
	{
		var key = (weights, api, navigation);
		if (_services.TryGetValue(key, out var existing))
			return existing;
		var search = new DefaultSearchService<DocumentationDocument>(
			_accessor.Client,
			_accessor.SearchIndex,
			new SearchQueryConfiguration
			{
				SynonymBiDirectional = _accessor.SynonymBiDirectional,
				DiminishTerms = _accessor.DiminishTerms,
				RulesetName = _accessor.RulesetName,
				SemanticEnabled = true,
				Weights = weights,
				Api = api,
				Navigation = navigation
			},
			NullLogger<DefaultSearchService<DocumentationDocument>>.Instance
		);
		return _services[key] = (search, new NavigationSearchService(search, _accessor, NullLogger<NavigationSearchService>.Instance));
	}

	/// <summary>Creates a builder from the configured documentation cluster (user-secrets or <c>DOCUMENTATION_ELASTIC_*</c>) and the embedded search tuning.</summary>
	public static SearchRequestBuilder FromEnvironment()
	{
		var endpoints = ElasticsearchEndpointFactory.Create(buildType: "assembler");
		using var configProvider = new ConfigurationFileProvider(
			NullLoggerFactory.Instance,
			new ConfigurationFileSystem(),
			configurationSource: ConfigurationSource.Embedded
		);
		return new SearchRequestBuilder(endpoints, SearchTuningLoader.Load(configProvider));
	}

	/// <summary>
	/// The requests the path sends for <paramref name="query"/>: the first, and the ones it sends after it when a page comes back empty (a
	/// fallback, a typo retry).
	/// </summary>
	/// <param name="path"><c>full</c>, <c>navigation</c> or <c>api</c>.</param>
	/// <param name="query">What the person typed.</param>
	/// <param name="size">How many results the page holds.</param>
	/// <param name="includeText">Also return each page's description and body, for a judge.</param>
	/// <param name="weights">Weights of the hybrid search to try instead of the product's. The <c>full</c> path reads them, and so does <c>navigation</c> for a query that reads as a sentence, which it fuses the same way. The <c>api</c> path never does.</param>
	/// <param name="api">Weights of the API lookup to try instead of the product's. The <c>api</c> path reads them, and so does <c>navigation</c> for a query that names an API field or is typed on an API page.</param>
	/// <param name="navigation">Boosts of the lexical query to try instead of the product's. The <c>navigation</c> path reads them.</param>
	public async Task<BuiltSearchRequest> BuildAsync(
		string path,
		string query,
		int size,
		bool includeText,
		SearchWeights? weights = null,
		ApiWeights? api = null,
		NavigationWeights? navigation = null,
		Cancel ct = default
	)
	{
		var (searchService, navigationService) = ServicesFor(
			weights ?? SearchWeights.Default,
			api ?? ApiWeights.Default,
			navigation ?? NavigationWeights.Default
		);
		var before = _recorder.Requests.Count;
		Task searching = path switch
		{
			Full => searchService.SearchAsync(new SearchRequest { Query = query, PageNumber = 1, PageSize = size }, ct),
			Navigation =>
				navigationService.NavigationSearchAsync(new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = size }, ct),
			Api =>
				navigationService.NavigationSearchAsync(
					new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = size, TypeFilter = "api" },
					ct
				),
			_ => throw new ArgumentOutOfRangeException(nameof(path), path, "A search path is full, navigation or api.")
		};
		await searching;

		// The recorder answers every request with no hits, so a path that retries on an empty page (a fallback, a typo retry) sends them all.
		var searches = _recorder
			.Requests
			.Skip(before)
			.Where(r => r.Body is not null && r.PathAndQuery.Contains("_search", StringComparison.Ordinal))
			.Select(r => r.Body!.DeepClone())
			.ToList();
		if (searches.Count == 0)
			throw new InvalidOperationException($"The {path} search sent no _search request for '{query}'.");
		if (includeText)
		{
			foreach (var search in searches)
				AddTextFields(search);
		}

		return new BuiltSearchRequest(_accessor.SearchIndex, searches[0], searches[1..]);
	}

	/// <summary>Adds the text fields to the request's <c>_source</c>, whichever of its three forms it has.</summary>
	internal static void AddTextFields(JsonNode dsl)
	{
		if (dsl is not JsonObject root)
			return;
		// A request without _source, or with `_source: true`, already returns every field.
		switch (root["_source"])
		{
			case JsonArray fields:
				AddMissing(fields);
				break;
			case JsonObject source when source["includes"] is JsonArray includes:
				AddMissing(includes);
				break;
		}

		static void AddMissing(JsonArray fields)
		{
			foreach (var field in TextFields)
			{
				if (!fields.Any(f => f?.GetValue<string>() == field))
					fields.Add((JsonNode?)JsonValue.Create(field));
			}
		}
	}

	public void Dispose() => _accessor.Dispose();
}
