// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Codex.Building;
using Elastic.Codex.Sourcing;
using Elastic.Documentation.Codex;

namespace Elastic.Documentation.Navigation.Tests.Codex;

/// <summary>The git information of a codex checkout takes the GitHub ref from the environment it is given, not from the process.</summary>
public class CodexCheckoutInformationTests
{
	private sealed class Env(string? githubRef) : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) => name == "GITHUB_REF" ? githubRef : null;
		public bool IsRunningOnCI => false;
	}

	private static CodexCheckout Checkout()
	{
		var fileSystem = new MockFileSystem();
		return new CodexCheckout(
			CodexDocumentationSetReference.ForRepository("alpha", "main", "docs", null, null),
			fileSystem.DirectoryInfo.New("/clones/alpha"),
			fileSystem.DirectoryInfo.New("/clones/alpha/docs"),
			fileSystem.FileInfo.New("/clones/alpha/docs/docset.yml"),
			"abc123"
		);
	}

	[Test]
	public void CheckoutInformation_TakesTheGitHubRefFromTheGivenEnvironment()
	{
		var git = CodexBuildService.CheckoutInformation(Checkout(), new Env("refs/pull/7/merge"));

		git.GitHubRef.Should().Be("refs/pull/7/merge");
		git.RepositoryName.Should().Be("alpha");
		git.Ref.Should().Be("abc123");
	}

	[Test]
	public void CheckoutInformation_WithoutAGitHubRef_HasNone() =>
		CodexBuildService.CheckoutInformation(Checkout(), new Env(null)).GitHubRef.Should().BeNull();
}
