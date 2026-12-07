// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json.Nodes;
using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Queries;
using Elastic.SiteSearch.Cli.Commands;

namespace Elastic.SiteSearch.Tests;

/// <summary>The request builder runs the product's own search code against a recorder, so these tests need no cluster: the endpoint is never called.</summary>
public class SearchRequestBuilderTests
{
	private static SearchRequestBuilder NewBuilder() =>
		new(
			new DocumentationEndpoints
			{
				Elasticsearch = new ElasticsearchEndpoint { Uri = new Uri("http://localhost:1") },
				BuildType = "assembler"
			},
			SearchTuning.None
		);

	[Test]
	public async Task Weights_change_the_full_search_and_leave_the_other_paths_alone()
	{
		using var builder = NewBuilder();
		var weights = SearchWeights.From([new("title_boost", "5")]);

		var tunedFull = await builder.BuildAsync(SearchRequestBuilder.Full, "bulk", 10, includeText: false, weights);
		var productFull = await builder.BuildAsync(SearchRequestBuilder.Full, "bulk", 10, includeText: false);
		var tunedNavigation = await builder.BuildAsync(SearchRequestBuilder.Navigation, "bulk", 10, includeText: false, weights);
		var productNavigation = await builder.BuildAsync(SearchRequestBuilder.Navigation, "bulk", 10, includeText: false);

		tunedFull.Dsl.ToJsonString().Should().Contain("title^5");
		productFull.Dsl.ToJsonString().Should().Contain("title^3").And.NotContain("title^5");
		tunedNavigation.Dsl.ToJsonString().Should().Be(productNavigation.Dsl.ToJsonString());
	}

	[Test]
	public async Task Api_weights_change_the_api_search_and_leave_the_full_and_navigation_searches_alone()
	{
		using var builder = NewBuilder();
		var api = ApiWeights.From([new("operation_word", "2.2")]);

		var tunedApi = await builder.BuildAsync(SearchRequestBuilder.Api, "cluster health", 10, includeText: false, api: api);
		var productApi = await builder.BuildAsync(SearchRequestBuilder.Api, "cluster health", 10, includeText: false);
		var tunedFull = await builder.BuildAsync(SearchRequestBuilder.Full, "cluster health", 10, includeText: false, api: api);
		var productFull = await builder.BuildAsync(SearchRequestBuilder.Full, "cluster health", 10, includeText: false);
		var tunedNavigation = await builder.BuildAsync(SearchRequestBuilder.Navigation, "cluster health", 10, includeText: false, api: api);
		var productNavigation = await builder.BuildAsync(SearchRequestBuilder.Navigation, "cluster health", 10, includeText: false);

		tunedApi.Dsl.ToJsonString().Should().NotBe(productApi.Dsl.ToJsonString()).And.Contain("\"boost\":2.2");
		tunedFull.Dsl.ToJsonString().Should().Be(productFull.Dsl.ToJsonString());
		tunedNavigation.Dsl.ToJsonString().Should().Be(productNavigation.Dsl.ToJsonString());
	}

	[Test]
	public async Task Navigation_weights_change_the_navigation_search_and_leave_the_full_and_api_searches_alone()
	{
		using var builder = NewBuilder();
		var navigation = NavigationWeights.From([new("title_prefix", "4"), new("body_best_fields", "0.7")]);

		var tunedNavigation = await builder.BuildAsync(
			SearchRequestBuilder.Navigation,
			"snapshot",
			10,
			includeText: false,
			navigation: navigation
		);
		var productNavigation = await builder.BuildAsync(SearchRequestBuilder.Navigation, "snapshot", 10, includeText: false);
		var tunedFull = await builder.BuildAsync(SearchRequestBuilder.Full, "snapshot", 10, includeText: false, navigation: navigation);
		var productFull = await builder.BuildAsync(SearchRequestBuilder.Full, "snapshot", 10, includeText: false);
		var tunedApi = await builder.BuildAsync(SearchRequestBuilder.Api, "snapshot", 10, includeText: false, navigation: navigation);
		var productApi = await builder.BuildAsync(SearchRequestBuilder.Api, "snapshot", 10, includeText: false);

		tunedNavigation
			.Dsl
			.ToJsonString()
			.Should()
			.NotBe(productNavigation.Dsl.ToJsonString())
			.And
			.Contain("\"boost\":4")
			.And
			.Contain("\"boost\":0.7");
		tunedFull.Dsl.ToJsonString().Should().Be(productFull.Dsl.ToJsonString());
		tunedApi.Dsl.ToJsonString().Should().Be(productApi.Dsl.ToJsonString());
	}

