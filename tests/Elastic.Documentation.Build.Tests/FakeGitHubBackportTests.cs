// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>A backport in a world's GitHub: a pull request that says what it backports, and the service that finds the original.</summary>
public class FakeGitHubBackportTests
{
	private static (FakeGitHub Github, string Product) Create()
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(5).Build();
		var github = FakeGitHub.For(world);
		return (github, github.Releases[0].Repository);
	}

	[Test]
	public async Task AddBackport_IsAPullRequestOfTheRepositoryThatNamesItsOriginal(CancellationToken ct)
	{
		var (github, product) = Create();
		var original = github.PullRequests.First(p => p.Repository == product);
		var before = github.PullRequests.Count;

		var backport = github.AddBackport(product, original.Number);

		github.PullRequests.Should().HaveCount(before + 1, "the backport is a pull request of its own and replaces none");
		github.PullRequests.Should().Contain(original);
		backport.Number.Should().BeGreaterThan(github.PullRequests.Where(p => p.Repository == product && p != backport).Max(p => p.Number));
		backport.Title.Should().Be($"[backport] {original.Title} (#{original.Number})");
		backport.Labels.Should().Contain("backport");
		var info = await github.CreatePrService().FetchPrInfoAsync(backport.Url, ctx: ct);
		info!.Body.Should().Be($"Backport of #{original.Number}");
	}

	[Test]
	public async Task ResolveRoots_OfBackportsAndOtherPullRequests_FindsTheOriginalsOnlyForBackports(CancellationToken ct)
	{
		var (github, product) = Create();
		var original = github.PullRequests.First(p => p.Repository == product);
		var backport = github.AddBackport(product, original.Number);

		var roots = await github.CreateBackportService().ResolveRootsAsync(
			new DiagnosticsCollector([]),
			FakeGitHub.Owner,
			product,
			[backport.Number, original.Number, 999],
			new Dictionary<int, DateTimeOffset>(),
			ct
		);

		roots![backport.Number]!.Roots.Should().Equal(original.Number);
		roots[backport.Number]!.Route.Should().Be(BackportRootRoute.Body);
		roots[original.Number].Should().BeNull();
		roots[999].Should().BeNull();
		roots.Keys.Should().BeEquivalentTo([backport.Number, original.Number, 999]);
	}

	[Test]
	public void AddBackport_OfAPullRequestThatDoesNotExist_Throws()
	{
		var (github, product) = Create();

		var add = () => github.AddBackport(product, 999);

		add.Should().Throw<InvalidOperationException>().WithMessage("*#999*");
	}
}
