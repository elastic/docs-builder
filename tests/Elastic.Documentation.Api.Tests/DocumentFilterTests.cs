// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Search.Queries;
using Elastic.Transport;
using Elastic.Transport.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using SearchRequest = Elastic.Documentation.Search.Contract.SearchRequest;
using SortMode = Elastic.Documentation.Search.Contract.SortMode;

namespace Elastic.Documentation.Api.Tests;

public class DocumentFilterTests
{
	private const string UnscopedFilter =
		"""{"bool":{"must_not":[{"terms":{"path.keyword":["/docs","/docs/","/docs/404","/docs/404/"]}},{"term":{"hidden":{"value":true}}}]}}""";

	private static readonly ElasticsearchClient Client = new(new ElasticsearchClientSettings(new InMemoryRequestInvoker()));

	private static string Serialize(Clients.Elasticsearch.QueryDsl.Query query) =>
		Client.RequestResponseSerializer.SerializeToString(query);

	[Test]
	public void DocumentFilterFor_NoScope_ExcludesRootPlaceholdersAndHiddenDocuments() =>
		Serialize(SearchQueryBuilder.DocumentFilterFor(null)).Should().Be(UnscopedFilter);

	[Test]
	public void DocumentFilterFor_ApiPageWithoutTree_ScopesNothing() =>
		Serialize(SearchQueryBuilder.DocumentFilterFor(new ApiPageContext("elasticsearch", null))).Should().Be(UnscopedFilter);

	[Test]
	public void DocumentFilterFor_Scope_ShowsTheScopedTreeOfThatApiWithoutSitemapOnlyPagesAndDefaultRenderingsOfTheRest() =>
		Serialize(SearchQueryBuilder.DocumentFilterFor(new ApiPageContext("elasticsearch", "8")))
			.Should()
			.Be(
				"""{"bool":{"minimum_should_match":1,"must_not":{"terms":{"path.keyword":["/docs","/docs/","/docs/404","/docs/404/"]}},"should":[{"bool":{"must_not":[{"term":{"hidden":{"value":true}}},{"term":{"api.key":{"value":"elasticsearch"}}}]}},{"bool":{"filter":[{"term":{"api.key":{"value":"elasticsearch"}}},{"term":{"api.trees.tree":{"value":"8"}}}],"must_not":{"term":{"api.sitemap_only":{"value":true}}}}}]}}"""
			);

	[Test]
	public async Task SearchAsync_Relevance_FiltersTheFusedRetrieverNotItsChildren()
	{
		using var request = await CapturedRequest(s => s.SearchAsync(new SearchRequest { Query = "how do I run a knn search" }));

		request.RootElement.TryGetProperty("query", out _).Should().BeFalse("a retriever and a query cannot be combined");
		var linear = request.RootElement.GetProperty("retriever").GetProperty("linear");
		linear.GetProperty("filter").GetRawText().Should().Be(UnscopedFilter);
		linear
			.GetProperty("retrievers")
			.GetRawText()
			.Should()
			.NotContain("\"hidden\"", "a filter inside one child lets a hit through the others");
	}

	[Test]
	public async Task SearchAsync_WithProductAndSectionFilters_FiltersTheFusedRetrieverNotItsChildren()
	{
		using var request = await CapturedRequest(
			s => s.SearchAsync(new SearchRequest
			{
				Query = "how do I run a knn search",
				ProductFilter = ["kibana"],
				SectionFilter = ["reference"]
			})
		);

		var linear = request.RootElement.GetProperty("retriever").GetProperty("linear");
		var filter = linear.GetProperty("filter").GetRawText();
		filter.Should().Contain("\"related_products.id\":{\"value\":\"kibana\"}").And.Contain("\"section\":[\"reference\"]");
		linear.GetProperty("retrievers").GetRawText().Should().NotContain("related_products.id").And.NotContain("\"section\":[");
	}

	[Test]
	public async Task SearchAsync_WithARuleset_FiltersTheHitsAndTheFacetsAgainSoAPinCannotBypassTheRequestFilters()
	{
		var requests = await CapturedRequests(
			s => s.SearchAsync(new SearchRequest { Query = "data stream", TypeFilter = ["api"] }),
			config: new SearchQueryConfiguration { RulesetName = "docs-ruleset-assembler-dev" }
		);

		var body = requests.Single().RootElement;
		var linearFilter = body
			.GetProperty("retriever")
			.GetProperty("rule")
			.GetProperty("retriever")
			.GetProperty("linear")
			.GetProperty("filter");
		linearFilter.GetRawText().Should().Contain("\"content_type\":[\"api\"]");
		body.GetProperty("post_filter").GetProperty("bool").GetProperty("filter").GetRawText().Should().Be(linearFilter.GetRawText());

		var facets = body.GetProperty("aggregations").GetProperty("facets");
		facets.GetProperty("filter").GetRawText().Should().Be(body.GetProperty("post_filter").GetRawText());
		facets
			.GetProperty("aggregations")
			.EnumerateObject()
			.Select(a => a.Name)
			.Should()
			.BeEquivalentTo("type", "navigation_section", "product");
	}

	[Test]
	public async Task SearchAsync_WithoutARuleset_SendsNoPostFilter()
	{
		using var request = await CapturedRequest(s => s.SearchAsync(new SearchRequest { Query = "data stream", TypeFilter = ["api"] }));

		request.RootElement.TryGetProperty("post_filter", out _).Should().BeFalse();
		request
			.RootElement
			.GetProperty("aggregations")
			.TryGetProperty("type", out _)
			.Should()
			.BeTrue("the facets need no second filter without a pin");
	}

