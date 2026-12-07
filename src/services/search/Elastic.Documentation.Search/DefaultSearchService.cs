// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Search.Highlighting;
using Elastic.Documentation.Search.Queries;
using Microsoft.Extensions.Logging;
using Contract = Elastic.Documentation.Search.Contract;
using SearchRequest = Elastic.Documentation.Search.Contract.SearchRequest;
using SortMode = Elastic.Documentation.Search.Contract.SortMode;

namespace Elastic.Documentation.Search;

/// <summary>
/// Default Elasticsearch-backed implementation of <see cref="ISearchService{TDocument}"/>.
/// Both methods share the lexical query builder; <see cref="SearchAsync"/> additionally adds the
/// hybrid lex+semantic path, filters, aggregations and sorting, while
/// <see cref="AutocompleteAsync"/> stays lexical with a post-filter and a lean <c>_source</c>, and takes the hybrid path only for
/// a query that <see cref="QueryShape.ReadsAsASentence"/>.
/// </summary>
public partial class DefaultSearchService<TDocument>(
	ElasticsearchClient client,
	string indexAlias,
	SearchQueryConfiguration searchConfig,
	ILogger<DefaultSearchService<TDocument>> logger,
	IProductNameLookup? productNameLookup = null
) : ISearchService<TDocument> where TDocument : SearchDocumentBase
{
	private const string ApiContentType = "api";
	private const string PreTag = "<mark>";
	private const string PostTag = "</mark>";
	private const string FilteredFacets = "facets";

	internal static readonly string[] AutocompleteSourceIncludes =
	[
		"content_type",
		"title",
		"search_title",
		"path",
		"description",
		"parents",
		"headings",
		// picks a landing row's icon
		"product",
		// every required member of ApiOperationMetadata, or the hit fails to deserialize; properties arrive as inner hits
		"api.endpoints",
		"api.method",
		"api.path",
		"api.operation_id",
		"api.routes",
		// the navigation search points a hit into the reader's version tree
		"api.key",
		"api.trees",
		// optional, so the required-member test cannot catch its absence; without it every hit reads as current
		"api.deprecated",
		// optional too; without it a landing page reads as an operation and loses its row
		"api.landing",
		// optional too; without it a group, type or topic page reads as an operation
		"api.page"
	];

	private static readonly string[] SearchSourceIncludes =
	[
		"content_type",
		"title",
		"search_title",
		"path",
		"description",
		"parents",
		"headings",
		"section",
		"ai_short_summary",
		"ai_rag_optimized_summary",
		"last_updated",
		"product",
		"related_products"
	];

	private static readonly Regex SemanticKeywordsRegex = BuildSemanticKeywordsRegex();
	private static readonly Regex ExcludeFromHighlightRegex = BuildExcludeFromHighlightRegex();

	[GeneratedRegex(@"^(how|why|what|when|where|can|should|is it|do i|does|will|would|could)", RegexOptions.IgnoreCase
		| RegexOptions.Compiled, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex BuildSemanticKeywordsRegex();

	[GeneratedRegex(@"^(how|why|what|when|where|can|should|is|it|do|i|does|will|would|could)$", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex BuildExcludeFromHighlightRegex();

	private static readonly HighlightOptions FullPageHighlightOptions = new()
	{
		WholeWordOnly = true,
		MinTokenLength = 2,
		ExcludePattern = ExcludeFromHighlightRegex
	};

	/// <summary>Underlying client — exposed for diagnostic extensions (Explain etc.).</summary>
	public ElasticsearchClient Client => client;

	/// <summary>The read target (index name or alias) this service queries.</summary>
	public string IndexAlias => indexAlias;

	/// <summary>The active search configuration (synonyms, rules, diminish terms).</summary>
	public SearchQueryConfiguration Configuration => searchConfig;

	/// <summary>Health check — pings the underlying cluster.</summary>
	public async Task<bool> CanConnectAsync(CancellationToken ct = default)
	{
		try
		{
			var response = await client.PingAsync(ct);
			return response.IsValidResponse;
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Elasticsearch ping failed");
			return false;
		}
	}

	public async Task<AutocompleteResponse<TDocument>> AutocompleteAsync(AutocompleteRequest request, CancellationToken ct = default)
	{
		Query? postFilter = null;
		if (!string.IsNullOrWhiteSpace(request.TypeFilter))
			postFilter = new TermQuery { Field = QueryFieldNames.ContentType, Value = request.TypeFilter };

		var apiLookup = request.TypeFilter == ApiContentType;
		// A question or a sentence is not a title being typed, so the fused search ranks it better than the typeahead does.
		// A search from an API page keeps the typeahead, which is the query that lifts that API. So does a query that names an API
		// field, which only the typeahead matches and lists.
		var fuse = searchConfig.SemanticEnabled
			&& !apiLookup
			&& request.ApiPage is null
			&& QueryShape.ReadsAsASentence(request.Query)
			&& SearchQueryBuilder.BuildApiPropertyQuery(request.Query, request.TypeFilter) is null;
		var from = Math.Max(request.PageNumber - 1, 0) * request.PageSize;
		// The fused children rank a limited window each, so the type filters them too: a page of another type would take a place
		// in the window and then be dropped from the hits.
		List<Query> fusedFilters = [SearchQueryBuilder.DocumentFilterFor(null)];
		if (postFilter is not null)
			fusedFilters.Add(postFilter);

		Query BuildQuery(bool allowTypos) =>
			SearchQueryBuilder.LiftApi(
				SearchQueryBuilder.FilterDocuments(
					apiLookup ? ApiLookupQueryBuilder.Build(request.Query) : BuildDocsWideAutocompleteQuery(request, allowTypos),
					request.ApiPage
				),
				request.ApiPage?.Key
			);

		Task<Elastic.Clients.Elasticsearch.SearchResponse<TDocument>> SendAsync(Query? query) =>
			client.SearchAsync<TDocument>(
				s =>
				{
					_ = s.Indices(indexAlias).From(from).Size(request.PageSize);
					_ = query is not null
						? s.Query(query)
						: s.Retriever(HybridSearchQueryBuilder.Build(request.Query, fusedFilters, searchConfig, from + request.PageSize));
					_ = s
						.Aggregations(agg => agg.Add("type", a => a.Terms(t => t.Field(QueryFieldNames.ContentType))))
						.Source(sf => sf.Filter(f => f.Includes(AutocompleteSourceIncludes)))
						.Highlight(
							h => h.Encoder(Elastic.Clients.Elasticsearch.Core.Search.HighlighterEncoder.Html).Fields(
								f => f.Add(
									QueryFieldNames.Title,
									hf => hf
										.FragmentSize(150)
										.NumberOfFragments(3)
										.NoMatchSize(150)
										.HighlightQuery(
											q => q.Match(
												m => m.Field(QueryFieldNames.Title).Query(request.Query).Analyzer("highlight_analyzer")
											)
										)
										.PreTags(PreTag)
										.PostTags(PostTag)
								).Add(
									QueryFieldNames.Body,
									hf => hf.FragmentSize(150).NumberOfFragments(3).NoMatchSize(150).PreTags(PreTag).PostTags(PostTag)
								)
							)
						);

					// A pinned rule adds its pages after the fused children were filtered, so the fused search filters its hits again.
					if (query is null)
						_ = s.PostFilter(new BoolQuery { Filter = fusedFilters });
					else if (postFilter is not null)
						_ = s.PostFilter(postFilter);
					// The result processor reads each word's winning role from the named query scores.
					if (apiLookup)
						_ = s.IncludeNamedQueriesScore(true);
				},
				ct
			);

		var response = await SendAsync(fuse ? null : BuildQuery(allowTypos: false));
		// The fused search needs the inference endpoint. Without it the search box still answers from the typeahead.
		if (fuse && !response.IsValidResponse)
		{
			LogInvalidResponse(response.ElasticsearchServerError?.Error?.Reason ?? "Unknown");
			response = await SendAsync(BuildQuery(allowTypos: false));
		}
		// A typo leaves the strict query with nothing, so only then does a word within one edit count. A search that finds something
		// never takes this branch, which keeps a word still being typed from matching as if it were complete.
		if (response.IsValidResponse && response.Total == 0 && !apiLookup && SearchQueryBuilder.HasWordLongEnoughForATypo(request.Query))
			response = await SendAsync(BuildQuery(allowTypos: true));

		if (!response.IsValidResponse)
			LogInvalidResponse(response.ElasticsearchServerError?.Error?.Reason ?? "Unknown");

		var options = new HighlightOptions
		{
			ApiLookup = apiLookup,
			ListChildren = apiLookup && ApiLookupQueryBuilder.ExpandsChildren(request.Query)
		};
		var results = response
			.Hits
			.Select(hit => SearchResultProcessor.ProcessHit(hit, request.Query, searchConfig.SynonymBiDirectional, options))
			.ToList();

		var typeAgg = SearchResultProcessor.ExtractTermsAggregation<TDocument>(response, "type");

		LogAutocompleteResults(request.PageSize, request.PageNumber, request.Query, results.Select(r => r.Document.Path).ToArray());

		// NOTE: ElasticsearchTookMs and IsValidResponse are available on the in-repo contract — restore in a follow-up.
		return new AutocompleteResponse<TDocument>
		{
			Results = results,
			TotalResults = response.Total,
			PageNumber = request.PageNumber,
			PageSize = request.PageSize,
			Aggregations = new AutocompleteAggregations { Type = typeAgg }
		};
	}

	private Query BuildDocsWideAutocompleteQuery(AutocompleteRequest request, bool allowTypos)
	{
		var lexicalQuery = SearchQueryBuilder.BuildLexicalQuery(request.Query, searchConfig, allowTypos);
		return SearchQueryBuilder.ApplyApiPropertyQuery(lexicalQuery, request.Query, request.TypeFilter);
	}

	// NOTE: probe-mode SearchAsync branch (request.Components bitmask path) uses SearchQueryComponents,
	// now available from the in-repo contract — restore in a follow-up.

	public async Task<Contract.SearchResponse<TDocument>> SearchAsync(SearchRequest request, CancellationToken ct = default)
	{
		// A retriever cannot be sorted, so only a relevance-ordered search fuses its children; the others keep the summed query.
		var useHybrid = searchConfig.SemanticEnabled && request.SortBy == SortMode.Relevance;
		var isSemantic = useHybrid || (searchConfig.SemanticEnabled && IsSemanticQuery(request.Query));
		var from = Math.Max(request.PageNumber - 1, 0) * request.PageSize;

		var pinFilter = useHybrid && searchConfig.RulesetName is not null ? new BoolQuery { Filter = BuildFilters(request) } : null;

		var response2 = await client.SearchAsync<TDocument>(
			s =>
			{
				_ = s.Indices(indexAlias).From(from).Size(request.PageSize);
				_ = useHybrid
					? s.Retriever(
						HybridSearchQueryBuilder.Build(request.Query, BuildFilters(request), searchConfig, from + request.PageSize)
					)
					: s.Query(ApplyFilters(BuildSummedQuery(request.Query, isSemantic), request));
				// A pinned rule adds its pages after the filtered children ran, and a filter on the rule retriever does not reach
				// them. Filtering the hits and the facets again keeps a pin out of a search whose type, section or product it does not match.
				if (pinFilter is not null)
					_ = s.PostFilter(pinFilter);
				_ = s.Aggregations(
					agg => _ = pinFilter is null
						? AddFacets(agg)
						: agg.Add(FilteredFacets, a => a.Filter(pinFilter).Aggregations(sub => AddFacets(sub)))
				).Source(sf => sf.Filter(f => f.Includes(SearchSourceIncludes)));

				if (request.IncludeHighlighting)
				{
					_ = s.Highlight(
						h => h.Encoder(Elastic.Clients.Elasticsearch.Core.Search.HighlighterEncoder.Html).Fields(
							f => f.Add(
								QueryFieldNames.Title,
								hf => hf
									.FragmentSize(150)
									.NumberOfFragments(3)
									.NoMatchSize(150)
									.HighlightQuery(
										q => q.Match(
											m => m.Field(QueryFieldNames.Title).Query(request.Query).Analyzer("highlight_analyzer")
										)
									)
									.PreTags(PreTag)
									.PostTags(PostTag)
							).Add(
								QueryFieldNames.Body,
								hf => hf.FragmentSize(150).NumberOfFragments(3).NoMatchSize(150).PreTags(PreTag).PostTags(PostTag)
							)
						)
					);
				}

				ApplySorting(s, request.SortBy);
			},
			ct
		);

		if (!response2.IsValidResponse)
			LogInvalidResponse(response2.ElasticsearchServerError?.Error?.Reason ?? "Unknown");

		var highlightOptions = request.IncludeHighlighting ? FullPageHighlightOptions : null;
		var results2 = response2
			.Hits
			.Select(
				hit => SearchResultProcessor.ProcessHit(
					hit,
					request.IncludeHighlighting ? request.Query : string.Empty,
					searchConfig.SynonymBiDirectional,
					highlightOptions
				)
			)
			.ToList();

		var facets = pinFilter is null ? response2.Aggregations : response2.Aggregations?.GetFilter(FilteredFacets)?.Aggregations;
		var aggregations2 = new SearchAggregations
		{
			Type = SearchResultProcessor.ExtractTermsAggregation(facets, "type"),
			NavigationSection = SearchResultProcessor.ExtractTermsAggregation(facets, "navigation_section"),
			Product = SearchResultProcessor.ExtractTermsAggregation(facets, "product").ToDictionary(
				kvp => kvp.Key,
				kvp => new Contract.ProductAggregationBucket
				{
					Count = kvp.Value,
					DisplayName = productNameLookup is not null && productNameLookup.TryGetProductName(kvp.Key, out var name) ? name : null
				}
			)
		};

		LogSearchResults(request.PageSize, request.PageNumber, request.Query, isSemantic, results2.Select(r => r.Document.Path).ToArray());

		// NOTE: ElasticsearchTookMs and IsValidResponse are available on the in-repo contract — restore in a follow-up.
		return new Contract.SearchResponse<TDocument>
		{
			Results = results2,
			TotalResults = response2.Total,
			PageNumber = request.PageNumber,
			PageSize = request.PageSize,
			Aggregations = aggregations2,
			IsSemanticQuery = isSemantic
		};
	}

	private static bool IsSemanticQuery(string query)
	{
		var trimmed = query.Trim();
		var wordCount = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
		return SemanticKeywordsRegex.IsMatch(trimmed) || trimmed.EndsWith('?') || wordCount > 3;
	}

	private static Elastic.Clients.Elasticsearch.Fluent.FluentDictionaryOfStringAggregation<TDocument> AddFacets(
		Elastic.Clients.Elasticsearch.Fluent.FluentDictionaryOfStringAggregation<TDocument> aggregations
	) =>
		aggregations
			.Add("type", a => a.Terms(t => t.Field(QueryFieldNames.ContentType)))
			.Add("navigation_section", a => a.Terms(t => t.Field(QueryFieldNames.Section)))
			.Add("product", a => a.Terms(t => t.Field(QueryFieldNames.RelatedProductsId).Size(100)));

	private Query BuildSummedQuery(string searchQuery, bool isSemantic)
	{
		var lexicalQuery = SearchQueryBuilder.BuildLexicalQuery(searchQuery, searchConfig);

		return isSemantic
			? new BoolQuery { Should = [lexicalQuery, SearchQueryBuilder.BuildSemanticQuery(searchQuery)], MinimumShouldMatch = 1 }
			: lexicalQuery;
	}

	private static Query ApplyFilters(Query baseQuery, SearchRequest request) =>
		new BoolQuery { Must = [baseQuery], Filter = BuildFilters(request) };

	// The semantic branch is a sibling of the lexical one, so the document filter has to wrap both.
	private static List<Query> BuildFilters(SearchRequest request)
	{
		var filters = new List<Query> { SearchQueryBuilder.DocumentFilterFor(null) };

		if (request.TypeFilter is { Length: > 0 })
		{
			filters.Add(
				new TermsQuery(QueryFieldNames.ContentType, new TermsQueryField(request.TypeFilter.Select(t => (FieldValue)t).ToArray()))
			);
		}

		if (request.SectionFilter is { Length: > 0 })
		{
			filters.Add(
				new TermsQuery(QueryFieldNames.Section, new TermsQueryField(request.SectionFilter.Select(s => (FieldValue)s).ToArray()))
			);
		}

		// AND semantics — each requested product must match.
		if (request.ProductFilter is { Length: > 0 })
		{
			foreach (var productId in request.ProductFilter)
				filters.Add(new TermQuery { Field = QueryFieldNames.RelatedProductsId, Value = productId });
		}

		// TODO: applies_to nested filters for DeploymentFilter / VersionFilter.

		return filters;
	}

	private static void ApplySorting(SearchRequestDescriptor<TDocument> descriptor, SortMode sortBy)
	{
		switch (sortBy)
		{
			case SortMode.Recent:
				_ = descriptor.Sort(s => s.Field(QueryFieldNames.LastUpdated, sf => sf.Order(SortOrder.Desc)));
				break;
			case SortMode.Alpha:
				_ = descriptor.Sort(s => s.Field(QueryFieldNames.TitleKeyword, sf => sf.Order(SortOrder.Asc)));
				break;
			case SortMode.Relevance:
			default:
				break;
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Elasticsearch response is not valid. Reason: {Reason}")]
	private partial void LogInvalidResponse(string reason);

	[LoggerMessage(Level = LogLevel.Debug, Message = "Autocomplete completed with {PageSize} (page {PageNumber}) results for '{SearchQuery}': {Urls}")]
	private partial void LogAutocompleteResults(int pageSize, int pageNumber, string searchQuery, string[] urls);

	[LoggerMessage(Level = LogLevel.Debug, Message = "Search completed with {PageSize} (page {PageNumber}) results for '{SearchQuery}' (semantic: {IsSemantic}): {Urls}")]
	private partial void LogSearchResults(int pageSize, int pageNumber, string searchQuery, bool isSemantic, string[] urls);
}