	[Test]
	public async Task A_judy_request_line_sends_its_params_to_the_weights_of_the_path_it_asks_for()
	{
		using var builder = NewBuilder();

		async Task<JsonObject> Ask(string path, string query, string param)
		{
			var line = new JsonObject
			{
				["id"] = 1,
				["query"] = query,
				["size"] = 5,
				["params"] = JsonNode.Parse("{" + param + "}")
			}.ToJsonString();
			return JsonNode.Parse(await SearchCommands.AnswerAsync(builder, line, path, text: false, default))!.AsObject();
		}

		var api = await Ask("api", "cluster health", "\"operation_word\":\"2.2\"");
		var navigation = await Ask("navigation", "snapshot", "\"title_prefix\":\"4\"");
		var apiNameOnFull = await Ask("full", "cluster health", "\"operation_word\":\"2.2\"");
		var fullNameOnApi = await Ask("api", "cluster health", "\"title_boost\":\"5\"");
		var brokenOrder = await Ask("api", "cluster health", "\"group_word\":\"2\"");

		api["dsl"]!.ToJsonString().Should().Contain("\"boost\":2.2");
		navigation["dsl"]!.ToJsonString().Should().Contain("\"boost\":4");
		apiNameOnFull["error"]!.GetValue<string>().Should().Contain("not a search weight");
		fullNameOnApi["error"]!.GetValue<string>().Should().Contain("not an api weight");
		brokenOrder.ContainsKey("dsl").Should().BeFalse();
		brokenOrder["error"]!.GetValue<string>().Should().Contain("operation_word must beat group_word");
	}

	[Test]
	public async Task A_judy_request_line_passes_every_param_but_path_and_text_to_the_weights()
	{
		using var builder = NewBuilder();

		var tuned = JsonNode.Parse(
			await SearchCommands.AnswerAsync(
				builder,
				"""{"id":1,"query":"bulk","size":5,"params":{"title_boost":"5","text":"false"}}""",
				"full",
				text: false,
				default
			)
		)!.AsObject();
		var wrong = JsonNode.Parse(
			await SearchCommands.AnswerAsync(
				builder,
				"""{"id":2,"query":"bulk","size":5,"params":{"title_bost":"5"}}""",
				"full",
				text: false,
				default
			)
		)!.AsObject();

		tuned["dsl"]!.ToJsonString().Should().Contain("title^5");
		wrong.ContainsKey("dsl").Should().BeFalse();
		wrong["error"]!.GetValue<string>().Should().Contain("not a search weight");
	}

	[Test]
	public async Task Full_search_builds_a_retriever_request_for_the_query()
	{
		using var builder = NewBuilder();

		var built = await builder.BuildAsync(SearchRequestBuilder.Full, "logstash output plugins", 7, includeText: false);

		var dsl = built.Dsl.AsObject();
		dsl.ContainsKey("retriever").Should().BeTrue();
		dsl["size"]!.GetValue<int>().Should().Be(7);
		dsl.ToJsonString().Should().Contain("logstash output plugins");
		built.Index.Should().StartWith("docs-assembler");
	}

	[Test]
	public async Task Navigation_and_api_build_query_requests_and_the_api_one_filters_on_the_type()
	{
		using var builder = NewBuilder();

		var navigation = (await builder.BuildAsync(SearchRequestBuilder.Navigation, "bulk", 10, includeText: false)).Dsl.AsObject();
		var api = (await builder.BuildAsync(SearchRequestBuilder.Api, "bulk", 10, includeText: false)).Dsl.AsObject();

		navigation.ContainsKey("query").Should().BeTrue();
		api.ContainsKey("query").Should().BeTrue();
		api.ToJsonString().Should().NotBe(navigation.ToJsonString());
	}

	[Test]
	public async Task A_second_query_returns_its_own_first_request_not_the_previous_one()
	{
		using var builder = NewBuilder();

		var first = await builder.BuildAsync(SearchRequestBuilder.Full, "alpha", 10, includeText: false);
		var second = await builder.BuildAsync(SearchRequestBuilder.Full, "bravo", 10, includeText: false);

		first.Dsl.ToJsonString().Should().Contain("alpha").And.NotContain("bravo");
		second.Dsl.ToJsonString().Should().Contain("bravo").And.NotContain("alpha");
	}

