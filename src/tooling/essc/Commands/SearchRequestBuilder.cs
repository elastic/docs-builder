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
	private readonly DefaultSearchService<DocumentationDocument> _search;
	private readonly NavigationSearchService _navigation;

	public SearchRequestBuilder(DocumentationEndpoints endpoints, SearchTuning tuning)
	{
		_accessor = new ElasticsearchClientAccessor(endpoints, tuning, _recorder);
		_recorder.Configuration = _accessor.Client.ElasticsearchClientSettings;
		_search = new DefaultSearchService<DocumentationDocument>(
			_accessor.Client,
			_accessor.SearchIndex,
			new SearchQueryConfiguration
			{
				SynonymBiDirectional = _accessor.SynonymBiDirectional,
				DiminishTerms = _accessor.DiminishTerms,
				RulesetName = _accessor.RulesetName,
				SemanticEnabled = true
			},
			NullLogger<DefaultSearchService<DocumentationDocument>>.Instance
		);
		_navigation = new NavigationSearchService(_search, _accessor, NullLogger<NavigationSearchService>.Instance);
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
	public async Task<BuiltSearchRequest> BuildAsync(string path, string query, int size, bool includeText, Cancel ct = default)
	{
		var before = _recorder.Requests.Count;
		Task searching = path switch
		{
			Full => _search.SearchAsync(new SearchRequest { Query = query, PageNumber = 1, PageSize = size }, ct),
			Navigation =>
				_navigation.NavigationSearchAsync(new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = size }, ct),
			Api =>
				_navigation.NavigationSearchAsync(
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

	/// <summary>A query of three plain words that no analyzer or builder changes: it stands in for the query text in a template.</summary>
	/// <summary>The page size the stand-in request is built for. The rank window follows it, so it is a real size, and only the request's own <c>size</c> becomes a placeholder.</summary>
	private const int TemplateSize = 10;

	private const string TemplateQuery = "judyquerysentinel secondsentinelword thirdsentinelword";

	/// <summary>
	/// The request of <paramref name="path"/> as a judy Query DSL template: the request built for a stand-in query, with the query text
	/// replaced by <c>{{query}}</c> and the page size by <c>{{size}}</c>. It has the shape the product gives a query of three words, so a
	/// template tunes that shape only, and holds the first request of the path, never its retries. The api path cannot be a template.
	/// </summary>
	public async Task<JsonNode> BuildTemplateAsync(string path, Cancel ct = default)
	{
		var built = await BuildAsync(path, TemplateQuery, TemplateSize, includeText: false, ct);
		var text = built.Dsl.ToJsonString();
		if (!text.Contains(TemplateQuery, StringComparison.Ordinal))
			throw new InvalidOperationException(
				$"The {path} request does not carry the query text unchanged, so it cannot be made a template."
			);
		var filled = text.Replace(TemplateQuery, "{{query}}", StringComparison.Ordinal);
		// A path that splits or rewrites the query (the api path matches its words one by one) leaves pieces of the stand-in behind.
		if (filled.Contains("sentinel", StringComparison.Ordinal))
			throw new InvalidOperationException(
				$"The {path} request rewrites the query text, so it cannot be made a template. Use the full or navigation path."
			);
		var template = JsonNode.Parse(filled)!.AsObject();
		template["size"] = "{{size}}";
		return template;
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
