// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.IO.Abstractions;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Search.Queries;
using Elastic.Documentation.ServiceDefaults;
using Microsoft.Extensions.Logging.Abstractions;
using Nullean.Judy.Model;

namespace Search.IntegrationTests;

/// <summary>
/// Integration tests for search relevance that use ElasticsearchGateway directly
/// to provide detailed explanations of search results using Elasticsearch's _explain API.
/// These tests help understand and improve search ranking by showing detailed scoring breakdowns.
/// </summary>
public class SearchRelevanceTests
{
	public static IEnumerable<(string, string, string, string)> ApiSearchFieldTestCases()
	{
		yield return ("cluster flat_settings", "operation-cluster-get-settings", "flat_settings", "query");
		yield return ("flat_settings cluster", "operation-cluster-get-settings", "flat_settings", "query");
		yield return ("es|ql drop_null_columns", "operation-esql-query", "drop_null_columns", "query");
		yield return ("search retriever", "operation-search", "retriever", "request");
		yield return ("GET /_search knn", "operation-search", "knn", "request");
		yield return ("rrf.min_score", "operation-search", "min_score", "request");
		yield return ("[].retriever.standard", "operation-msearch", "standard", "request");
		yield return ("search rrf.min_score", "operation-search", "min_score", "request");
		// 18,419 field names start with s on the live index, more than the 50 terms a phrase prefix expands to on a plain text field.
		yield return ("retriever.s", "operation-search", "standard", "request");
		yield return ("search retriever.sta", "operation-search", "standard", "request");
		yield return ("unrated docs", "operation-rank-eval", "unrated_docs", "response");
		yield return ("docs unrated", "operation-rank-eval", "unrated_docs", "response");
		yield return ("unreated docs", "operation-rank-eval", "unrated_docs", "response");
		yield return ("_uri", "operation-cluster-info", "last_uri", "response");
	}

	/// <summary>A typed word that names a field shared with other rows, as <c>search</c> in <c>search_type</c>, next to one that singles it out.</summary>
	public static IEnumerable<(string, string, string)> ApiSearchFieldOrderTestCases()
	{
		yield return ("search after", "operation-search", "search_after");
		yield return ("scroll id", "operation-scroll", "scroll_id");
	}

