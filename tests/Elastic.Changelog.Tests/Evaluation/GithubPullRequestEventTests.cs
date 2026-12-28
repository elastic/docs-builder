// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Changelog.Evaluation;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;

namespace Elastic.Changelog.Tests.Evaluation;

public class GithubPullRequestEventTests
{
	private const string EventPath = "/github/event.json";

	private const string ForkPayload =
		"""
		{
		  "action": "edited",
		  "changes": { "body": { "from": "old" } },
		  "pull_request": {
		    "number": 42,
		    "title": "[Fix] Handle empty input",
		    "body": "Fixes the crash.",
		    "labels": [ { "name": "bug" }, { "name": ">bug" } ],
		    "maintainer_can_modify": true,
		    "head": { "ref": "fix/empty", "sha": "abc123", "repo": { "full_name": "someone/docs" } },
		    "base": { "repo": { "full_name": "elastic/docs" } }
		  }
		}
		""";

	private static MockFileSystem WithEvent(string json) =>
		new(new Dictionary<string, MockFileData> { [EventPath] = new MockFileData(json) });

	[Test]
	public void TryRead_ForkPullRequestEdit_ReadsTheFieldsTheChecksNeed()
	{
		var pr = GithubPullRequestEvent.TryRead(WithEvent(ForkPayload), EventPath).ValueOrNull();

		pr.Should().NotBeNull();
		pr!.Number.Should().Be(42);
		pr.Action.Should().Be("edited");
		pr.Title.Should().Be("[Fix] Handle empty input");
		pr.Labels.Should().Equal("bug", ">bug");
		pr.HeadRef.Should().Be("fix/empty");
		pr.HeadSha.Should().Be("abc123");
		pr.IsFork.Should().BeTrue();
		pr.MaintainerCanModify.Should().BeTrue();
		pr.BodyChanged.Should().BeTrue();
		pr.TitleChanged.Should().BeFalse();
	}

	[Test]
	public void TryRead_SameRepositoryPullRequest_IsNotAFork()
	{
		var json = ForkPayload.Replace("someone/docs", "elastic/docs");

		GithubPullRequestEvent.TryRead(WithEvent(json), EventPath).ValueOrNull()!.IsFork.Should().BeFalse();
	}

	[Test]
	[Arguments(null)]
	[Arguments("/missing.json")]
	public void TryRead_NoFile_ReturnsNull(string? path) =>
		GithubPullRequestEvent.TryRead(WithEvent(ForkPayload), path).ValueOrNull().Should().BeNull();

	[Test]
	[Arguments("""{ "ref": "refs/heads/main" }""")]
	[Arguments("not json")]
	public void TryRead_PayloadWithoutPullRequest_ReturnsNull(string json) =>
		GithubPullRequestEvent.TryRead(WithEvent(json), EventPath).ValueOrNull().Should().BeNull();

	[Test]
	[Arguments(null)]
	[Arguments("/missing.json")]
	public void TryRead_NoFile_IsMissing(string? path) =>
		GithubPullRequestEvent.TryRead(WithEvent(ForkPayload), path).Value.Should().BeOfType<Missing>();

	[Test]
	[Arguments("""{ "ref": "refs/heads/main" }""")]
	[Arguments("not json")]
	public void TryRead_PayloadWithoutPullRequest_IsUnreadableAndSaysWhere(string json)
	{
		var read = GithubPullRequestEvent.TryRead(WithEvent(json), EventPath);

		read
			.Value
			.Should()
			.BeOfType<Unreadable<GithubPullRequestEvent>>()
			.Which
			.Findings
			.Should()
			.ContainSingle()
			.Which
			.File
			.Should()
			.Be(EventPath);
	}

	[Test]
	public void TryRead_PullRequestPayload_IsLoaded() =>
		GithubPullRequestEvent.TryRead(WithEvent(ForkPayload), EventPath).Value.Should().BeOfType<Loaded<GithubPullRequestEvent>>();
}
