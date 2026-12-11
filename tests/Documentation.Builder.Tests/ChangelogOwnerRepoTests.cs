// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Documentation.Builder.Commands;
using Elastic.Documentation;

namespace Documentation.Builder.Tests;

public class ChangelogOwnerRepoTests
{
	private sealed class Commands : ChangelogCommandBase
	{
		public (string Owner, string Repo) Resolve(string? owner, string? repo, IEnvironmentVariables env)
		{
			var (resolvedOwner, resolvedRepo, _) = ResolveOwnerRepo(owner, repo, env);
			return (resolvedOwner, resolvedRepo);
		}
	}

	private sealed class Env(string? githubRepository) : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) => name == "GITHUB_REPOSITORY" ? githubRepository : null;
		public bool IsRunningOnCI => githubRepository is not null;
	}

	[Test]
	public void ResolveOwnerRepo_GithubRepository_FillsWhatTheOptionsLeaveOut() =>
		new Commands().Resolve(null, null, new Env("elastic/docs-builder")).Should().Be(("elastic", "docs-builder"));

	[Test]
	public void ResolveOwnerRepo_Options_WinOverGithubRepository() =>
		new Commands().Resolve("acme", "widgets", new Env("elastic/docs-builder")).Should().Be(("acme", "widgets"));

	[Test]
	public void ResolveOwnerRepo_RepoOption_KeepsTheOwnerFromGithubRepository() =>
		new Commands().Resolve(null, "other", new Env("elastic/docs-builder")).Should().Be(("elastic", "other"));
}
