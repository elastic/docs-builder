// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AwesomeAssertions;
using Elastic.Documentation.Mcp.Remote.Responses;
using Search.IntegrationTests;

namespace Mcp.Remote.IntegrationTests;

/// <summary>
/// Integration tests for SearchTools MCP tools.
/// </summary>
public class SearchToolsIntegrationTests : McpToolsIntegrationTestsBase
{
	/// <summary>The queries an agent writes for <c>search_docs</c> from its description alone, scored through the tool itself.</summary>
	[Test]
	public async Task SemanticSearch_AgentStyleQueries_MeetTheFloor()
	{
		var set = RelevanceSet.Load("agent-style-queries");
		var (searchTools, clientAccessor) = CreateSearchTools();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(searchTools is not null, "Elasticsearch is not configured");
		Skip.Unless(await clientAccessor!.CanConnect(ct), "Elasticsearch is not connected");

		var pagesInIndex = await RelevanceSet.PagesInIndexAsync(clientAccessor, set.AllUrls, ct);
		var score = await set.MeasureAsync(
			pagesInIndex,
			async (query, token) =>
			{
				var json = await searchTools.SemanticSearch(query, pageSize: 10, cancellationToken: token);
				var response = JsonSerializer.Deserialize(json, McpJsonContext.Default.SemanticSearchResponse);
				return response!.Results.Select(r => r.Url).ToList();
			},
			ct
		);

		var floor = set.Floors["full"];
		var message = $"agent-style-queries through search_docs: {score.Describe(floor)}";
		TestContext.Current?.Output.WriteLine(message);
		Skip.Unless(score.Measured >= Math.Max(20, set.Queries.Count / 4), $"The index holds too few of this set's pages: {message}");
		score.Meets(floor).Should().BeTrue($"{message}\n{score.Misses}");
	}

	[Test]
	public async Task SemanticSearch_ReturnsResults()
	{
		// Arrange
		var (searchTools, clientAccessor) = CreateSearchTools();
		Skip.Unless(searchTools is not null, "Elasticsearch is not configured");
		LogDiagnostics(clientAccessor);
		var canConnect = await clientAccessor!.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		// Act
		var resultJson = await searchTools.SemanticSearch(
			"elasticsearch getting started",
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		// Assert
		TestContext.Current?.Output.WriteLine($"Result: {resultJson}");
		var response = JsonSerializer.Deserialize(resultJson, McpJsonContext.Default.SemanticSearchResponse);

		response.Should().NotBeNull();
		if (response!.Results.Count == 0)
			await LogIndexCount(clientAccessor, TestContext.Current!.Execution.CancellationToken);

		response
			.Results
			.Should()
			.NotBeEmpty($"Search for 'elasticsearch getting started' should return results (index: {clientAccessor.SearchIndex})");
		response.TotalHits.Should().BeGreaterThan(0);
		TestContext.Current?.Output.WriteLine($"Total hits: {response.TotalHits}");
		TestContext.Current?.Output.WriteLine($"Results returned: {response.Results.Count}");
	}

	[Test]
	public async Task SemanticSearch_WithApiSection_ReturnsOnlyApiPages()
	{
		var (searchTools, clientAccessor) = CreateSearchTools();
		Skip.Unless(searchTools is not null, "Elasticsearch is not configured");
		LogDiagnostics(clientAccessor);
		var canConnect = await clientAccessor!.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		var resultJson = await searchTools.SemanticSearch(
			"logstash node stats",
			sectionFilter: "api",
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		TestContext.Current?.Output.WriteLine($"Result: {resultJson}");
		var response = JsonSerializer.Deserialize(resultJson, McpJsonContext.Default.SemanticSearchResponse);

		response.Should().NotBeNull();
		if (response!.Results.Count == 0)
			Skip.Test("No API reference pages in the target index");
		response.Results.Should().OnlyContain(r => r.ContentType == "api" && r.NavigationSection == "api");
	}

	[Test]
	public async Task SemanticSearch_WithProductFilter()
	{
		// Arrange
		var (searchTools, clientAccessor) = CreateSearchTools();
		Skip.Unless(searchTools is not null, "Elasticsearch is not configured");
		LogDiagnostics(clientAccessor);
		var canConnect = await clientAccessor!.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		// Act
		var resultJson = await searchTools.SemanticSearch(
			"getting started",
			productFilter: "elasticsearch",
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		// Assert
		TestContext.Current?.Output.WriteLine($"Result: {resultJson}");
		var response = JsonSerializer.Deserialize(resultJson, McpJsonContext.Default.SemanticSearchResponse);

		response.Should().NotBeNull();
		if (response!.Results.Count == 0)
			await LogIndexCount(clientAccessor!, TestContext.Current!.Execution.CancellationToken);

		response.Results.Should().NotBeEmpty($"Search with product filter should return results (index: {clientAccessor!.SearchIndex})");
		TestContext.Current?.Output.WriteLine($"Total hits: {response.TotalHits}");
	}

	[Test]
	public async Task FindRelatedDocs_ReturnsRelated()
	{
		// Arrange
		var (searchTools, clientAccessor) = CreateSearchTools();
		Skip.Unless(searchTools is not null, "Elasticsearch is not configured");
		LogDiagnostics(clientAccessor);
		var canConnect = await clientAccessor!.CanConnect(TestContext.Current!.Execution.CancellationToken);
		Skip.Unless(canConnect, "Elasticsearch is not connected");

		// Act
		var resultJson = await searchTools.FindRelatedDocs(
			"data streams",
			limit: 5,
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		// Assert
		TestContext.Current?.Output.WriteLine($"Result: {resultJson}");
		var response = JsonSerializer.Deserialize(resultJson, McpJsonContext.Default.RelatedDocsResponse);

		response.Should().NotBeNull();
		if (response!.RelatedDocs.Count == 0)
			await LogIndexCount(clientAccessor!, TestContext.Current!.Execution.CancellationToken);

		response
			.RelatedDocs
			.Should()
			.NotBeEmpty($"Finding related docs for 'data streams' should return results (index: {clientAccessor!.SearchIndex})");
		response.Count.Should().BeGreaterThan(0);
		TestContext.Current?.Output.WriteLine($"Related docs count: {response.Count}");
	}
}
