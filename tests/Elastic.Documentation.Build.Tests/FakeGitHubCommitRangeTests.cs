// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The commit ranges between the releases of a world's GitHub, behind <see cref="IGitHubCommitRangeService"/>.</summary>
public class FakeGitHubCommitRangeTests
{
	private static (FakeGitHub Github, FakeGitHubCommitRangeService Service, string Product) Create()
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(5).Build();
		var github = FakeGitHub.For(world, pullRequestsPerProduct: 6, releasesPerProduct: 3);
		return (github, github.CreateCommitRangeService(), github.Releases[0].Repository);
	}

	private static CommitRangeArguments Args(string product, string start, string end) =>
		new() { Owner = FakeGitHub.Owner, Repo = product, StartRef = start, EndRef = end };

	[Test]
	public async Task Resolve_BetweenTwoReleases_HoldsThePullRequestsOfTheReleasesAfterTheStart(CancellationToken ct)
	{
		var (github, service, product) = Create();
		var collector = new DiagnosticsCollector([]);

		var range = await service.ResolvePullRequestsAsync(collector, Args(product, "v9.1.0", "v9.3.0"), ct);

		var expected = github
			.PullRequests
			.Where(pr => pr.Repository == product && github.ReleaseOf(pr).Tag != "v9.1.0")
			.Select(pr => pr.Number)
			.Order()
			.ToArray();
		expected.Should().HaveCount(4);
		range!.PullRequests.Select(pr => pr.Number).Should().Equal(expected);
		range.TotalCommits.Should().Be(4);
		range.PullRequests.Should().OnlyContain(pr => pr.Title != null && pr.Labels.Count > 0 && pr.CommitShas.Count == 1);
		collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task Resolve_OfConsecutiveRanges_PartitionsThePullRequestsOfTheWorld(CancellationToken ct)
	{
		var (github, service, product) = Create();
		var collector = new DiagnosticsCollector([]);

		var first = await service.ResolvePullRequestsAsync(collector, Args(product, "v9.1.0", "v9.2.0"), ct);
		var second = await service.ResolvePullRequestsAsync(collector, Args(product, "v9.2.0", "v9.3.0"), ct);

		first!
			.PullRequests
			.Select(p => p.Number)
			.Concat(second!.PullRequests.Select(p => p.Number))
			.Order()
			.Should()
			.Equal(
				github
					.PullRequests
					.Where(pr => pr.Repository == product && github.ReleaseOf(pr).Tag != "v9.1.0")
					.Select(pr => pr.Number)
					.Order()
			);
		first.PullRequests.Select(p => p.Number).Intersect(second.PullRequests.Select(p => p.Number)).Should().BeEmpty();
	}

	[Test]
	[Arguments("v9.1.0", "v0.0.1")]
	[Arguments("v0.0.1", "v9.3.0")]
	[Arguments("v9.3.0", "v9.1.0")]
	public async Task Resolve_OfARefThatIsNotAReleaseOrABackwardsRange_IsAnErrorAndNoRange(string start, string end, CancellationToken ct)
	{
		var (_, service, product) = Create();
		var collector = new DiagnosticsCollector([]);

		var range = await service.ResolvePullRequestsAsync(collector, Args(product, start, end), ct);

		range.Should().BeNull();
		collector.Errors.Should().Be(1);
	}
}
