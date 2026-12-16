// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Tests;
using Elastic.Documentation;
using Elastic.Documentation.Diagnostics;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Evaluation;

public class PrCheckContextResolverTests
{
	private readonly TestDiagnosticsCollector Collector = new();

	private const string EventPath = "/github/event.json";

	private static string Payload(int number, string headRepo, bool maintainerCanModify) =>
		$$"""
		{
		  "action": "synchronize",
		  "pull_request": {
		    "number": {{number}},
		    "title": "From the event",
		    "labels": [ { "name": "bug" } ],
		    "maintainer_can_modify": {{(maintainerCanModify ? "true" : "false")}},
		    "head": { "ref": "event-ref", "sha": "event-sha", "repo": { "full_name": "{{headRepo}}" } },
		    "base": { "repo": { "full_name": "elastic/docs" } }
		  }
		}
		""";

	private sealed class Env(string? eventPath) : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) => name == "GITHUB_EVENT_PATH" ? eventPath : null;
		public bool IsRunningOnCI => eventPath is not null;
	}

	private static (PrCheckContextResolver Resolver, IGitHubPrService Api) Create(string? payload)
	{
		var api = A.Fake<IGitHubPrService>();
		_ = A.CallTo(() => api.FetchPrInfoAsync(A<string>._, A<string?>._, A<string?>._, A<CancellationToken>._)).Returns(new GitHubPrInfo
		{
			Title = "From the API",
			Labels = ["feature"],
			HeadRef = "api-ref",
			HeadSha = "api-sha"
		});
		var fs = new MockFileSystem(
			payload is null
				? new Dictionary<string, MockFileData>()
				: new Dictionary<string, MockFileData> { [EventPath] = new MockFileData(payload) }
		);
		return (new PrCheckContextResolver(api, new Env(payload is null ? null : EventPath), fs), api);
	}

	[Test]
	public async Task ResolveAsync_EventPayloadForThePr_WinsOverTheApi()
	{
		var (resolver, api) = Create(Payload(7, "elastic/docs", maintainerCanModify: false));

		var pr = await resolver.ResolveAsync(
			Collector,
			7,
			"elastic",
			"docs",
			new PrCheckOverrides(),
			TestContext.Current!.Execution.CancellationToken
		);

		pr.Labels.Should().Equal("bug");
		pr.HeadSha.Should().Be("event-sha");
		pr.EventAction.Should().Be("synchronize");
		A.CallTo(() => api.FetchPrInfoAsync(A<string>._, A<string?>._, A<string?>._, A<CancellationToken>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task ResolveAsync_Option_WinsOverTheEventPayload()
	{
		var (resolver, _) = Create(Payload(7, "elastic/docs", maintainerCanModify: false));
		var overrides = new PrCheckOverrides { Labels = ["breaking-change"], HeadSha = "cli-sha", CanCommit = false };

		var pr = await resolver.ResolveAsync(Collector, 7, "elastic", "docs", overrides, TestContext.Current!.Execution.CancellationToken);

		pr.Labels.Should().Equal("breaking-change");
		pr.HeadSha.Should().Be("cli-sha");
		pr.CanCommit.Should().BeFalse();
	}

	[Test]
	public async Task ResolveAsync_PayloadForAnotherPr_FallsBackToTheApi()
	{
		var (resolver, api) = Create(Payload(8, "elastic/docs", maintainerCanModify: false));

		var pr = await resolver.ResolveAsync(
			Collector,
			7,
			"elastic",
			"docs",
			new PrCheckOverrides(),
			TestContext.Current!.Execution.CancellationToken
		);

		pr.Labels.Should().Equal("feature");
		pr.HeadRef.Should().Be("api-ref");
		_ = A.CallTo(() => api.FetchPrInfoAsync("7", "elastic", "docs", A<CancellationToken>._)).MustHaveHappenedOnceExactly();
	}

	[Test]
	[Arguments(false, false)]
	[Arguments(true, true)]
	public async Task ResolveAsync_ForkPr_CanCommitOnlyWhenMaintainersCanModify(bool maintainerCanModify, bool expectedCanCommit)
	{
		var (resolver, _) = Create(Payload(7, "someone/docs", maintainerCanModify));

		var pr = await resolver.ResolveAsync(
			Collector,
			7,
			"elastic",
			"docs",
			new PrCheckOverrides(),
			TestContext.Current!.Execution.CancellationToken
		);

		pr.IsFork.Should().BeTrue();
		pr.CanCommit.Should().Be(expectedCanCommit);
	}

	[Test]
	public async Task ResolveAsync_ApiCannotBeReached_LeavesTheLabelsUnknown()
	{
		var api = A.Fake<IGitHubPrService>();
		_ = A.CallTo(() => api.FetchPrInfoAsync(A<string>._, A<string?>._, A<string?>._, A<CancellationToken>._)).Returns(
			(GitHubPrInfo?)null
		);
		var resolver = new PrCheckContextResolver(api, new Env(null), new MockFileSystem());

		var pr = await resolver.ResolveAsync(
			Collector,
			7,
			"elastic",
			"docs",
			new PrCheckOverrides(),
			TestContext.Current!.Execution.CancellationToken
		);

		pr.LabelsKnown.Should().BeFalse();
	}

	[Test]
	public async Task ResolveAsync_TitleOption_WinsOverTheEventPayload()
	{
		var (resolver, _) = Create(Payload(7, "elastic/docs", maintainerCanModify: false));

		var context = await resolver.ResolveAsync(
			Collector,
			7,
			"elastic",
			"docs",
			new PrCheckOverrides { Title = "From the option" },
			TestContext.Current!.Execution.CancellationToken
		);

		context.Title.Should().Be("From the option");
	}

	[Test]
	[Arguments("not json")]
	[Arguments("""{ "action": "workflow_dispatch" }""")]
	public async Task ResolveAsync_UnusableEventFile_FallsBackToTheApiAndWarnsAboutTheFile(string content)
	{
		var (resolver, api) = Create(content);

		var context = await resolver.ResolveAsync(
			Collector,
			7,
			"elastic",
			"docs",
			new PrCheckOverrides(),
			TestContext.Current!.Execution.CancellationToken
		);

		context.Title.Should().Be("From the API");
		A.CallTo(() => api.FetchPrInfoAsync(A<string>._, A<string?>._, A<string?>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
		var warning = Collector.Diagnostics.Should().ContainSingle().Which;
		warning.Severity.Should().Be(Severity.Warning);
		warning.File.Should().Be(EventPath);
		warning
			.Message
			.Should()
			.StartWith("The GitHub event file cannot be used: ")
			.And
			.EndWith("Reading the pull request from the GitHub API instead.");
	}

	[Test]
	public async Task ResolveAsync_NoEventFile_FallsBackToTheApiWithoutWarning()
	{
		var (resolver, _) = Create(null);

		_ = await resolver.ResolveAsync(
			Collector,
			7,
			"elastic",
			"docs",
			new PrCheckOverrides(),
			TestContext.Current!.Execution.CancellationToken
		);

		Collector.Diagnostics.Should().BeEmpty();
	}
}
