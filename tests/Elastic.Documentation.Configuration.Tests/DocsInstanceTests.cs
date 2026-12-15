// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;

namespace Elastic.Documentation.Configuration.Tests;

public class DocsInstanceTests
{
	private static DocumentationEndpoints Endpoints(string environment, string? instance) =>
		new() { Elasticsearch = ElasticsearchEndpoint.Default, Environment = environment, Instance = instance };

	[Test]
	[Arguments("a")]
	[Arguments("1")]
	[Arguments("pr-1234")]
	[Arguments("abcdefghijklmnopqrstuvwxyz0123456789-abc")]
	public void Parse_ValidName_ReturnsIt(string name) => DocsInstance.Parse(name).Should().Be(name);

	[Test]
	public void Parse_TrimsTheName() => DocsInstance.Parse(" pr-a ").Should().Be("pr-a");

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("  ")]
	public void Parse_NoName_IsNoInstance(string? value) => DocsInstance.Parse(value).Should().BeNull();

	[Test]
	[Arguments("PR-A")]
	[Arguments("-pr")]
	[Arguments("pr-")]
	[Arguments("pr_a")]
	[Arguments("abcdefghijklmnopqrstuvwxyz0123456789-abcd")]
	public void Parse_InvalidName_ThrowsAndDoesNotFallBack(string name)
	{
		var act = () => DocsInstance.Parse(name);

		act.Should().Throw<ArgumentException>().WithMessage("*not a valid instance name*");
	}

	[Test]
	public void ResourceEnvironment_WithoutInstance_IsTheEnvironment() =>
		Endpoints("demo", instance: null).ResourceEnvironment.Should().Be("demo");

	[Test]
	public void ResourceEnvironment_WithInstance_JoinsEnvironmentAndInstance() =>
		Endpoints("demo", "pr-a").ResourceEnvironment.Should().Be("demo_pr-a");

	[Test]
	public void ResourceNames_WithoutInstance_AreThoseOfTheEnvironment()
	{
		var endpoints = Endpoints("demo", instance: null);
		endpoints.BuildType = "assembler";

		endpoints.SynonymSetName.Should().Be("docs-assembler-demo");
		endpoints.RulesetName.Should().Be("docs-ruleset-assembler-demo");
	}

	[Test]
	public void ResourceNames_WithInstance_AreThoseOfTheInstance()
	{
		var endpoints = Endpoints("demo", "pr-a");
		endpoints.BuildType = "assembler";

		endpoints.SynonymSetName.Should().Be("docs-assembler-demo_pr-a");
		endpoints.RulesetName.Should().Be("docs-ruleset-assembler-demo_pr-a");
	}
}
