// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using AwesomeAssertions;
using Elastic.ApiExplorer._Partials.Layout;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Operations;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Site.FileProviders;
using Microsoft.AspNetCore.Html;
using Microsoft.OpenApi;
using RazorSlices;

namespace Elastic.ApiExplorer.Tests.Operations;

public class ExampleScenarioTests
{
	private const string IndexBody = /*lang=json,strict*/ """{"message":"GET /search HTTP/1.1 200 1070000"}""";

	[Test]
	public void BuildExampleScenarios_MergesRequestAndResponseByTitle()
	{
		var request = new ExampleDisplay("Multimodal", null, /*lang=json,strict*/ """{"input":[{"type":"image"}]}""", null);
		var response = new ExampleDisplay("Multimodal", null, /*lang=json,strict*/ """{"embeddings":[]}""", null);

		var scenarios = OperationPageModel.BuildExampleScenarios([request], [response], []);

		scenarios.Should().ContainSingle();
		scenarios[0].Title.Should().Be("Multimodal");
		scenarios[0].RequestJson.Should().Contain("image");
		scenarios[0].Responses.Should().ContainSingle();
		scenarios[0].Responses[0].Examples[0].JsonValue.Should().Contain("embeddings");
	}

	[Test]
	public void BuildExampleScenarios_SuffixedSamplesJoinTheExampleOfTheSameTitle()
	{
		var first = new ExampleDisplay("A simple term search", null, /*lang=json,strict*/ """{"query":{"term":{"a":1}}}""", null);
		var second = new ExampleDisplay("A point in time search", null, /*lang=json,strict*/ """{"pit":{"id":"x"}}""", null);
		CodeSample[] samples =
		[
			new("Console", "GET /_search\n{\"query\":{\"term\":{\"a\":1}}}", "language-console"),
			new("Python", "first()", "language-python"),
			new("Console", "POST /_search\n{\"pit\":{\"id\":\"x\"}}", "language-console") { Scenario = "A point in time search" },
			new("Python", "second()", "language-python") { Scenario = "A point in time search" }
		];

		var scenarios = OperationPageModel.BuildExampleScenarios([first, second], [], samples);

		scenarios.Select(s => s.Title).Should().Equal("A simple term search", "A point in time search");
		scenarios[0].CodeSamples.Select(c => c.Source).Should().Contain("first()");
		scenarios[1].RequestJson.Should().Contain("pit");
		scenarios[1].CodeSamples.Select(c => c.Source).Should().Contain("second()");
		scenarios[1].CodeSamplesIncludeRequest.Should().BeTrue();
	}

	[Test]
	public void BuildExampleScenarios_LabelledSampleBecomesItsOwnExampleSharingTheResponses()
	{
		var response = new ExampleDisplay("Listing", null, /*lang=json,strict*/ """{"results":[]}""", null);
		CodeSample[] samples =
		[
			new("Console", "GET kbn://api/x?page=1", "language-console"),
			new("curl", "curl \"$URL/x?page=1\"", "language-curl"),
			new("curl", "curl \"$URL/x?pinned=true\"", "language-curl") { ExampleTitle = "Filter to pinned conversations" }
		];

		var scenarios = OperationPageModel.BuildExampleScenarios([], [response], samples);

		scenarios.Select(s => s.Title).Should().Equal("Listing", "Filter to pinned conversations");
		scenarios[0].CodeSamples.Select(c => c.Language).Should().Equal("Console", "curl");
		scenarios[1].CodeSamples.Should().ContainSingle().Which.Source.Should().Contain("pinned=true");
		scenarios[1].Responses.Should().HaveCount(scenarios[0].Responses.Count);
	}

	[Test]
	public void BuildExampleScenarios_ResponseOnlyExamplesThatSamplesName_KeepTheirOwnResponses()
	{
		// A GET has no request examples; its samples, one per example, are what tells the examples apart.
		ExampleDisplay[] responses =
		[
			new("Search an API", null, /*lang=json,strict*/ """{"results":["search"]}""", null, "200"),
			new("Look up an endpoint", null, /*lang=json,strict*/ """{"results":["endpoint"]}""", null, "200"),
			new("List a group", null, /*lang=json,strict*/ """{"results":["group"]}""", null, "200")
		];
		CodeSample[] samples =
		[
			new("curl", "curl '/x?q=health'", "language-curl") { ExampleTitle = "Search an API" },
			new("curl", "curl '/x?endpoint=GET%20/_cluster/health'", "language-curl") { ExampleTitle = "Look up an endpoint" },
			new("curl", "curl '/x?group=Cluster'", "language-curl") { ExampleTitle = "List a group" }
		];

		var scenarios = OperationPageModel.BuildExampleScenarios([], responses, samples);

		scenarios.Select(s => s.Title).Should().Equal("Search an API", "Look up an endpoint", "List a group");
		scenarios
			.Select(s => s.Responses.Should().ContainSingle().Subject.Examples.Should().ContainSingle().Subject.JsonValue)
			.Should()
			.Equal("""{"results":["search"]}""", """{"results":["endpoint"]}""", """{"results":["group"]}""");
		scenarios
			.Select(s => s.CodeSamples.Should().ContainSingle().Subject.Source)
			.Should()
			.Equal("curl '/x?q=health'", "curl '/x?endpoint=GET%20/_cluster/health'", "curl '/x?group=Cluster'");
	}

	[Test]
	public void BuildExampleScenarios_ResponseOnlyExamplesThatSamplesName_ShareTheUnnamedErrorStatuses()
	{
		ExampleDisplay[] responses =
		[
			new("Search an API", null, /*lang=json,strict*/ """{"results":["search"]}""", null, "200"),
			new("Look up an endpoint", null, /*lang=json,strict*/ """{"results":["endpoint"]}""", null, "200"),
			new("400", null, /*lang=json,strict*/ """{"status":400}""", null, "400"),
			new("404", null, /*lang=json,strict*/ """{"status":404}""", null, "404")
		];
		CodeSample[] samples =
		[
			new("curl", "curl '/x?q=health'", "language-curl") { ExampleTitle = "Search an API" },
			new("curl", "curl '/x?endpoint=GET%20/_cluster/health'", "language-curl") { ExampleTitle = "Look up an endpoint" }
		];

		var scenarios = OperationPageModel.BuildExampleScenarios([], responses, samples);

		scenarios.Select(s => s.Title).Should().Equal("Search an API", "Look up an endpoint");
		scenarios
			.Select(s => s.Responses.Single(r => r.StatusCode == "200").Examples.Should().ContainSingle().Subject.JsonValue)
			.Should()
			.Equal("""{"results":["search"]}""", """{"results":["endpoint"]}""");
		scenarios.Should().AllSatisfy(s => s.Responses.Select(r => r.StatusCode).Should().Equal("200", "400", "404"));
	}

