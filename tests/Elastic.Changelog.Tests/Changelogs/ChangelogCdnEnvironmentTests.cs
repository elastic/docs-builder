// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration.ReleaseNotes;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>The authoring services read the release-notes CDN from the environment they are given, not from the process.</summary>
public class ChangelogCdnEnvironmentTests
{
	private sealed class Env(string? cdn) : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) => name == ChangelogCdn.BaseUrlEnvironmentVariable ? cdn : null;
		public bool IsRunningOnCI => false;
	}

	[Test]
	public void ShouldSourceFromCdn_WithACdnInTheGivenEnvironment_IsTrue() =>
		ChangelogEntrySourcing
			.ShouldSourceFromCdn("docs-builder", useLocalChangelogs: false, env: new Env("https://cdn.example.test"))
			.Should()
			.BeTrue();

	[Test]
	public void ShouldSourceFromCdn_WithAnInvalidCdnInTheGivenEnvironment_IsFalse() =>
		ChangelogEntrySourcing.ShouldSourceFromCdn("docs-builder", useLocalChangelogs: false, env: new Env("not a url")).Should().BeFalse();
}
