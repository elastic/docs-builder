// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AwesomeAssertions;
using Elastic.Documentation.Mcp.Remote;

namespace Mcp.Remote.Tests;

public class McpToolSchemaTests
{
	private static readonly string[] SearchToolNames =
	[
		"search_docs",
		"find_related_docs",
		"search_internal_docs",
		"find_related_internal_docs"
	];

	[Test]
	[Arguments("public", true)]
	[Arguments("internal", false)]
	public void SearchTools_ProductFilter_FollowsTheProfile(string profileName, bool expectedOffered)
	{
		var profile = McpServerProfile.Resolve(profileName);

		var searchTools = McpToolRegistration
			.CreatePrefixedTools(profile)
			.Where(t => SearchToolNames.Contains(t.ProtocolTool.Name))
			.ToList();

		searchTools.Should().HaveCount(2);
		foreach (var tool in searchTools)
			HasProperty(tool.ProtocolTool.InputSchema, "productFilter").Should().Be(expectedOffered, tool.ProtocolTool.Name);
	}

	[Test]
	public void InternalSearchTool_KeepsItsOtherParameters()
	{
		var tool = McpToolRegistration.CreatePrefixedTools(McpServerProfile.Internal).Single(
			t => t.ProtocolTool.Name == "search_internal_docs"
		);

		foreach (var name in new[] { "query", "pageNumber", "pageSize", "sectionFilter" })
			HasProperty(tool.ProtocolTool.InputSchema, name).Should().BeTrue(name);
	}

	private static bool HasProperty(JsonElement schema, string name) =>
		schema.TryGetProperty("properties", out var properties) && properties.TryGetProperty(name, out _);
}