	[Test]
	public void BuildExampleScenarios_ResponseOnlyExamplesNoSampleNames_ShowAsOneExample()
	{
		ExampleDisplay[] responses =
		[
			new("First", null, /*lang=json,strict*/ """{"r":1}""", null, "200"),
			new("Second", null, /*lang=json,strict*/ """{"r":2}""", null, "200")
		];
		CodeSample[] samples = [new("curl", "curl '/x'", "language-curl")];

		var scenarios = OperationPageModel.BuildExampleScenarios([], responses, samples);

		scenarios.Should().ContainSingle();
	}

	[Test]
	public void BuildExampleScenarios_SuffixMatchesTheHumanizedKeyOfAnExampleWithoutSummary()
	{
		var first = new ExampleDisplay("First", null, /*lang=json,strict*/ """{"a":1}""", null);
		var second = new ExampleDisplay(
			OperationPageModel.HumanizeExampleKey("secondRequest"),
			null, /*lang=json,strict*/
			"""{"b":2}""",
			null
		);
		CodeSample[] samples =
		[
			new("Console", "GET /_x\n{\"a\":1}", "language-console"),
			new("Console", "GET /_x\n{\"b\":2}", "language-console") { Scenario = "secondRequest" }
		];

		var scenarios = OperationPageModel.BuildExampleScenarios([first, second], [], samples);

		scenarios.Should().HaveCount(2);
		scenarios[1].CodeSamples.Should().ContainSingle();
	}

	[Test]
	public void BuildExampleScenarios_SuffixedSamplesOfAnotherTitleStillBecomeTheirOwnExample()
	{
		var first = new ExampleDisplay("First", null, /*lang=json,strict*/ """{"a":1}""", null);
		CodeSample[] samples =
		[
			new("Console", "GET /_x\n{\"a\":1}", "language-console"),
			new("Console", "GET /_x?y=1", "language-console") { Scenario = "Another" }
		];

		var scenarios = OperationPageModel.BuildExampleScenarios([first], [], samples);

		scenarios.Select(s => s.Title).Should().Equal("First", "Another");
	}

	[Test]
	public void BuildExampleScenarios_SuffixedSamplesBecomeTheirOwnExamples()
	{
		var ok = new ExampleDisplay("searchDashboardsResponse", null, /*lang=json,strict*/ """{"items":[]}""", null, "200");
		CodeSample[] samples =
		[
			new("Console", "GET kbn:/api/dashboards", "language-console"),
			new("curl", "curl ...", "language-curl"),
			new("Console", "GET kbn:/api/dashboards?tag_names=a", "language-console") { Scenario = "tag_names" },
			new("curl", "curl ...?tag_names=a", "language-curl") { Scenario = "tag_names" },
			new("curl", "curl ...?excluded_tag_names=b", "language-curl") { Scenario = "excluded_tag_names" }
		];

		var scenarios = OperationPageModel.BuildExampleScenarios([], [ok], samples);

		scenarios.Select(s => s.Title).Should().Equal("searchDashboardsResponse", "Tag names", "Excluded tag names");
		scenarios[0].CodeSamples.Should().HaveCount(2);
		scenarios[1].CodeSamples.Select(c => c.Language).Should().Equal("Console", "curl");
		scenarios[2].CodeSamples.Should().ContainSingle();
		scenarios.Should().AllSatisfy(s => s.Responses.Select(r => r.StatusCode).Should().Equal("200"));
		scenarios.Select(s => s.TabId).Should().OnlyHaveUniqueItems();
	}

	[Test]
	public void BuildExampleScenarios_GroupsResponsesByStatusCode()
	{
		var ok = new ExampleDisplay("Create", null, /*lang=json,strict*/ """{"ok":true}""", null, "200");
		var bad = new ExampleDisplay("Create", null, /*lang=json,strict*/ """{"error":"bad"}""", null, "400");

		var scenarios = OperationPageModel.BuildExampleScenarios([], [ok, bad], []);

		scenarios.Should().ContainSingle();
		scenarios[0].Responses.Select(r => r.StatusCode).Should().Equal("200", "400");
		scenarios[0].Responses[0].Examples[0].JsonValue.Should().Contain("ok");
		scenarios[0].Responses[1].Examples[0].JsonValue.Should().Contain("error");
	}

	[Test]
	public void BuildExampleScenarios_SharesUnmatchedErrorResponsesAcrossRequestScenarios()
	{
		var ipRequest = new ExampleDisplay("ip", null, /*lang=json,strict*/ """{"type":"ip"}""", null);
		var keywordRequest = new ExampleDisplay("keyword", null, /*lang=json,strict*/ """{"type":"keyword"}""", null);
		var ipOk = new ExampleDisplay("ip", null, /*lang=json,strict*/ """{"id":"1"}""", null, "200");
		var keywordOk = new ExampleDisplay("keyword", null, /*lang=json,strict*/ """{"id":"2"}""", null, "200");
		var badRequest = new ExampleDisplay("badRequest", null, /*lang=json,strict*/ """{"error":"bad"}""", null, "400");
		var unauthorized = new ExampleDisplay("unauthorized", null, /*lang=json,strict*/ """{"error":"auth"}""", null, "401");

		var scenarios = OperationPageModel.BuildExampleScenarios(
			[ipRequest, keywordRequest],
			[ipOk, keywordOk, badRequest, unauthorized],
			[]
		);

		scenarios.Should().HaveCount(2);
		scenarios.Select(s => s.Title).Should().Equal("ip", "keyword");
		scenarios[0].Responses.Select(r => r.StatusCode).Should().Equal("200", "400", "401");
		scenarios[0].Responses[0].Examples[0].JsonValue.Should().Contain("\"id\":\"1\"");
		scenarios[1].Responses.Select(r => r.StatusCode).Should().Equal("200", "400", "401");
		scenarios[1].Responses[0].Examples[0].JsonValue.Should().Contain("\"id\":\"2\"");
		scenarios[0].Responses[1].Examples[0].JsonValue.Should().Contain("bad");
		scenarios[1].Responses[1].Examples[0].JsonValue.Should().Contain("bad");
	}

