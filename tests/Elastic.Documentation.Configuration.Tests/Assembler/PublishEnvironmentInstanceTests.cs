// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Configuration.Tests.Assembler;

public class PublishEnvironmentInstanceTests
{
	private sealed class FakeEnvironment(params (string Name, string Value)[] variables) : IEnvironmentVariables
	{
		private readonly Dictionary<string, string> _variables = variables.ToDictionary(v => v.Name, v => v.Value);

		public string? GetEnvironmentVariable(string name) => _variables.GetValueOrDefault(name);

		public bool IsRunningOnCI => false;
	}

	private const string Yaml =
		"""
		environments:
		  prod:
		    uri: https://www.elastic.co
		    path_prefix: docs
		    content_source: current
		    allow_indexing: true
		    google_tag_manager:
		      enabled: true
		      id: GTM-TEST
		    optimizely:
		      enabled: true
		      id: "1"
		    feature_flags:
		      PAGE_FEEDBACK: true
		  preview:
		    uri: https://docs-v3-preview.elastic.dev
		    path_prefix: ${ASSEMBLER_PREVIEW_PATH_PREFIX}
		    content_source: current
		  air:
		    uri: https://air.example
		  air_gapped:
		    uri: http://localhost:8080
		""";

	private static readonly AssemblyConfiguration Configuration = AssemblyLoader.Deserialize(Yaml);

	private static InstanceResolution Resolve(string environment, params (string Name, string Value)[] variables) =>
		PublishEnvironmentInstance.Resolve(Configuration, Configuration.Environments[environment], new FakeEnvironment(variables));

	[Test]
	[Arguments("prod")]
	[Arguments("preview")]
	public void Resolve_WithoutInstance_ReturnsTheBlockUnchanged(string environment) =>
		Resolve(environment)
			.Value
			.Should()
			.BeOfType<InstanceNone>()
			.Which
			.Environment
			.Should()
			.BeSameAs(Configuration.Environments[environment]);

	[Test]
	public void Resolve_OverridesWithoutInstance_AreIgnored() =>
		Resolve(
			"prod",
			(PublishEnvironmentInstance.UriVariable, "https://other.example"),
			(PublishEnvironmentInstance.PathPrefixVariable, "other")
		).Value.Should().BeOfType<InstanceNone>().Which.Environment.Should().BeSameAs(Configuration.Environments["prod"]);

	[Test]
	public void Resolve_BlankInstance_IsNoInstance() =>
		Resolve("prod", (DocsInstance.Variable, "  ")).Value.Should().BeOfType<InstanceNone>();

	[Test]
	public void Resolve_Instance_KeepsTheEnvironmentAndItsContent()
	{
		var applied = Resolve("prod", (DocsInstance.Variable, "pr-a")).Value.Should().BeOfType<InstanceApplied>().Subject;

		applied.Name.Should().Be("pr-a");
		applied.Environment.Name.Should().Be("prod");
		applied.Environment.Uri.Should().Be("https://www.elastic.co");
		applied.Environment.PathPrefix.Should().Be("docs");
		applied.Environment.ContentSource.Should().Be(ContentSource.Current);
		applied.Environment.FeatureFlags.Should().BeEquivalentTo(Configuration.Environments["prod"].FeatureFlags);
	}

	[Test]
	public void Resolve_InstanceOfProd_NeverAllowsIndexingOrSendsAnalytics()
	{
		var environment = Resolve("prod", (DocsInstance.Variable, "pr-a")).Value.Should().BeOfType<InstanceApplied>().Subject.Environment;

		environment.AllowIndexing.Should().BeFalse();
		environment.GoogleTagManager.Enabled.Should().BeFalse();
		environment.Optimizely.Enabled.Should().BeFalse();
	}

	[Test]
	public void Resolve_InstanceWithOverrides_ServesFromThem()
	{
		var environment = Resolve(
			"preview",
			(DocsInstance.Variable, "pr-a"),
			(PublishEnvironmentInstance.UriVariable, "https://pr-a.preview.example"),
			(PublishEnvironmentInstance.PathPrefixVariable, "/docs/")
		).Value.Should().BeOfType<InstanceApplied>().Subject.Environment;

		environment.Uri.Should().Be("https://pr-a.preview.example");
		environment.PathPrefix.Should().Be("docs");
	}

	[Test]
	public void Resolve_Instance_DoesNotChangeTheDefinedBlock()
	{
		var before = Configuration.Environments["prod"];

		_ = Resolve("prod", (DocsInstance.Variable, "pr-a"));

		Configuration.Environments["prod"].Should().Be(before);
		Configuration.Environments["prod"].AllowIndexing.Should().BeTrue();
	}

	[Test]
	[Arguments("PR-A")]
	[Arguments("-pr")]
	[Arguments("pr-")]
	[Arguments("pr_a")]
	[Arguments("pr.a")]
	[Arguments("pr a")]
	[Arguments("this-name-is-far-too-long-to-be-an-instance-name")]
	public void Resolve_InvalidInstanceName_IsRejected(string name) =>
		Resolve("prod", (DocsInstance.Variable, name))
			.Value
			.Should()
			.BeOfType<InstanceRejected>()
			.Which
			.Problem
			.Should()
			.Contain("not a valid instance name");

	[Test]
	public void Resolve_InstanceThatSpellsAnotherEnvironment_IsRejected() =>
		Resolve("air", (DocsInstance.Variable, "gapped"))
			.Value
			.Should()
			.BeOfType<InstanceRejected>()
			.Which
			.Problem
			.Should()
			.Contain("air_gapped");

	[Test]
	[Arguments("/relative")]
	[Arguments("not a uri")]
	[Arguments("ftp://example.com")]
	public void Resolve_UriThatIsNotAbsoluteHttp_IsRejected(string uri) =>
		Resolve("prod", (DocsInstance.Variable, "pr-a"), (PublishEnvironmentInstance.UriVariable, uri))
			.Value
			.Should()
			.BeOfType<InstanceRejected>()
			.Which
			.Problem
			.Should()
			.Contain(PublishEnvironmentInstance.UriVariable);
}