	[Test]
	public async Task Text_adds_the_body_to_the_source_fields_without_dropping_any()
	{
		using var builder = NewBuilder();
		var without = await builder.BuildAsync(SearchRequestBuilder.Full, "alpha", 10, includeText: false);
		var with = await builder.BuildAsync(SearchRequestBuilder.Full, "alpha", 10, includeText: true);

		var before = without.Dsl["_source"]!["includes"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
		var after = with.Dsl["_source"]!["includes"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();

		before.Should().NotContain("body");
		after.Should().Contain(before).And.Contain("body").And.Contain("description");
		after.Count(f => f == "description").Should().Be(1);
	}

	[Test]
	public void Adding_the_text_fields_twice_changes_nothing_more()
	{
		var dsl = JsonNode.Parse("""{"_source":["title"]}""")!;

		SearchRequestBuilder.AddTextFields(dsl);
		var once = dsl.ToJsonString();
		SearchRequestBuilder.AddTextFields(dsl);

		dsl.ToJsonString().Should().Be(once);
		once.Should().Be("""{"_source":["title","description","body"]}""");
	}

	[Test]
	public void A_request_without_a_source_filter_already_returns_every_field()
	{
		var dsl = JsonNode.Parse("""{"size":10}""")!;

		SearchRequestBuilder.AddTextFields(dsl);

		dsl.ToJsonString().Should().Be("""{"size":10}""");
	}

	[Test]
	public async Task A_line_is_answered_with_its_id_the_index_and_the_request()
	{
		using var builder = NewBuilder();

		var answer = JsonNode.Parse(
			await SearchCommands.AnswerAsync(
				builder,
				"""{"v":1,"id":3,"query":"fleet","size":5,"params":{}}""",
				"full",
				text: false,
				default
			)
		)!.AsObject();

		answer["id"]!.GetValue<int>().Should().Be(3);
		answer["index"]!.GetValue<string>().Should().StartWith("docs-assembler");
		answer["dsl"]!["size"]!.GetValue<int>().Should().Be(5);
		answer.ContainsKey("error").Should().BeFalse();
	}

	[Test]
	public async Task A_line_param_overrides_the_path_and_text()
	{
		using var builder = NewBuilder();

		var answer = JsonNode.Parse(
			await SearchCommands.AnswerAsync(
				builder,
				"""{"id":1,"query":"fleet","size":5,"params":{"path":"navigation","text":"true"}}""",
				"full",
				text: false,
				default
			)
		)!.AsObject();

		answer["dsl"]!.AsObject().ContainsKey("query").Should().BeTrue();
		answer["dsl"]!["_source"]!["includes"]!.ToJsonString().Should().Contain("body");
	}

	[Test]
	[Arguments("""{"id":9,"size":5}""", "needs a query")]
	[Arguments("""{"id":9,"query":"x","params":{"path":"nope"}}""", "full, navigation or api")]
	[Arguments("not json", "not")]
	public async Task A_bad_line_is_an_error_line_that_keeps_its_id_so_one_query_does_not_end_the_process(string line, string message)
	{
		using var builder = NewBuilder();

		var answer = JsonNode.Parse(await SearchCommands.AnswerAsync(builder, line, "full", text: false, default))!.AsObject();

		answer.ContainsKey("dsl").Should().BeFalse();
		answer["error"]!.GetValue<string>().Should().Contain(message);
		if (line.Contains("\"id\":9", StringComparison.Ordinal))
			answer["id"]!.GetValue<int>().Should().Be(9);
	}

	[Test]
	public async Task The_navigation_path_returns_its_typo_retry_and_the_full_path_has_none()
	{
		using var builder = NewBuilder();

		var navigation = await builder.BuildAsync(SearchRequestBuilder.Navigation, "elasticsarch", 10, includeText: false);
		var full = await builder.BuildAsync(SearchRequestBuilder.Full, "elasticsarch", 10, includeText: false);

		navigation.Retries.Should().NotBeEmpty();
		navigation.Retries[0].ToJsonString().Should().NotBe(navigation.Dsl.ToJsonString());
		full.Retries.Should().BeEmpty();
	}

	[Test]
	public async Task The_answer_line_lists_the_retries_and_leaves_them_out_when_there_are_none()
	{
		using var builder = NewBuilder();

		var navigation = JsonNode.Parse(
			await SearchCommands.AnswerAsync(
				builder,
				"""{"id":1,"query":"fleet","params":{"path":"navigation"}}""",
				"full",
				text: false,
				default
			)
		)!.AsObject();
		var full = JsonNode.Parse(
			await SearchCommands.AnswerAsync(builder, """{"id":2,"query":"fleet"}""", "full", text: false, default)
		)!.AsObject();

		navigation["retries"]!.AsArray().Should().NotBeEmpty();
		full.ContainsKey("retries").Should().BeFalse();
	}
}