	[Test]
	public void BuildExampleScenarios_SharedResponseDoesNotOverwriteScenarioStatus()
	{
		var request = new ExampleDisplay("ip", null, /*lang=json,strict*/ """{"type":"ip"}""", null);
		var ok = new ExampleDisplay("ip", null, /*lang=json,strict*/ """{"id":"scenario"}""", null, "200");
		var sharedOk = new ExampleDisplay("genericOk", null, /*lang=json,strict*/ """{"id":"shared"}""", null, "200");

		var scenarios = OperationPageModel.BuildExampleScenarios([request], [ok, sharedOk], []);

		scenarios.Should().ContainSingle();
		scenarios[0].Responses.Should().ContainSingle();
		scenarios[0].Responses[0].Examples[0].JsonValue.Should().Contain("scenario");
	}

	[Test]
	public void BuildExampleScenarios_CollapsesResponseOnlyNamedStatusesIntoOneScenario()
	{
		var bad = new ExampleDisplay("badRequest", null, /*lang=json,strict*/ """{"error":"bad"}""", null, "400");
		var unauthorized = new ExampleDisplay("unauthorized", null, /*lang=json,strict*/ """{"error":"auth"}""", null, "401");

		var scenarios = OperationPageModel.BuildExampleScenarios([], [bad, unauthorized], []);

		scenarios.Should().ContainSingle();
		scenarios[0].Responses.Select(r => r.StatusCode).Should().Equal("400", "401");
	}

	[Test]
	public void BuildExampleScenarios_AttachesCodeSamplesToMatchingRequestBody()
	{
		var multimodal = new ExampleDisplay(
			"Multimodal embedding task",
			null,
			/*lang=json,strict*/
			"""{"input":[{"content":{"type":"image"}}]}""",
			null
		);
		var textOnly = new ExampleDisplay(
			"Text-only embedding task",
			null,
			/*lang=json,strict*/
			"""{"input":["The first text","The second text"]}""",
			null
		);
		var console = new CodeSample(
			"Console",
			"""
			POST _inference/embedding/my-endpoint
			{"input":[{"content":{"type":"image"}}]}
			""",
			"language-console"
		);
		var python = new CodeSample("Python", "client.inference()", "language-python");

		var scenarios = OperationPageModel.BuildExampleScenarios([multimodal, textOnly], [], [console, python]);

		scenarios.Should().HaveCount(2);
		scenarios[0].CodeSamples.Should().HaveCount(2);
		scenarios[1].CodeSamples.Should().BeEmpty();
		scenarios[0].ShowRequest.Should().BeFalse();
		scenarios[1].ShowRequest.Should().BeTrue();
	}

	[Test]
	public void BuildExampleScenarios_CodeSamplesWithDifferentBody_BecomeTheirOwnExample()
	{
		var request = new ExampleDisplay("createAgentRequestExample", null, /*lang=json,strict*/ """{"id":"created-agent-id"}""", null);
		var console = new CodeSample(
			"Console",
			"""
			POST kbn://api/agent_builder/agents
			{"id":"new-agent-id"}
			""",
			"language-console"
		);

		var scenarios = OperationPageModel.BuildExampleScenarios([request], [], [console]);

		scenarios.Select(static s => s.Title).Should().Equal("Example", "createAgentRequestExample");
		scenarios[0].CodeSamples.Should().ContainSingle();
		scenarios[1].CodeSamples.Should().BeEmpty();
		scenarios[1].ShowRequest.Should().BeTrue();
	}

	[Test]
	public void BuildExampleScenarios_SyntheticCurlWithoutBody_KeepsRequestExampleVisible()
	{
		var request = new ExampleDisplay("default", null, /*lang=json,strict*/ """{"name":"x"}""", null);
		var curl = new CodeSample("curl", "curl -X POST \"${KIBANA_URL}/api/things\"", "language-bash");

		var scenarios = OperationPageModel.BuildExampleScenarios([request], [], [curl]);

		scenarios[0].ShowRequest.Should().BeTrue();
	}

	[Test]
	public void BuildExampleScenarios_CodeSamplesOnly_CreatesSingleScenario()
	{
		var samples = new[] { new CodeSample("Console", "GET /_search", "language-console") };

		var scenarios = OperationPageModel.BuildExampleScenarios([], [], samples);

		scenarios.Should().ContainSingle();
		scenarios[0].Title.Should().Be("Examples");
		scenarios[0].CodeSamples.Should().Equal(samples);
	}