	// The index keeps "data streams" as plain words, so the singular finds a plural-only page only through the
	// search-time "data streams" expansion in search.yml. The pin keeps the overview first either way.
	[Test]
	[Arguments("data stream")]
	[Arguments("datastream")]
	public async Task SearchSingular_FindsAPageThatOnlyUsesThePluralWords(string query)
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = 20 },
			TestContext.Current!.Execution.CancellationToken
		);

		searchResult.Results.Select(r => r.Url).Should().Contain("/docs/reference/fleet/data-streams");
	}

	[Test]
	[MethodDataSource(nameof(ApiSearchFieldTestCases))]
	public async Task ApiSearchListsTheFieldUnderTheOperation(string query, string expectedOperation, string field, string location)
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = 20, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var results = searchResult.Results.ToList();
		results.Should().NotBeEmpty($"API search for '{query}' should return results");
		results.Should().OnlyContain(r => r.Type == "api");
		results[0].Properties.Should().Contain(p => p.Name == field, $"the first result for '{query}' lists the field it names");
		// The Serverless twin of an operation ties with the stack one, so every copy of the operation must list the field.
		var operations = results.Where(r => r.Url.EndsWith($"/operation/{expectedOperation}", StringComparison.Ordinal)).ToList();
		operations.Should().NotBeEmpty($"'{query}' should find {expectedOperation}");
		operations.Should().AllSatisfy(r => r.Properties.Should().Contain(p => p.Name == field && p.Location == location));
	}

	[Test]
	[MethodDataSource(nameof(ApiSearchFieldOrderTestCases))]
	public async Task ApiSearchListsTheRowNamingEveryTypedWordFirst(string query, string expectedOperation, string field)
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = 5, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var results = searchResult.Results.ToList();
		results.Should().NotBeEmpty($"API search for '{query}' should return results");
		results[0].Url.Should().EndWith($"/operation/{expectedOperation}");
		results[0].Properties.Should().NotBeEmpty().And.Subject.First().Name.Should().Be(field, $"'{query}' names every word of {field}");
	}

	[Test]
	public async Task ApiSearchTypedRouteListsTheRoutesUnderIt()
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "/api/fleet", PageNumber = 1, PageSize = 20, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var results = searchResult.Results.ToList();
		results.Should().NotBeEmpty("'/api/fleet' should list the Fleet operations");
		results.Should().AllSatisfy(
			r => r
				.Routes
				.Should()
				.Contain(route => route.Path.StartsWith("/api/fleet", StringComparison.Ordinal), $"{r.Url} has a Fleet route")
		);
	}

	[Test]
	public async Task ApiSearchTypedRouteWithAParameterValueListsItsDescendantRoutes()
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "/_security/user/alice", PageNumber = 1, PageSize = 20, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var results = searchResult.Results.ToList();
		TestContext.Current?.Output.WriteLine(string.Join("\n", results.Select(r => r.Url)));
		results.Should().NotBeEmpty();
		// Get, put and delete user share the route the value fills, so they tie and only the route is asserted.
		results[0].Routes.Should().Contain(route => route.Path == "/_security/user/{username}", "the template the value fills ranks first");
		results.Should().Contain(r => r.Url.EndsWith("/operation/operation-security-change-password", StringComparison.Ordinal));
	}

	[Test]
	public async Task ApiSearchRootRouteListsOnlyTheRootOperations()
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "/", PageNumber = 1, PageSize = 20, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var results = searchResult.Results.ToList();
		TestContext.Current?.Output.WriteLine(string.Join("\n", results.Select(r => r.Url)));
		results.Should().NotBeEmpty("'/' names the root route");
		results.Should().AllSatisfy(r => r.Routes.Should().Contain(route => route.Path == "/", $"{r.Url} is on the root route"));
		results.Should().Contain(r => r.Url.EndsWith("/elasticsearch/operation/operation-ping", StringComparison.Ordinal));
		results.Should().Contain(r => r.Url.EndsWith("/elasticsearch/operation/operation-info", StringComparison.Ordinal));
	}

	[Test]
	public async Task ApiSearchTypedRouteWithATrailingSlashListsOnlyTheRoutesUnderIt()
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "/_search/", PageNumber = 1, PageSize = 20, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var results = searchResult.Results.ToList();
		TestContext.Current?.Output.WriteLine(string.Join("\n", results.Select(r => r.Url)));
		results.Should().NotBeEmpty("'/_search/' lists /_search and the routes under it");
		results.Should().AllSatisfy(
			r => r
				.Routes
				.Should()
				.Contain(
					route => route.Path == "/_search" || route.Path.StartsWith("/_search/", StringComparison.Ordinal),
					$"{r.Url} is /_search or a route under it"
				)
		);
		results.Should().NotContain(
			r => r.Url.EndsWith("/operation/operation-search-shards", StringComparison.Ordinal),
			"the trailing slash completes nothing"
		);
	}

	[Test]
	public async Task ApiSearchPlainWordDoesNotCoverTheRoutesUnderItsOwnName()
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "api key", PageNumber = 1, PageSize = 5, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var urls = searchResult.Results.Select(r => r.Url).ToList();
		TestContext.Current?.Output.WriteLine(string.Join("\n", urls));
		// Every Kibana route starts with api/, so the word must not lift Kibana operations above the API-key ones.
		urls
			.Should()
			.NotBeEmpty()
			.And
			.OnlyContain(u => u.Contains("api-key", StringComparison.Ordinal) && !u.Contains("/kibana", StringComparison.Ordinal));
	}

	[Test]
	// The deprecated Kibana "Create a new monitored user" came first, and the Elasticsearch operation was 10th, until the title roles
	// read the display title (within one edit), a title's "X or Y" verbs joined api.words, and a word the operation names itself
	// stopped listing a same-named request object as a path.
	[Arguments("create user", "/operation/operation-create-user", 1)]
	[Arguments("create user", "/operation/operation-security-put-user", 2)]
	// A word that names the API still counts: the title match once read search_title, which holds "Cloud Enterprise API".
	[Arguments("cloud create user", "/operation/operation-create-user", 1)]
	// The group page is the title typed, whichever way the word is spelled: stemmed words, and the British spelling through a synonym.
	[Arguments("behavioral analytics", "/group/endpoint-analytics", 1)]
	[Arguments("behavior analytics", "/group/endpoint-analytics", 1)]
	[Arguments("Behaviour analytics", "/group/endpoint-analytics", 1)]
	public async Task ApiSearchPlacesAResultAtItsExpectedPosition(string query, string expectedUrlEnd, int expectedPosition)
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = 5, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		// Positions count from 1, as the search telemetry does.
		var urls = searchResult.Results.Select(r => r.Url).ToList();
		var position = urls.FindIndex(u => u.EndsWith(expectedUrlEnd, StringComparison.Ordinal)) + 1;
		position.Should().Be(expectedPosition, $"'{query}' listed {string.Join(", ", urls)}");
	}

	[Test]
	[Arguments("run an ES|QL query", "/operation/operation-esql-query")]
	[Arguments("Get lifecycle policies", "/operation/operation-ilm-get-lifecycle")]
	public async Task ApiSearchTitleTypedAsWrittenEarnsTheWholeTitleLift(string title, string expectedUrlEnd)
	{
		var (gateway, clientAccessor) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");

		// The titles are indexed as written, while the synonyms analyzer turns `policies` into `policy` and `ES|QL` into `esql`.
		var response = await clientAccessor.Client.SearchAsync<DocumentationDocument>(
			s => s
				.Indices(clientAccessor.SearchIndex)
				.Size(50)
				.Query(SearchQueryBuilder.FilterDocuments(ApiLookupQueryBuilder.Build(title), page: null))
				.PostFilter(new TermQuery { Field = QueryFieldNames.ContentType, Value = "api" })
				.Source(sf => sf.Filter(f => f.Includes(ReportSourceIncludes)))
				.IncludeNamedQueriesScore(true),
			ct
		);

		var hit = response.Hits.FirstOrDefault(h => h.Source?.Path?.EndsWith(expectedUrlEnd, StringComparison.Ordinal) == true);
		hit.Should().NotBeNull($"'{title}' lists {expectedUrlEnd}");
		var scored = hit!.MatchedQueries?.Match(_ => null, scores => scores) ?? new Dictionary<string, double>();
		scored
			.TryGetValue("title_all", out var lift)
			.Should()
			.BeTrue($"the title '{title}' names its own operation, which scored {string.Join(", ", scored)}");
		lift.Should().Be(ApiLookupWeights.WholeTitle);
	}

	[Test]
	public async Task ApiSearchWordsOfAnApisNameListItsLandingPageFirst()
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "kibana api", PageNumber = 1, PageSize = 5, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		searchResult.Results.First().Url.Should().Be("/docs/api/kibana");
	}

	// DocumentationDocument requires title and search_title; the full source also carries nullable dates it cannot read.
	private static readonly string[] ReportSourceIncludes = ["path", "title", "search_title"];

	/// <summary>
	/// Queries the report lists with no first-result case, so a weight change shows what it moves beyond the judged cases. Those that
	/// <see cref="ApiSearchPlacesAResultAtItsExpectedPosition"/> judges by position stay here: the report prints their scores and winning roles.
	/// </summary>
	public static IEnumerable<string> ApiSearchUnjudgedReportQueries() =>
		[
			"get index",
			"create index template",
			"close index",
			"open index",
			"delete data stream",
			"refresh index",
			"index document",
			"delete document",
			"get document",
			"put mapping",
			"create alias",
			"clear cache",
			"force merge",
			"create snapshot",
			"get cluster stats",
			"create pipeline",
			"search templates",
			"create role",
			"create user",
			"cloud create user",
			"behavior analytics",
			"Behaviour analytics",
			"reindex",
			"legacy index template",
			"install package",
			"reassign agent",
			"enrollment api key",
			"clustr helth",
			"serch knn",
			// Typos the fuzzy id word does not fix yet: a route key is not fuzzed, and a title-only word misses the whole-title lift.
			"serch",
			"clustr settings",
			"pipline"
		];

	/// <summary>
	/// Not an assertion: prints the top three operations of every judged API query, with each word's winning role, for
	/// whoever tunes <see cref="ApiLookupWeights"/> next. With <c>API_SEARCH_REPORT_PATH</c> set it also writes the report
	/// there, so a run before and a run after a change can be diffed.
	/// </summary>
	[Test]
	[Explicit]
	public async Task ApiSearchRelevanceReport()
	{
		var (gateway, clientAccessor) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");

		// The judged queries are the api-first-hits set, so there is one list of them: each expects the operation its rated pages end with.
		var judged = JudgementSet
			.Load(Path.Combine(RelevanceSearch.SetsDirectory(), "api-first-hits.judgements.yaml"))
			.Queries
			.Select(q => (q.Q, q.Ratings[0].Key.Split('/')[^1]))
			.Concat(ApiSearchFieldTestCases().Select(c => (c.Item1, c.Item2)))
			.Concat(ApiSearchUnjudgedReportQueries().Select(q => (q, "unjudged")))
			.Distinct();
		var lines = new List<string>();

		void Report(string line)
		{
			lines.Add(line);
			TestContext.Current?.Output.WriteLine(line);
		}

		foreach (var (query, expectedOperation) in judged)
		{
			var tokens = ApiLookupQueryBuilder.Tokenize(query);
			var response = await clientAccessor.Client.SearchAsync<DocumentationDocument>(
				s => s
					.Indices(clientAccessor.SearchIndex)
					.Size(3)
					.Query(SearchQueryBuilder.FilterDocuments(ApiLookupQueryBuilder.Build(query), page: null))
					.PostFilter(new TermQuery { Field = QueryFieldNames.ContentType, Value = "api" })
					.Source(sf => sf.Filter(f => f.Includes(ReportSourceIncludes)))
					.IncludeNamedQueriesScore(true),
				ct
			);
			Report($"\n{query}  (expected {expectedOperation})");
			foreach (var hit in response.Hits)
			{
				var scored = hit.MatchedQueries?.Match(_ => null, scores => scores) ?? new Dictionary<string, double>();
				var roles = ApiLookupRoles.Resolve(scored).Select(r => $"{tokens[r.Index].Text}={r.Role.ToString().ToLowerInvariant()}");
				var score = (hit.Score ?? 0).ToString("F2", CultureInfo.InvariantCulture);
				Report($"  {score,7}  {hit.Source?.Path}  [{string.Join(", ", roles)}]");
			}
		}

		if (Environment.GetEnvironmentVariable("API_SEARCH_REPORT_PATH") is { Length: > 0 } reportPath)
			await File.WriteAllLinesAsync(reportPath, lines, ct);
	}

	[Test]
	public async Task ApiSearchWithThreeWordsMatchesOperationsThatContainTwoOfThem()
	{
		var (gateway, _) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var searchResult = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "create deployment zzzunknownword", PageNumber = 1, PageSize = 20, TypeFilter = "api" },
			TestContext.Current!.Execution.CancellationToken
		);

		var titles = searchResult.Results.Select(r => r.Title.Replace("<mark>", "").Replace("</mark>", "")).ToList();
		TestContext.Current?.Output.WriteLine(string.Join("\n", titles));

		// The unknown third word is ignored under the 2<75% rule, so an operation needs only the two real words.
		// A path word can match a query word the title lacks (kstem stems the path word "deployments" to "deployment").
		titles.Should().NotBeEmpty();
		titles[0].Should().ContainEquivalentOf("create").And.ContainEquivalentOf("deployment");
		titles.Take(3).Should().OnlyContain(t => t.Contains("create", StringComparison.OrdinalIgnoreCase));
	}

	[Test]
	public async Task ExplainTopResultAndExpectedAsyncReturnsDetailedScoring()
	{
		// Arrange
		var (gateway, clientAccessor) = CreateFindPageGateway();
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");

		TestContext.Current?.Output.WriteLine($"Endpoint: {clientAccessor.Endpoint.Uri}");
		TestContext.Current?.Output.WriteLine($"SearchIndex: {clientAccessor.SearchIndex}");

		var canConnect = await gateway.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		const string query = "elasticsearch getting started";
		const string expectedUrl = "/docs/reference/elasticsearch/clients/java/getting-started";

		// Act - Use the ExplainTopResultAndExpectedAsync method which gets top result and explains both
		var (topResultExplain, expectedResultExplain) = await gateway.ExplainTopResultAndExpectedAsync(
			query,
			expectedUrl,
			TestContext.Current!.Execution.CancellationToken
		);

		// Assert - Top result should have explanation
		TestContext.Current?.Output.WriteLine($"Query: {query}");
		TestContext.Current?.Output.WriteLine($"\nTOP RESULT: {topResultExplain.DocumentUrl}");
		TestContext.Current?.Output.WriteLine($"Found: {topResultExplain.Found}");
		TestContext.Current?.Output.WriteLine($"Matched: {topResultExplain.Matched}");
		TestContext.Current?.Output.WriteLine($"Score: {topResultExplain.Score:F4}");
		TestContext.Current?.Output.WriteLine("Explanation:");
		TestContext.Current?.Output.WriteLine(topResultExplain.Explanation);

		TestContext.Current?.Output.WriteLine($"\nEXPECTED RESULT: {expectedResultExplain.DocumentUrl}");
		TestContext.Current?.Output.WriteLine($"Found: {expectedResultExplain.Found}");
		TestContext.Current?.Output.WriteLine($"Matched: {expectedResultExplain.Matched}");
		TestContext.Current?.Output.WriteLine($"Score: {expectedResultExplain.Score:F4}");
		TestContext.Current?.Output.WriteLine("Explanation:");
		TestContext.Current?.Output.WriteLine(expectedResultExplain.Explanation);

		// Both results should have explanations (even if scores are different)
		topResultExplain.Explanation.Should().NotBeEmpty("Top result should have an explanation");
		expectedResultExplain.Explanation.Should().NotBeEmpty("Expected result should have an explanation");
	}

	/// <summary>
	/// The ruleset pins the data streams docs page for "data stream". A search for API pages only must not return it
	/// or count it in a facet, and must still fill its page.
	/// </summary>
	[Test]
	public async Task FullSearch_TypeFilter_KeepsAPinnedPageOfAnotherTypeOut()
	{
		var (gateway, clientAccessor) = CreateFindPageGateway();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");
		Skip.Unless(clientAccessor.RulesetName is not null, "No ruleset is configured");
		var search = CreateSearchService(clientAccessor);

		var unfiltered = await search.SearchAsync(new SearchRequest { Query = "data stream", PageNumber = 1, PageSize = 10 }, ct);
		var apiOnly = await search.SearchAsync(
			new SearchRequest { Query = "data stream", PageNumber = 1, PageSize = 10, TypeFilter = ["api"] },
			ct
		);

		const string pinned = "/docs/manage-data/data-store/data-streams";
		unfiltered.Results.First().Document.Url.Should().Be(pinned, "the rule pins this page when no filter excludes it");
		apiOnly.Results.Select(r => r.Document.Url).Should().NotContain(pinned);
		apiOnly.Results.Should().OnlyContain(r => r.Document.Url.StartsWith("/docs/api/"));
		apiOnly.Results.Should().HaveCount(10);
		apiOnly.Aggregations.Type.Keys.Should().BeEquivalentTo("api");
		unfiltered.Aggregations.Type.Keys.Should().Contain(["api", "docs"]);
	}

	/// <summary>
	/// Min-max normalisation depends on the fusion window, so pages ranked from windows of different sizes repeat results.
	/// Pages 6 to 10 at 20 results a page share one window and must list 100 different pages.
	/// </summary>
	[Test]
	[Arguments("how do I run a knn search")]
	[Arguments("data stream")]
	public async Task FullSearch_PagesInsideOneWindowStep_RepeatNoResult(string query)
	{
		var (gateway, clientAccessor) = CreateFindPageGateway();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");
		var search = CreateSearchService(clientAccessor);

		var urls = new List<string>();
		foreach (var page in Enumerable.Range(6, 5))
		{
			var response = await search.SearchAsync(new SearchRequest { Query = query, PageNumber = page, PageSize = 20 }, ct);
			urls.AddRange(response.Results.Select(r => r.Document.Url));
		}

		urls.Should().HaveCount(100);
		urls.Should().OnlyHaveUniqueItems();
	}

	internal static DefaultSearchService<DocumentationDocument> CreateSearchService(ElasticsearchClientAccessor clientAccessor)
	{
		var queryConfig = new SearchQueryConfiguration
		{
			SynonymBiDirectional = clientAccessor.SynonymBiDirectional,
			DiminishTerms = clientAccessor.DiminishTerms,
			RulesetName = clientAccessor.RulesetName,
			SemanticEnabled = true
		};
		return new DefaultSearchService<DocumentationDocument>(
			clientAccessor.Client,
			clientAccessor.SearchIndex,
			queryConfig,
			NullLogger<DefaultSearchService<DocumentationDocument>>.Instance
		);
	}

	/// <summary>
	/// Creates an ElasticsearchGateway instance using configuration from the distributed application.
	/// </summary>
	[Test]
	public async Task NavigationSearch_ASentenceWithATypeFilter_FillsThePageWithThatType()
	{
		var (gateway, _) = CreateFindPageGateway();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");

		var docsOnly = await gateway.NavigationSearchAsync(
			new NavigationSearchRequest { Query = "how do I run a knn search", PageNumber = 1, PageSize = 10, TypeFilter = "docs" },
			ct
		);

		docsOnly.Results.Should().HaveCount(10);
		docsOnly.Results.Should().OnlyContain(r => r.Type == "docs");
	}

	internal static (NavigationSearchService Gateway, ElasticsearchClientAccessor ClientAccessor) CreateFindPageGateway()
	{
		var endpoints = ElasticsearchEndpointFactory.Create(buildType: "assembler");
		var configProvider = new ConfigurationFileProvider(
			NullLoggerFactory.Instance,
			new ConfigurationFileSystem(),
			configurationSource: ConfigurationSource.Embedded
		);
		var searchConfig = SearchTuningLoader.Load(configProvider);

		var clientAccessor = new ElasticsearchClientAccessor(endpoints, searchConfig);

		var inner = CreateSearchService(clientAccessor);

		var gateway = new NavigationSearchService(inner, clientAccessor, NullLogger<NavigationSearchService>.Instance);
		return (gateway, clientAccessor);
	}
}
