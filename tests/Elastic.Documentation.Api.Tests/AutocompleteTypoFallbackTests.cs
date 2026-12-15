// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Search.Queries;
using Elastic.Transport;
using Elastic.Transport.Extensions;
using Nullean.Snapshots;
using Nullean.Snapshots.Json;

namespace Elastic.Documentation.Api.Tests;

public class AutocompleteTypoFallbackTests
{
	private const string NoHits = """{"hits":{"total":{"value":0,"relation":"eq"},"hits":[]}}""";
	private const string OneHit = """{"hits":{"total":{"value":1,"relation":"eq"},"hits":[]}}""";

	private static readonly ElasticsearchClient Client = new(new ElasticsearchClientSettings(new InMemoryRequestInvoker()));

	[Test]
	public void BuildTitleTypoQuery_MatchesEveryWordWithinOneEdit() =>
		Client
			.RequestResponseSerializer
			.SerializeToString(SearchQueryBuilder.BuildTitleTypoQuery("Troublsehooting connectors"))
			.Should()
			.MatchInlineJsonSnapshot(
				"""
				{
				  "constant_score": {
				    "filter": {
				      "match": {
				        "search_title": {
				          "fuzziness": "AUTO:4,100",
				          "max_expansions": 50,
				          "operator": "and",
				          "prefix_length": 0,
				          "query": "Troublsehooting connectors"
				        }
				      }
				    }
				  }
				}
				"""
			);

	[Test]
	public void BuildLexicalQuery_AllowTypos_AddsTheTypoClauseAndNothingElse()
	{
		var strict = Clauses(Build(allowTypos: false));
		var tolerant = Clauses(Build(allowTypos: true));
		var typo = Client.RequestResponseSerializer.SerializeToString(SearchQueryBuilder.BuildTitleTypoQuery("kibana"));

		strict.Should().NotContain(typo);
		tolerant.Should().Contain(typo);
		tolerant.Where(c => c != typo).Should().Equal(strict);
	}

	[Test]
	public void BuildLexicalQuery_AllowTypos_ScoresATypoMatchBelowAPrefixMatch()
	{
		using var json = JsonDocument.Parse(Client.RequestResponseSerializer.SerializeToString(Build(allowTypos: true)));
		var constantScores = Should(json)
			.Where(c => c.TryGetProperty("constant_score", out _))
			.Select(c => c.GetProperty("constant_score"))
			.ToList();

		Boost(constantScores, "fuzziness").Should().BeLessThan(Boost(constantScores, "bool_prefix"));
	}

	[Test]
	public async Task AutocompleteAsync_NothingFound_RetriesOnceWithTypoToleranceAndTheSameFilter()
	{
		var requests = await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = "Troublsehooting connectors" }),
			NoHits
		);

		requests.Should().HaveCount(2);
		requests[0].RootElement.GetRawText().Should().NotContain("fuzziness");
		requests[1].RootElement.GetRawText().Should().Contain("fuzziness");
		requests[1]
			.RootElement
			.GetProperty("query")
			.GetProperty("bool")
			.GetProperty("filter")
			.GetRawText()
			.Should()
			.Be(requests[0].RootElement.GetProperty("query").GetProperty("bool").GetProperty("filter").GetRawText());
	}

	[Test]
	public async Task AutocompleteAsync_SomethingFound_DoesNotRetry()
	{
		var requests = await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = "Troubleshooting" }),
			OneHit
		);

		requests.Should().HaveCount(1);
		requests[0].RootElement.GetRawText().Should().NotContain("fuzziness");
	}

	[Test]
	public async Task AutocompleteAsync_ApiLookupFindsNothing_DoesNotRetry()
	{
		var requests = await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = "knnn search", TypeFilter = "api" }),
			NoHits
		);

		requests.Should().HaveCount(1);
	}

	[Test]
	[Arguments("ab")]
	[Arguments("a b")]
	[Arguments("ab cd")]
	public async Task AutocompleteAsync_NoWordLongEnoughForATypo_DoesNotRetry(string query)
	{
		var requests = await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = query }),
			NoHits
		);

		requests.Should().HaveCount(1);
	}

	[Test]
	[Arguments("abcd")]
	[Arguments("ab abcd")]
	public async Task AutocompleteAsync_AWordOfFourLetters_Retries(string query)
	{
		var requests = await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = query }),
			NoHits
		);

		requests.Should().HaveCount(2);
	}

	[Test]
	public async Task AutocompleteAsync_FailedRequest_DoesNotRetry()
	{
		var requests = await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = "Troublsehooting connectors" }),
			NoHits,
			statusCode: 500
		);

		requests.Should().HaveCount(1);
	}

	private static double Boost(List<JsonElement> constantScores, string filterContains)
	{
		var clause = constantScores.Single(c => c.GetProperty("filter").GetRawText().Contains(filterContains));
		return clause.TryGetProperty("boost", out var boost) ? boost.GetDouble() : 1.0;
	}

	private static IEnumerable<JsonElement> Should(JsonDocument lexicalQuery) =>
		lexicalQuery.RootElement.GetProperty("bool").GetProperty("must").GetProperty("bool").GetProperty("should").EnumerateArray();

	private static List<string> Clauses(Elastic.Clients.Elasticsearch.QueryDsl.Query lexicalQuery)
	{
		using var json = JsonDocument.Parse(Client.RequestResponseSerializer.SerializeToString(lexicalQuery));
		return Should(json).Select(c => c.GetRawText()).ToList();
	}

	private static Elastic.Clients.Elasticsearch.QueryDsl.Query Build(bool allowTypos) =>
		SearchQueryBuilder.BuildLexicalQuery("kibana", new SearchQueryConfiguration(), allowTypos);
}
