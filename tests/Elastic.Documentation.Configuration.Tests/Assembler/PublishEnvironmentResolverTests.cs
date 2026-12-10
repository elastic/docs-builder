// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Configuration.Tests.Assembler;

public class PublishEnvironmentResolverTests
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
		  demo:
		    uri: https://docs-demo.elastic.dev
		    path_prefix: docs
		    content_source: edge
		    google_tag_manager:
		      enabled: false
		    feature_flags:
		      NAVIGATION_PREVIEW: true
		""";

	private static readonly AssemblyConfiguration Configuration = AssemblyLoader.Deserialize(Yaml);

	private static EnvironmentResolution Resolve(string name, params (string Name, string Value)[] variables) =>
		PublishEnvironmentResolver.Resolve(Configuration, name, new FakeEnvironment(variables));

	[Test]
	[Arguments("prod")]
	[Arguments("demo")]
	public void Resolve_DefinedNameWithoutBase_ReturnsTheBlockUnchanged(string name)
	{
		var resolution = Resolve(name);

		var configured = resolution.Value.Should().BeOfType<EnvironmentConfigured>().Subject;
		configured.Environment.Should().BeSameAs(Configuration.Environments[name]);
		configured.Notice.Should().BeNull();
	}

	[Test]
	public void Resolve_DefinedNameWithBase_IgnoresTheBaseAndSaysSo()
	{
		var resolution = Resolve("prod", (PublishEnvironmentResolver.BaseEnvironmentVariable, "demo"));

		var configured = resolution.Value.Should().BeOfType<EnvironmentConfigured>().Subject;
		configured.Environment.Should().BeSameAs(Configuration.Environments["prod"]);
		configured.Notice.Should().Contain("ignored");
	}

	[Test]
	public void Resolve_UnknownNameWithoutBase_IsRejectedWithAHint()
	{
		var resolution = Resolve("pr-a");

		resolution
			.Value
			.Should()
			.BeOfType<EnvironmentRejected>()
			.Which
			.Problem
			.Should()
			.StartWith("Could not find environment pr-a")
			.And
			.Contain(PublishEnvironmentResolver.BaseEnvironmentVariable);
	}

	[Test]
	public void Resolve_UnknownNameWithBase_DerivesAPreviewFromTheBase()
	{
		var resolution = Resolve("pr-a", (PublishEnvironmentResolver.BaseEnvironmentVariable, "demo"));

		var derived = resolution.Value.Should().BeOfType<EnvironmentDerived>().Subject;
		derived.BaseName.Should().Be("demo");
		derived.Environment.Name.Should().Be("pr-a");
		derived.Environment.Uri.Should().Be("https://docs-demo.elastic.dev");
		derived.Environment.ContentSource.Should().Be(ContentSource.Edge);
		derived.Environment.PathPrefix.Should().Be("docs");
		derived.Environment.FeatureFlags.Should().BeEquivalentTo(Configuration.Environments["demo"].FeatureFlags);
	}

	[Test]
	public void Resolve_DerivedFromProd_NeverAllowsIndexingOrSendsAnalytics()
	{
		var resolution = Resolve("pr-a", (PublishEnvironmentResolver.BaseEnvironmentVariable, "prod"));

		var environment = resolution.Value.Should().BeOfType<EnvironmentDerived>().Subject.Environment;
		environment.AllowIndexing.Should().BeFalse();
		environment.GoogleTagManager.Enabled.Should().BeFalse();
		environment.Optimizely.Enabled.Should().BeFalse();
		environment.ContentSource.Should().Be(ContentSource.Current);
	}

	[Test]
	public void Resolve_DerivedWithUri_ServesFromThatUri()
	{
		var resolution = Resolve(
			"pr-a",
			(PublishEnvironmentResolver.BaseEnvironmentVariable, "demo"),
			(PublishEnvironmentResolver.UriVariable, "https://pr-a.preview.example")
		);

		resolution.Value.Should().BeOfType<EnvironmentDerived>().Which.Environment.Uri.Should().Be("https://pr-a.preview.example");
	}

	[Test]
	public void Resolve_DerivationDoesNotChangeTheDefinedBlocks()
	{
		var before = Configuration.Environments["demo"];

		_ = Resolve("pr-a", (PublishEnvironmentResolver.BaseEnvironmentVariable, "demo"));

		Configuration.Environments["demo"].Should().Be(before);
		Configuration.Environments.Should().NotContainKey("pr-a");
	}

	[Test]
	[Arguments("PR-A", "uppercase")]
	[Arguments("-pr", "leading hyphen")]
	[Arguments("pr-", "trailing hyphen")]
	[Arguments("pr_a", "underscore")]
	[Arguments("pr.a", "dot")]
	[Arguments("pr a", "space")]
	[Arguments("this-name-is-far-too-long-to-be-an-environment", "longer than 40")]
	public void Resolve_InvalidDerivedName_IsRejected(string name, string reason)
	{
		var resolution = Resolve(name, (PublishEnvironmentResolver.BaseEnvironmentVariable, "demo"));

		resolution.Value.Should().BeOfType<EnvironmentRejected>(reason).Which.Problem.Should().Contain("not a valid name");
	}

	[Test]
	[Arguments("a")]
	[Arguments("pr-1234")]
	[Arguments("1")]
	[Arguments("abcdefghijklmnopqrstuvwxyz0123456789-abc")]
	public void Resolve_ValidDerivedName_IsAccepted(string name) =>
		Resolve(name, (PublishEnvironmentResolver.BaseEnvironmentVariable, "demo")).Value.Should().BeOfType<EnvironmentDerived>();

	[Test]
	public void Resolve_BaseThatIsNotDefined_IsRejectedListingTheDefinedOnes()
	{
		var resolution = Resolve("pr-a", (PublishEnvironmentResolver.BaseEnvironmentVariable, "nope"));

		resolution.Value.Should().BeOfType<EnvironmentRejected>().Which.Problem.Should().Contain("'nope'").And.Contain("demo, prod");
	}

	[Test]
	[Arguments("/relative")]
	[Arguments("not a uri")]
	[Arguments("ftp://example.com")]
	public void Resolve_UriThatIsNotAbsoluteHttp_IsRejected(string uri)
	{
		var resolution = Resolve(
			"pr-a",
			(PublishEnvironmentResolver.BaseEnvironmentVariable, "demo"),
			(PublishEnvironmentResolver.UriVariable, uri)
		);

		resolution.Value.Should().BeOfType<EnvironmentRejected>().Which.Problem.Should().Contain(PublishEnvironmentResolver.UriVariable);
	}

	[Test]
	public void Resolve_BlankBase_IsTreatedAsUnset() =>
		Resolve("pr-a", (PublishEnvironmentResolver.BaseEnvironmentVariable, "  "))
			.Value
			.Should()
			.BeOfType<EnvironmentRejected>()
			.Which
			.Problem
			.Should()
			.StartWith("Could not find environment");
}
