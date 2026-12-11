// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Common;

namespace Elastic.Documentation.Api.Tests;

/// <summary>The names the API and MCP read, which must be the ones the indexer writes for the same environment and instance.</summary>
public class SearchResourceNamesTests
{
	private static readonly SearchTuning OneRule = new()
	{
		Synonyms = [],
		DiminishTerms = [],
		Rules =
		[
			new QueryRule
			{
				RuleId = "rule",
				Type = QueryRuleType.Pinned,
				Criteria = [new QueryRuleCriteria { Type = QueryRuleCriteriaType.Exact, Metadata = "query_string", Values = ["x"] }],
				Actions = new QueryRuleActions { Ids = ["/docs/x"] }
			}
		]
	};

	private static ElasticsearchClientAccessor Accessor(string? instance) =>
		new(
			new DocumentationEndpoints
			{
				Elasticsearch = new ElasticsearchEndpoint { Uri = new Uri("https://localhost:9200"), ApiKey = "test" },
				BuildType = "assembler",
				Environment = "demo",
				Instance = instance
			},
			OneRule
		);

	[Test]
	public void Names_WithoutInstance_AreNamedAfterTheEnvironment()
	{
		using var accessor = Accessor(instance: null);

		accessor.SearchIndex.Should().Be("docs-assembler.semantic-demo-latest");
		accessor.RulesetName.Should().Be("docs-ruleset-assembler-demo");
	}

	[Test]
	public void Names_WithInstance_AreNamedAfterTheEnvironmentAndTheInstance()
	{
		using var accessor = Accessor("pr-a");

		accessor.SearchIndex.Should().Be("docs-assembler.semantic-demo_pr-a-latest");
		accessor.RulesetName.Should().Be("docs-ruleset-assembler-demo_pr-a");
	}
}
