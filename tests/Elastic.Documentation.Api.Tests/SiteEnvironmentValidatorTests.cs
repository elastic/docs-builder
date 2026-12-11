// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.ServiceDefaults;

namespace Elastic.Documentation.Api.Tests;

public class SiteEnvironmentValidatorTests
{
	private static string Resolve(string? value) => new SiteEnvironmentValidator().Resolve(value);

	[Test]
	[Arguments("dev")]
	[Arguments("edge")]
	[Arguments("staging")]
	[Arguments("prod")]
	[Arguments("preview")]
	[Arguments("demo")]
	public void Resolve_FixedEnvironment_IsKept(string environment) => Resolve(environment).Should().Be(environment);

	[Test]
	public void Resolve_TrimsAndLowercases() => Resolve(" Demo ").Should().Be("demo");

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("hello-world")]
	[Arguments("demo_pr-a")]
	[Arguments("local")]
	public void Resolve_AnyOtherValue_FallsBackToDev(string? value) => Resolve(value).Should().Be("dev");
}
