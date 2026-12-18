// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>A range of a world's GitHub, summarised: the flow that turns a release's pull requests into changelog entries, with no GitHub.</summary>
public class FakeGitHubSummaryTests
{
	[Test]
	public async Task Get_OfTheRangeBetweenTwoReleases_SummarisesEachPullRequestFromItsBody(CancellationToken ct)
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(5).Build();
		var github = FakeGitHub.For(world, pullRequestsPerProduct: 4, releasesPerProduct: 2);
		var product = github.Releases[0].Repository;
		var collector = new DiagnosticsCollector([]);

		var range = await github.CreateCommitRangeService().ResolvePullRequestsAsync(
			collector,
			new CommitRangeArguments { Owner = FakeGitHub.Owner, Repo = product, StartRef = "v9.1.0", EndRef = "v9.2.0" },
			ct
		);
		var summaries = await github.CreateSummaryProvider().GetAsync(collector, FakeGitHub.Owner, product, range!.PullRequests, ct);

		summaries!.Keys.Should().BeEquivalentTo(range.PullRequests.Select(p => p.Number));
		foreach (var pr in range.PullRequests)
		{
			var summary = summaries[pr.Number]!;
			summary.Title.Should().Be(pr.Title);
			summary.Labels.Should().BeEquivalentTo(pr.Labels);
			summary.ReleaseNote.Content.Should().Be($"Change {pr.Number} of {product} is released.");
			summary.LinkedIssues.Should().ContainSingle().Which.Should().EndWith($"/issues/{pr.Number}");
			(summary.Impact is not null).Should().Be(pr.Number % 2 == 0);
			(summary.Action is not null).Should().Be(pr.Number % 2 == 0);
		}
		collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task Get_OfAPullRequestThatDoesNotExist_IsNullForThatNumberOnly(CancellationToken ct)
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(5).Build();
		var github = FakeGitHub.For(world);
		var product = github.Releases[0].Repository;
		var asked = new[] { 1, 999 }.Select(
			n => new CommitRangePullRequest { Number = n, Url = $"https://github.com/elastic/{product}/pull/{n}", CommitShas = [] }
		).ToList();

		var summaries = await github.CreateSummaryProvider().GetAsync(new DiagnosticsCollector([]), FakeGitHub.Owner, product, asked, ct);

		summaries![1].Should().NotBeNull();
		summaries[999].Should().BeNull();
	}
}
