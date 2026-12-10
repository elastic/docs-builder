// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Search.Queries;

namespace Elastic.Documentation.Api.Tests;

public class AutocompleteSentenceTests
{
	private const string Sentence = "configure snapshot repository for cold tier";
	private const string Title = "Elastic Agent standalone";

	[Test]
	[Arguments("how do I")]
	[Arguments("What is ILM")]
	[Arguments("is it safe to")]
	[Arguments("reindex data stream?")]
	[Arguments("Elastic Agent standalone configuration")]
	[Arguments("  one two   three four ")]
	public void ReadsAsASentence_AQuestionOrFourWords_IsASentence(string query) => QueryShape.ReadsAsASentence(query).Should().BeTrue();

	[Test]
	[Arguments("can")]
	[Arguments("Canvas function reference")]
	[Arguments("What's new")]
	[Arguments("whoami")]
	[Arguments(Title)]
	[Arguments("kibana")]
	[Arguments("")]
	public void ReadsAsASentence_ATitleBeingTyped_IsNotASentence(string query) => QueryShape.ReadsAsASentence(query).Should().BeFalse();

	[Test]
	public async Task AutocompleteAsync_ASentence_FusesAndFiltersHiddenPagesAndTheTypeInEveryChildAndInTheHits()
	{
		var body = (await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = Sentence, TypeFilter = "docs" })
		)).Single().RootElement;

		body.TryGetProperty("query", out _).Should().BeFalse();
		var linear = body.GetProperty("retriever").GetProperty("linear");
		linear.GetRawText().Should().Contain("\"semantic\"");
		var filters = linear.GetProperty("filter");
		filters[0].GetRawText().Should().Contain("\"hidden\"");
		filters[1].GetRawText().Should().Contain("\"content_type\"");
		body.GetProperty("post_filter").GetProperty("bool").GetProperty("filter").GetRawText().Should().Be(filters.GetRawText());
	}

	[Test]
	public async Task AutocompleteAsync_ASentenceWithARuleset_KeepsThePins()
	{
		var body = (await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = Sentence }),
			config: new SearchQueryConfiguration { RulesetName = "docs-ruleset-assembler-dev" }
		)).Single().RootElement;

		body.GetProperty("retriever").GetProperty("rule").GetProperty("retriever").TryGetProperty("linear", out _).Should().BeTrue();
	}

	[Test]
	[Arguments(Title, null)]
	[Arguments(Sentence, "api")]
	public async Task AutocompleteAsync_ATitleOrAnApiLookup_KeepsTheTypeahead(string query, string? typeFilter)
	{
		var body = (await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = query, TypeFilter = typeFilter }),
			"""{"hits":{"total":{"value":1,"relation":"eq"},"hits":[]}}"""
		)).Single().RootElement;

		body.TryGetProperty("retriever", out _).Should().BeFalse();
		body.TryGetProperty("query", out _).Should().BeTrue();
	}

	[Test]
	[Arguments("what is index.refresh_interval")]
	[Arguments("GET /my-index/_search with knn.num_candidates")]
	public async Task AutocompleteAsync_ASentenceThatNamesAnApiField_KeepsTheTypeaheadThatMatchesTheField(string query)
	{
		var body = (await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = query }),
			"""{"hits":{"total":{"value":1,"relation":"eq"},"hits":[]}}"""
		)).Single().RootElement;

		body.TryGetProperty("retriever", out _).Should().BeFalse();
		body.GetProperty("query").GetRawText().Should().Contain("api.properties");
	}

	[Test]
	public async Task AutocompleteAsync_ASentenceFromAnApiPage_KeepsTheTypeaheadThatLiftsThatApi()
	{
		var body = (await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = Sentence, ApiPage = new ApiPageContext("elasticsearch", "8") }),
			"""{"hits":{"total":{"value":1,"relation":"eq"},"hits":[]}}"""
		)).Single().RootElement;

		body.TryGetProperty("retriever", out _).Should().BeFalse();
	}

	[Test]
	public async Task AutocompleteAsync_ASentenceWithSemanticDisabled_KeepsTheTypeahead()
	{
		var body = (await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = Sentence }),
			"""{"hits":{"total":{"value":1,"relation":"eq"},"hits":[]}}""",
			new SearchQueryConfiguration { SemanticEnabled = false }
		)).Single().RootElement;

		body.TryGetProperty("retriever", out _).Should().BeFalse();
	}

	[Test]
	public async Task AutocompleteAsync_TheFusedSearchFails_AnswersFromTheTypeahead()
	{
		var requests = await DocumentFilterTests.CapturedRequests(
			s => s.AutocompleteAsync(new AutocompleteRequest { Query = Sentence }),
			statusCode: 500
		);

		requests.Should().HaveCount(2);
		requests[0].RootElement.TryGetProperty("retriever", out _).Should().BeTrue();
		requests[1].RootElement.TryGetProperty("retriever", out _).Should().BeFalse();
		requests[1].RootElement.GetRawText().Should().NotContain("fuzziness");
	}
}
