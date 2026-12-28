// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The releases of a world's GitHub behind <see cref="IGitHubReleaseService"/>, versioned as the release notes registry of the same world is.</summary>
public class FakeGitHubReleaseTests
{
	private static (FakeGitHub Github, FakeGitHubReleaseService Service, string Product) Create(int releases = 3)
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(5).Build();
		var github = FakeGitHub.For(world, releasesPerProduct: releases);
		return (github, github.CreateReleaseService(), github.Releases[0].Repository);
	}

	[Test]
	public async Task FetchRelease_WithoutAVersion_IsTheLatestAndWithOneIsThatRelease(CancellationToken ct)
	{
		var (_, service, product) = Create();

		var latest = await service.FetchReleaseAsync(FakeGitHub.Owner, product, null, ct);
		var byTag = await service.FetchReleaseAsync(FakeGitHub.Owner, product, "v9.2.0", ct);
		var byVersion = await service.FetchReleaseAsync(FakeGitHub.Owner, product, "9.2.0", ct);

		latest!.TagName.Should().Be("v9.3.0");
		byTag!.TagName.Should().Be("v9.2.0");
		byVersion.Should().BeEquivalentTo(byTag);
		(await service.FetchReleaseAsync(FakeGitHub.Owner, product, "9.9.9", ct)).Should().BeNull();
	}

	[Test]
	public async Task FetchReleases_AsksForTheNewestFirst_AndTheBodyListsThePullRequestsOfTheRepository(CancellationToken ct)
	{
		var (github, service, product) = Create();

		var releases = await service.FetchReleasesAsync(FakeGitHub.Owner, product, 2, ct);

		releases.Select(r => r.TagName).Should().Equal("v9.3.0", "v9.2.0");
		foreach (var pr in github.PullRequests.Where(p => p.Repository == product))
			releases[0].Body.Should().Contain(pr.Url);
	}

	[Test]
	public async Task FetchPreviousTag_OfEachRelease_IsTheOneBeforeIt(CancellationToken ct)
	{
		var (_, service, product) = Create();

		var second = await service.FetchPreviousTagAsync(FakeGitHub.Owner, product, "v9.2.0", ct);
		var first = await service.FetchPreviousTagAsync(FakeGitHub.Owner, product, "v9.1.0", ct);
		var unknown = await service.FetchPreviousTagAsync(FakeGitHub.Owner, product, "v1.0.0", ct);

		second.Should().Be(PreviousTagResult.Found("v9.1.0"));
		first.Status.Should().Be(PreviousTagStatus.FirstRelease);
		unknown.Status.Should().Be(PreviousTagStatus.LookupFailed);
	}

	[Test]
	public async Task FetchInitialCommit_OfAKnownTag_IsDerivedFromTheTag(CancellationToken ct)
	{
		var (_, service, product) = Create();

		(await service.FetchInitialCommitAsync(FakeGitHub.Owner, product, "v9.1.0", ct)).Should().Be(
			FakeGitHubReleaseService.InitialCommitOf("v9.1.0")
		);
		(await service.FetchInitialCommitAsync(FakeGitHub.Owner, product, "v0.0.1", ct)).Should().BeNull();
	}
}