	[Test]
	public async Task SearchAsync_SemanticDisabled_KeepsTheLexicalQueryAndSendsNoRetriever()
	{
		var requests = await CapturedRequests(
			s => s.SearchAsync(new SearchRequest { Query = "how do I run a knn search" }),
			config: new SearchQueryConfiguration { SemanticEnabled = false }
		);

		var body = requests.Single().RootElement;
		body.TryGetProperty("retriever", out _).Should().BeFalse();
		body.GetProperty("query").GetRawText().Should().NotContain("\"semantic\"");
	}

	[Test]
	public async Task SearchAsync_SortedByDate_KeepsTheSummedQueryBecauseARetrieverCannotBeSorted()
	{
		using var query = await CapturedQuery(
			s => s.SearchAsync(new SearchRequest { Query = "how do I run a knn search", SortBy = SortMode.Recent })
		);

		var root = query.RootElement.GetProperty("bool");
		root.GetProperty("filter").GetRawText().Should().Be(UnscopedFilter);
		var branches = root.GetProperty("must").GetProperty("bool").GetProperty("should");
		branches.GetArrayLength().Should().Be(2);
		branches.GetRawText().Should().NotContain("\"hidden\"", "a filter inside one branch lets a hit through the other");
	}

	[Test]
	public async Task AutocompleteAsync_ApiLookupWithScope_FiltersTheWholeLookupOnce()
	{
		var page = new ApiPageContext("elasticsearch", "8");

		using var query = await CapturedQuery(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = "knn", TypeFilter = "api", ApiPage = page })
		);

		var filtered = query.RootElement.GetProperty("bool").GetProperty("must").GetProperty("bool");
		filtered.GetProperty("filter").GetRawText().Should().Be(Serialize(SearchQueryBuilder.DocumentFilterFor(page)));
		filtered.GetProperty("must").GetRawText().Should().NotContain("\"hidden\"");
	}

	[Test]
	[Arguments("api")]
	[Arguments(null)]
	public async Task AutocompleteAsync_ApiKey_LiftsThatApiOutsideTheFilter(string? typeFilter)
	{
		using var query = await CapturedQuery(
			s => s.AutocompleteAsync(new AutocompleteRequest
			{
				Query = "search",
				TypeFilter = typeFilter,
				ApiPage = new ApiPageContext("elasticsearch", null)
			})
		);

		var root = query.RootElement.GetProperty("bool");
		root
			.GetProperty("should")
			.GetRawText()
			.Should()
			.Be("""{"constant_score":{"boost":0.5,"filter":{"term":{"api.key":{"value":"elasticsearch"}}}}}""");
		root.GetProperty("must").GetProperty("bool").GetProperty("filter").GetRawText().Should().Be(UnscopedFilter);
	}

	[Test]
	public async Task AutocompleteAsync_NoApiKey_LiftsNothing()
	{
		using var query = await CapturedQuery(s => s.AutocompleteAsync(new AutocompleteRequest { Query = "search", TypeFilter = "api" }));

		var root = query.RootElement.GetProperty("bool");
		root.GetProperty("filter").GetRawText().Should().Be(UnscopedFilter);
		root.TryGetProperty("should", out _).Should().BeFalse();
	}

	[Test]
	public async Task AutocompleteAsync_DocsWideField_FiltersTheWholeQueryOnce()
	{
		using var query = await CapturedQuery(s => s.AutocompleteAsync(new AutocompleteRequest { Query = "track_total_hits" }));

		var root = query.RootElement.GetProperty("bool");
		root.GetProperty("filter").GetRawText().Should().Be(UnscopedFilter);
		root.GetProperty("must").GetRawText().Should().NotContain("\"hidden\"");
	}

	/// <summary>The <c>query</c> of the one request the service sends, over a client that answers with no hits.</summary>
	private static async Task<JsonDocument> CapturedQuery(Func<DefaultSearchService<DocumentationDocument>, Task> search)
	{
		using var request = await CapturedRequest(search);
		return JsonDocument.Parse(request.RootElement.GetProperty("query").GetRawText());
	}

	/// <summary>The body of the last request <paramref name="search"/> sends.</summary>
	internal static async Task<JsonDocument> CapturedRequest(Func<DefaultSearchService<DocumentationDocument>, Task> search) =>
		(await CapturedRequests(search))[^1];

	/// <summary>The bodies of every request <paramref name="search"/> sends, in order, against an index that answers with <paramref name="responseBody"/>.</summary>
	internal static async Task<IReadOnlyList<JsonDocument>> CapturedRequests(
		Func<DefaultSearchService<DocumentationDocument>, Task> search,
		string responseBody = """{"hits":{"hits":[]}}""",
		SearchQueryConfiguration? config = null,
		int statusCode = 200
	)
	{
		var bodies = new List<byte[]>();
		var settings = new ElasticsearchClientSettings(new InMemoryRequestInvoker(
			Encoding.UTF8.GetBytes(responseBody),
			statusCode,
			headers: new Dictionary<string, IEnumerable<string>> { ["x-elastic-product"] = ["Elasticsearch"] }
		)).DisableDirectStreaming().OnRequestCompleted(details => bodies.Add(details.RequestBodyInBytes ?? []));
		var service = new DefaultSearchService<DocumentationDocument>(
			new ElasticsearchClient(settings),
			"docs",
			config ?? new SearchQueryConfiguration(),
			NullLogger<DefaultSearchService<DocumentationDocument>>.Instance
		);

		await search(service);

		bodies.Should().NotBeEmpty();
		return bodies.Select(b => JsonDocument.Parse(b)).ToList();
	}
}