	[Test]
	public void EnsureResponseTabs_FillsStatusTabsWhenScenariosHaveNoResponses()
	{
		var samples = new[] { new CodeSample("Console", "DELETE /api/dashboards/{id}", "language-console") };
		var scenarios = OperationPageModel.BuildExampleScenarios([], [], samples);
		var responses = new OpenApiResponses
		{
			["200"] = new OpenApiResponse { Description = "deleted" },
			["404"] = new OpenApiResponse
			{
				Description = "not found",
				Content = new Dictionary<string, IOpenApiMediaType>
				{
					["application/json"] = new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.Object } }
				}
			}
		};

		var withTabs = OperationPageModel.EnsureResponseTabs(scenarios, responses);

		withTabs.Should().ContainSingle();
		withTabs[0].Responses.Select(r => r.StatusCode).Should().Equal("200", "404");
		withTabs[0].Responses[0].IsNoBody.Should().BeTrue();
		withTabs[0].Responses[0].Examples.Should().BeEmpty();
		withTabs[0].Responses[1].IsNoBody.Should().BeFalse();
		withTabs[0].ShowResponse.Should().BeTrue();
		withTabs[0].Responses.Select(r => r.StatusDescription).Should().Equal("deleted", "not found");
	}

	[Test]
	public void EnsureResponseTabs_StatusDescriptionWithInlineCode_DropsTheBackticksForTheTooltip()
	{
		var samples = new[] { new CodeSample("Console", "GET /_cat/master", "language-console") };
		var scenarios = OperationPageModel.BuildExampleScenarios([], [], samples);
		var responses = new OpenApiResponses { ["200"] = new OpenApiResponse { Description = "Run `GET /_cat/master?v=true` to see" } };

		var withTabs = OperationPageModel.EnsureResponseTabs(scenarios, responses);

		withTabs[0].Responses[0].StatusDescription.Should().Be("Run GET /_cat/master?v=true to see");
	}

	[Test]
	public void BuildExampleScenarios_ResponseOnlyDescription_StaysOnTheResponse()
	{
		var response = new ExampleDisplay("Get response", new HtmlString("<p>A successful response.</p>"), "{}", null, "200");

		var scenarios = OperationPageModel.BuildExampleScenarios([], [response], []);

		scenarios.Should().ContainSingle();
		scenarios[0].RequestDescriptionHtml.Should().BeNull();
		scenarios[0].Responses.Should().ContainSingle().Which.DescriptionHtml!.Value!.ToString().Should().Contain("A successful response.");
	}

	[Test]
	public void BuildExampleScenarios_RequestAndResponseOfOneExample_KeepTheirOwnDescriptions()
	{
		var request = new ExampleDisplay("Term", new HtmlString("<p>Searches by term.</p>"), "{}", null);
		var ok = new ExampleDisplay("Term", new HtmlString("<p>Returns the hit.</p>"), "{}", null, "200");
		var missing = new ExampleDisplay("Not found", new HtmlString("<p>No such index.</p>"), "{}", null, "404");

		var scenarios = OperationPageModel.BuildExampleScenarios([request], [ok, missing], []);

		scenarios.Should().ContainSingle();
		scenarios[0].RequestDescriptionHtml!.Value!.ToString().Should().Contain("Searches by term.");
		scenarios[0]
			.Responses
			.Select(r => r.DescriptionHtml!.Value!.ToString())
			.Should()
			.Equal("<p>Returns the hit.</p>", "<p>No such index.</p>");
	}

	[Test]
	public async Task Create_ResponseExampleAndStatusDescriptions_LandOnTheirResponse()
	{
		var page = await CreatePage(ResponseDescriptionsSpec);

		var scenario = page.Scenarios.Should().ContainSingle().Which;
		scenario.RequestDescriptionHtml.Should().BeNull();
		var ok = scenario.Responses.Single(static r => r.StatusCode == "200");
		ok.DescriptionHtml!.Value!.ToString().Should().Contain("A successful response from");
		ok.StatusDescription.Should().Be("Analytics collection found");
		scenario.Responses.Single(static r => r.StatusCode == "404").StatusDescription.Should().Be("No such collection");
	}

	[Test]
	public void EnsureResponseTabs_DoesNotReplaceExistingResponseExamples()
	{
		var ok = new ExampleDisplay("Create", null, /*lang=json,strict*/ """{"ok":true}""", null, "200");
		var scenarios = OperationPageModel.BuildExampleScenarios([], [ok], []);
		var responses = new OpenApiResponses
		{
			["200"] = new OpenApiResponse { Description = "ok" },
			["400"] = new OpenApiResponse { Description = "bad" }
		};

		var withTabs = OperationPageModel.EnsureResponseTabs(scenarios, responses);

		withTabs.Should().ContainSingle();
		withTabs[0].Responses.Select(r => r.StatusCode).Should().Equal("200", "400");
		withTabs[0].Responses[0].Examples[0].JsonValue.Should().Contain("ok");
	}

	[Test]
	public void BuildExampleScenarios_PreservesRequestOrderAsScenarioTabs()
	{
		var a = new ExampleDisplay("Alpha", new HtmlString("a"), "{}", null);
		var b = new ExampleDisplay("Beta", null, "{}", null);

		var scenarios = OperationPageModel.BuildExampleScenarios([a, b], [], []);

		scenarios.Select(s => s.Title).Should().Equal("Alpha", "Beta");
		scenarios[0].RequestDescriptionHtml.Should().NotBeNull();
	}

	[Test]
	public void WithOperationIdentity_StampsMethodAndRouteOnEveryScenario()
	{
		var scenarios = OperationPageModel.WithOperationIdentity(
			[
				new ExampleScenario { Title = "Match all", TabId = "match-all" },
				new ExampleScenario { Title = "Query string", TabId = "query-string" }
			],
			"get",
			"/_search"
		);

		scenarios.Should().AllSatisfy(s =>
		{
			s.HttpMethod.Should().Be("get");
			s.Route.Should().Be("/_search");
		});
	}

	[Test]
	public async Task Create_BudgetSpec_Renders200ExampleAndOmitsEmptyResponse()
	{
		const string exampleBody = "{\n  \"id\": 432433423\n}";
		var page = await CreatePage(CreateBudgetSpec);
		var html = await _OperationExamplesPanel.Create(new OperationExamplesPanelModel { Scenarios = page.Scenarios }).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		var responses = page.Scenarios.SelectMany(static s => s.Responses).ToArray();
		responses.Select(r => r.StatusCode).Should().Equal("200", "400");
		responses[1].IsNoBody.Should().BeTrue();
		responses[0].Examples[0].JsonValue?.ReplaceLineEndings("\n").Should().Be(exampleBody);
		html.Should().Contain("432433423");
		html.Should().Contain("No body");
		html.Should().Contain(">400</span>");
	}

	[Test]
	public async Task Create_ExampleDescriptions_AreKeptExactlyAsTheSpecWritesThem()
	{
		var page = await CreatePage(DescribedExamplesSpec);

		var term = page.Scenarios.Single(static s => s.Title == "A simple term search");
		var lead = page.Scenarios.Single(static s => s.Title == "A lead-in");
		// The test renderer leaves backticks alone; on the site they become <code>. The words must all be there.
		var termText = term.RequestDescriptionHtml!.Value!.ToString();
		termText.Should().Contain("Run ").And.Contain("GET /my-index-000001/_search?from=40&amp;size=20").And.Contain("to run a search.");
		var leadText = lead.RequestDescriptionHtml!.Value!.ToString();
		leadText.Should().Contain("A successful response from ").And.Contain("POST /x");
	}

	[Test]
	[Arguments("executeBuiltinEsqlToolRequest", "Execute builtin ES|QL tool")]
	[Arguments("executeBuiltinEsqlToolExample", "Execute builtin ES|QL tool")]
	[Arguments("SearchResponseExample1", "Search response example1")]
	[Arguments("Already readable", "Already readable")]
	public void HumanizeExampleKey_ReadsLikeATitle(string key, string expected) =>
		OperationPageModel.HumanizeExampleKey(key).Should().Be(expected);

	[Test]
	public void BuildExampleScenarios_SamplesMatchingNoExample_BecomeTheirOwnFirstExample()
	{
		var esql = new ExampleDisplay("Execute builtin ES|QL tool", null, /*lang=json,strict*/ """{"tool_id":"esql"}""", null);
		var samples = new[] { new CodeSample("Console", "POST kbn:/api/tools/_execute\n{\"tool_id\":\"search\"}", "language-console") };

		var scenarios = OperationPageModel.BuildExampleScenarios([esql], [], samples);

		scenarios.Select(static s => s.Title).Should().Equal("Example", "Execute builtin ES|QL tool");
		scenarios[0].CodeSamples.Should().ContainSingle();
		scenarios[1].CodeSamples.Should().BeEmpty();
	}

	[Test]
	public void BuildExampleScenarios_IdenticalBodies_PicksExampleWhoseRequestLineMatchesConsole()
	{
		var automatic = new ExampleDisplay("Automate document IDs", null, IndexBody, null) { RequestLine = ("POST", "my-index/_doc/") };
		var defined = new ExampleDisplay("Define document IDs", null, IndexBody, null) { RequestLine = ("PUT", "my-index/_doc/1") };
		var console = new CodeSample("Console", $"PUT my-index/_doc/1\n{IndexBody}", "language-console");

		var scenarios = OperationPageModel.BuildExampleScenarios([automatic, defined], [], [console]);

		scenarios.Select(static s => s.Title).Should().Equal("Automate document IDs", "Define document IDs");
		scenarios[0].CodeSamples.Should().BeEmpty();
		scenarios[1].CodeSamples.Should().ContainSingle();
		scenarios[1].ShowRequest.Should().BeFalse();
	}

	[Test]
	public void BuildExampleScenarios_IdenticalBodiesWithoutRequestLines_KeepsFirst()
	{
		var automatic = new ExampleDisplay("Automate document IDs", null, IndexBody, null);
		var defined = new ExampleDisplay("Define document IDs", null, IndexBody, null);
		var console = new CodeSample("Console", $"PUT my-index/_doc/1\n{IndexBody}", "language-console");

		var scenarios = OperationPageModel.BuildExampleScenarios([automatic, defined], [], [console]);

		scenarios[0].CodeSamples.Should().ContainSingle();
		scenarios[1].CodeSamples.Should().BeEmpty();
	}

	[Test]
	public void BuildExampleScenarios_IdenticalBodiesAndRoutes_TellsExamplesApartByQuery()
	{
		var ten = new ExampleDisplay("Ten hits", null, IndexBody, null) { RequestLine = ("GET", "/_search?size=10") };
		var hundred = new ExampleDisplay("Hundred hits", null, IndexBody, null) { RequestLine = ("GET", "/_search?size=100") };
		var console = new CodeSample("Console", $"GET /_search?size=100\n{IndexBody}", "language-console");

		var scenarios = OperationPageModel.BuildExampleScenarios([ten, hundred], [], [console]);

		scenarios[0].CodeSamples.Should().BeEmpty();
		scenarios[1].CodeSamples.Should().ContainSingle();
	}

	[Test]
	public void BuildExampleScenarios_ExactBodyBeatsEarlierContainedBody()
	{
		var inner = new ExampleDisplay("Inner", null, /*lang=json,strict*/ """{"a":1}""", null);
		var outer = new ExampleDisplay("Outer", null, /*lang=json,strict*/ """{"x":{"a":1}}""", null);
		var console = new CodeSample("Console", "POST /_things\n{\"x\":{\"a\":1}}", "language-console");

		var scenarios = OperationPageModel.BuildExampleScenarios([inner, outer], [], [console]);

		scenarios[0].CodeSamples.Should().BeEmpty();
		scenarios[1].CodeSamples.Should().ContainSingle();
	}

	[Test]
	public void GeneratedCodeSamples_JsonOnlyExample_GetsConsoleAndCurl()
	{
		var slicing = new ExampleScenario
		{
			Title = "Search slicing",
			TabId = "slicing",
			RequestJson = /*lang=json,strict*/ """{"slice":{"id":0}}""",
			RequestLine = ("GET", "/_search")
		};
		var spec = new[]
		{
			new CodeSample("Console", "GET /my-index/_search\n{}", "language-console"),
			new CodeSample(
				"curl",
				"curl -X GET -H \"Authorization: ApiKey $ELASTIC_API_KEY\" -d '{}' \"${ELASTICSEARCH_URL}/my-index/_search\"",
				"language-curl"
			)
		};
		// The path lists GET beside its dominant POST, so the Run line's GET becomes POST.
		var endpoint = OperationEndpoint.FromVariants(
			[new EndpointVariant("post", "/_search"), new EndpointVariant("get", "/_search")],
			"/_search"
		);

		var filled = GeneratedCodeSamples.Fill([slicing], spec, endpoint, "");

		var samples = filled.Single().CodeSamples;
		samples.Select(static s => s.Language).Should().Equal("Console", "curl");
		samples.Should().OnlyContain(static s => s.Generated);
		samples[0].Source.Should().Be("POST /_search\n{\"slice\":{\"id\":0}}");
		samples[1]
			.Source
			.Should()
			.Be("curl -X POST -H \"Authorization: ApiKey $ELASTIC_API_KEY\" -d '{\"slice\":{\"id\":0}}' \"${ELASTICSEARCH_URL}/_search\"");
		filled.Single().CodeSamplesIncludeRequest.Should().BeTrue();
	}

	[Test]
	public void GeneratedCodeSamples_CurlWithALiteralHost_IsReusedToo()
	{
		var scenario = new ExampleScenario { Title = "Slicing", TabId = "slicing", RequestJson = "{}", RequestLine = ("POST", "/_search") };
		var spec = new[]
		{
			new CodeSample(
				"curl",
				"curl -X GET -H \"kbn-xsrf: true\" -d '{}' \"https://localhost:9200/my-index/_search?size=1\"",
				"language-curl"
			)
		};
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/_search")], "/_search");

		var curl = GeneratedCodeSamples.Fill([scenario], spec, endpoint, "").Single().CodeSamples.Single(static s => s.IsCurl);

		curl.Source.Should().Be("curl -X POST -H \"kbn-xsrf: true\" -d '{}' \"https://localhost:9200/_search\"");
	}

	[Test]
	public void GeneratedCodeSamples_ExampleOfAnotherContentType_GetsNoCurlFromTheJsonTemplate()
	{
		var scenario = new ExampleScenario
		{
			Title = "Plain text",
			TabId = "plain-text",
			RequestJson = "hello",
			RequestLine = ("POST", "/_x"),
			MediaType = "text/plain"
		};
		var spec = new[]
		{
			new CodeSample(
				"curl",
				"curl -X POST -H \"Content-Type: application/json\" -d '{}' \"${ELASTICSEARCH_URL}/_x\"",
				"language-curl"
			)
		};
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/_x")], "/_x");

		var samples = GeneratedCodeSamples.Fill([scenario], spec, endpoint, "").Single().CodeSamples;

		samples.Select(static s => s.Language).Should().Equal("Console");
	}

	[Test]
	[Arguments("application/json; charset=utf-8")]
	[Arguments("application/problem+json; charset=utf-8")]
	[Arguments("APPLICATION/JSON")]
	public void GeneratedCodeSamples_JsonExampleWithMediaTypeParameters_StillGetsCurl(string mediaType)
	{
		var scenario = new ExampleScenario
		{
			Title = "Json",
			TabId = "json",
			RequestJson = "{}",
			RequestLine = ("POST", "/_x"),
			MediaType = mediaType
		};
		var spec = new[]
		{
			new CodeSample(
				"curl",
				"curl -X POST -H \"Content-Type: application/json\" -d '{}' \"${ELASTICSEARCH_URL}/_x\"",
				"language-curl"
			)
		};
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/_x")], "/_x");

		var samples = GeneratedCodeSamples.Fill([scenario], spec, endpoint, "").Single().CodeSamples;

		samples.Select(static s => s.Language).Should().Equal("Console", "curl");
	}

	[Test]
	public void GeneratedCodeSamples_RequestLineMethodNotOnTheRow_IsKept()
	{
		var slicing = new ExampleScenario { Title = "Slicing", TabId = "slicing", RequestJson = "{}", RequestLine = ("GET", "/_search") };
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/_search")], "/_search");

		var console = GeneratedCodeSamples.Fill([slicing], [], endpoint, "").Single().CodeSamples.Single();

		console.Source.Should().StartWith("GET /_search\n");
	}

	[Test]
	public void GeneratedCodeSamples_CopiedCurlKeepsItsQueryCredential()
	{
		var scenario = new ExampleScenario
		{
			Title = "Other",
			TabId = "other",
			RequestJson = "{}",
			RequestLine = ("POST", "/things?size=1")
		};
		var spec = new List<CodeSample>
		{
			new("curl", "curl -X POST \"https://api.example.test/things?key=${API_KEY}\" -d '{\"a\":1}'", "language-curl")
		};
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/things")], "/things");

		var curl = GeneratedCodeSamples.Fill([scenario], spec, endpoint, productConsolePrefix: null).Single().CodeSamples.Single();

		curl.Source.Should().Contain("\"https://api.example.test/things?size=1&key=${API_KEY}\"");
	}

	[Test]
	public void GeneratedCodeSamples_CopiedCurlNamesAPlaceholderAfterItsParameter()
	{
		var scenario = new ExampleScenario { Title = "One", TabId = "one", RequestJson = "{}", RequestLine = ("PUT", "/things/{id}") };
		var spec = new List<CodeSample> { new("curl", "curl -X POST \"https://api.example.test/things\" -d '{\"a\":1}'", "language-curl") };
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("put", "/things/{id}")], "/things/{id}");

		var curl = GeneratedCodeSamples.Fill([scenario], spec, endpoint, productConsolePrefix: null).Single().CodeSamples.Single();

		curl.Source.Should().StartWith("curl -X PUT \"https://api.example.test/things/${ID}\"");
	}

	[Test]
	public void GeneratedCodeSamples_CopiedCurlKeepsAFilledRoute()
	{
		var scenario = new ExampleScenario { Title = "One", TabId = "one", RequestJson = "{}", RequestLine = ("PUT", "/things/1") };
		var spec = new List<CodeSample> { new("curl", "curl -X POST \"https://api.example.test/things\" -d '{\"a\":1}'", "language-curl") };
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("put", "/things/{id}")], "/things/{id}");

		var curl = GeneratedCodeSamples.Fill([scenario], spec, endpoint, productConsolePrefix: null).Single().CodeSamples.Single();

		curl.Source.Should().StartWith("curl -X PUT \"https://api.example.test/things/1\"");
	}

	[Test]
	public void GeneratedCodeSamples_CopiedCurlKeepsAnUnbracedQueryCredential()
	{
		var scenario = new ExampleScenario
		{
			Title = "Other",
			TabId = "other",
			RequestJson = "{}",
			RequestLine = ("POST", "/things?size=1")
		};
		var spec = new List<CodeSample>
		{
			new("curl", "curl -X POST \"https://api.example.test/things?key=$API_KEY\" -d '{\"a\":1}'", "language-curl")
		};
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/things")], "/things");

		var curl = GeneratedCodeSamples.Fill([scenario], spec, endpoint, productConsolePrefix: null).Single().CodeSamples.Single();

		curl.Source.Should().Contain("\"https://api.example.test/things?size=1&key=$API_KEY\"");
	}

	[Test]
	public void GeneratedCodeSamples_CopiedCurlLeavesItsOtherQueryVariablesBehind()
	{
		var scenario = new ExampleScenario
		{
			Title = "Other",
			TabId = "other",
			RequestJson = "{}",
			RequestLine = ("POST", "/things?size=1")
		};
		var spec = new List<CodeSample>
		{
			new("curl", "curl -X POST \"https://api.example.test/things?size=$SIZE&key=${API_KEY}\" -d '{\"a\":1}'", "language-curl")
		};
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/things")], "/things");

		var curl = GeneratedCodeSamples.Fill([scenario], spec, endpoint, productConsolePrefix: null).Single().CodeSamples.Single();

		curl.Source.Should().Contain("\"https://api.example.test/things?size=1&key=${API_KEY}\"");
		curl.Source.Should().NotContain("$SIZE");
	}

	[Test]
	public void GeneratedCodeSamples_WhereConsoleCannotRun_KeepsTheCurlOnly()
	{
		var scenario = new ExampleScenario { Title = "Index", TabId = "index", RequestJson = "{}" };
		var spec = new List<CodeSample> { new("curl", "curl -X POST -d '{\"a\":1}' \"https://api.example.test/things\"", "language-curl") };
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/things")], "/things");

		var samples = GeneratedCodeSamples.Fill([scenario], spec, endpoint, productConsolePrefix: null).Single().CodeSamples;

		samples.Should().ContainSingle().Which.IsCurl.Should().BeTrue();
	}

	[Test]
	public void GeneratedCodeSamples_WhereConsoleCannotRunAndNoCurl_LeavesTheRequestInItsOwnBlock()
	{
		var scenario = new ExampleScenario { Title = "Index", TabId = "index", RequestJson = "{}" };
		var endpoint = OperationEndpoint.FromVariants([new EndpointVariant("post", "/things")], "/things");

		var filled = GeneratedCodeSamples.Fill([scenario], [], endpoint, productConsolePrefix: null).Single();

		filled.CodeSamples.Should().BeEmpty();
		filled.ShowRequest.Should().BeTrue();
	}

	[Test]
	public void GeneratedCodeSamples_RequestLineOnAlsoMethod_FollowsTheDominantMethod()
	{
		var scenario = new ExampleScenario
		{
			Title = "Index",
			TabId = "index",
			RequestJson = "{}",
			RequestLine = ("GET", "/my-index-000001/_search?from=40")
		};
		var endpoint = OperationEndpoint.FromVariants(
			[
				new EndpointVariant("post", "/{index}/_search"),
				new EndpointVariant("get", "/{index}/_search"),
				new EndpointVariant("post", "/_search")
			],
			"/{index}/_search"
		);

		var console = GeneratedCodeSamples.Fill([scenario], [], endpoint, "").Single().CodeSamples.Single();

		console.Source.Should().StartWith("POST /my-index-000001/_search?from=40\n");
	}

	[Test]
	public void GeneratedCodeSamples_KibanaExample_KeepsTheKbnPrefixAndUsesTheShortestRoute()
	{
		var esql = new ExampleScenario { Title = "ES|QL", TabId = "esql", RequestJson = /*lang=json,strict*/ """{"tool_id":"esql"}""" };
		var spec = new[] { new CodeSample("Console", "POST kbn:/api/agent_builder/tools/_execute\n{}", "language-console") };
		var endpoint = OperationEndpoint.FromVariants(
			[
				new EndpointVariant("post", "/api/agent_builder/tools/_execute"),
				new EndpointVariant("post", "/s/{space_id}/api/agent_builder/tools/_execute")
			],
			"/api/agent_builder/tools/_execute"
		);

		var console = GeneratedCodeSamples.Fill([esql], spec, endpoint, "").Single().CodeSamples.Single();

		console.Source.Should().StartWith("POST kbn:/api/agent_builder/tools/_execute\n");
	}

	[Test]
	public void ParseRequestLine_ReadsTheRunInstruction()
	{
		GeneratedCodeSamples
			.ParseRequestLine("Run `GET /my-index-000001/_search?from=40&size=20` to run a search.")
			.Should()
			.Be(("GET", "/my-index-000001/_search?from=40&size=20"));
		GeneratedCodeSamples.ParseRequestLine("Returns documents.").Should().BeNull();
	}

	[Test]
	public async Task Create_ResponseSchemaWithoutExample_GeneratesBody()
	{
		var spec = CreateBudgetSpec.Replace(
			"\"example\": { \"id\": 432433423 }",
			"\"schema\": { \"type\": \"object\", \"properties\": { \"state\": { \"type\": \"string\", \"enum\": [\"trial\", \"active\"] } } }",
			StringComparison.Ordinal
		);
		var page = await CreatePage(spec);

		page.ResponseExamples.Should().ContainSingle();
		OperationPageModel.Compact(page.ResponseExamples[0].JsonValue!).Should().Be("""{"state":"trial"}""");
	}

	[Test]
	public void MapResponseExamples_MultipleMedia_PreserveExplicitAndGenerateMissingBodies()
	{
		var responses = new OpenApiResponses
		{
			["200"] = new OpenApiResponse
			{
				Description = "ok",
				Content = new Dictionary<string, IOpenApiMediaType>
				{
					["application/json"] = new OpenApiMediaType
					{
						Example = System.Text.Json.Nodes.JsonNode.Parse("""{"source":"explicit"}"""),
						Schema = new OpenApiSchema { Type = JsonSchemaType.Boolean }
					},
					["application/problem+json"] = new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.Boolean } },
					["text/plain"] = new OpenApiMediaType { Example = System.Text.Json.Nodes.JsonValue.Create("raw text") }
				}
			},
			["204"] = new OpenApiResponse { Description = "empty" },
			["400"] = new OpenApiResponse { Description = "bad" }
		};
		var examples = OperationPageModel.MapResponseExamples(
			responses,
			static text => new HtmlString(text ?? ""),
			new SchemaAnalyzer(new OpenApiDocument())
		);
		var scenarios = OperationPageModel.EnsureResponseTabs(OperationPageModel.BuildExampleScenarios([], examples, []), responses);

		examples.Select(e => e.MediaType).Should().Equal("application/json", "application/problem+json", "text/plain");
		examples.Select(e => e.Generated).Should().Equal(false, true, false);
		OperationPageModel.Compact(examples[0].JsonValue!).Should().Be("""{"source":"explicit"}""");
		examples[1].JsonValue.Should().Be("false");
		examples[2].JsonValue.Should().Be("raw text");
		var scenario = scenarios.Should().ContainSingle().Which;
		scenario.Responses.Select(r => r.StatusCode).Should().Equal("200", "204", "400");
		scenario.Responses[0].Examples.Should().HaveCount(3);
		scenario.Responses[1].IsNoBody.Should().BeTrue();
	}

	[Test]
	public void MapResponseExamples_NamedExternalExample_WinsOverTheSchema()
	{
		var responses = new OpenApiResponses
		{
			["200"] = new OpenApiResponse
			{
				Description = "ok",
				Content = new Dictionary<string, IOpenApiMediaType>
				{
					["application/json"] = new OpenApiMediaType
					{
						Schema = new OpenApiSchema { Type = JsonSchemaType.Boolean },
						Examples = new Dictionary<string, IOpenApiExample>
						{
							["External"] = new OpenApiExample { ExternalValue = "https://example.test/response.json" }
						}
					}
				}
			}
		};

		var examples = OperationPageModel.MapResponseExamples(
			responses,
			static text => new HtmlString(text ?? ""),
			new SchemaAnalyzer(new OpenApiDocument())
		);

		var example = examples.Should().ContainSingle().Which;
		example.ExternalValue.Should().Be("https://example.test/response.json");
		example.Generated.Should().BeFalse();
		example.JsonValue.Should().BeNull();
	}

	private static async Task<OperationPageModel> CreatePage(string spec)
	{
		var path = Path.Join(Path.GetTempPath(), $"response-example-{Guid.NewGuid():N}.json");
		try
		{
			await File.WriteAllTextAsync(path, spec, TestContext.Current!.Execution.CancellationToken);
			var document = await OpenApiReader.Instance.ReadAsync(new FileSystem().FileInfo.New(path)).DocumentOrNullAsync();
			document.Should().NotBeNull();
			var pathItem = document!.Paths!["/api/v1/billing/organization/{organization_id}/budget"];
			var operation = pathItem.Operations![HttpMethod.Post];
			var apiOperation = new ApiOperation(
				HttpMethod.Post,
				operation,
				"/api/v1/billing/organization/{organization_id}/budget",
				pathItem,
				"Create a budget"
			);
			var build = TestHelpers.CreateBuildContext();
			var context = new ApiRenderContext(
				build,
				document,
				new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(build))
			)
			{
				NavigationHtml = string.Empty,
				CurrentNavigation = new LandingNavigationItem("/api/cloud-billing").Index,
				MarkdownRenderer = PassthroughMarkdownRenderer.Instance
			};
			return OperationPageModel.Create(apiOperation, context);
		}
		finally
		{
			if (File.Exists(path))
				File.Delete(path);
		}
	}

	private const string CreateBudgetSpec =
		"""
		{
		  "openapi": "3.0.3",
		  "info": { "title": "Cloud Billing", "version": "1" },
		  "paths": {
		    "/api/v1/billing/organization/{organization_id}/budget": {
		      "post": {
		        "operationId": "createBudgetV1",
		        "summary": "Create a budget for the organization.",
		        "responses": {
		          "200": {
		            "description": "Budget created successfully",
		            "content": {
		              "application/json": {
		                "example": { "id": 432433423 }
		              }
		            }
		          },
		          "400": { "description": "Invalid request" }
		        }
		      }
		    }
		  }
		}
		""";

	private const string ResponseDescriptionsSpec =
		"""
		{
		  "openapi": "3.0.3",
		  "info": { "title": "Analytics", "version": "1" },
		  "paths": {
		    "/api/v1/billing/organization/{organization_id}/budget": {
		      "post": {
		        "operationId": "describedResponses",
		        "summary": "Get a behavioral analytics collection.",
		        "responses": {
		          "200": {
		            "description": "Analytics collection found",
		            "content": {
		              "application/json": {
		                "examples": {
		                  "GetResponseExample1": {
		                    "summary": "Get response",
		                    "description": "A successful response from `GET _application/analytics/my_analytics`.",
		                    "value": { "my_analytics": {} }
		                  }
		                }
		              }
		            }
		          },
		          "404": {
		            "description": "No such collection",
		            "content": {
		              "application/json": {
		                "examples": { "NotFoundExample": { "value": { "error": "missing" } } }
		              }
		            }
		          }
		        }
		      }
		    }
		  }
		}
		""";

	private const string DescribedExamplesSpec =
		"""
		{
		  "openapi": "3.0.3",
		  "info": { "title": "Cloud Billing", "version": "1" },
		  "paths": {
		    "/api/v1/billing/organization/{organization_id}/budget": {
		      "post": {
		        "operationId": "describedExamples",
		        "summary": "Create a budget for the organization.",
		        "requestBody": {
		          "content": {
		            "application/json": {
		              "examples": {
		                "SearchRequestExample1": {
		                  "summary": "A simple term search",
		                  "description": "Run `GET /my-index-000001/_search?from=40&size=20` to run a search.\n",
		                  "value": { "query": { "term": { "user.id": "kimchy" } } }
		                },
		                "LeadInExample": {
		                  "summary": "A lead-in",
		                  "description": "A successful response from `POST /x`.",
		                  "value": { "ok": true }
		                }
		              }
		            }
		          }
		        },
		        "responses": { "200": { "description": "ok" } }
		      }
		    }
		  }
		}
		""";
}
