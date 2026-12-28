// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The sticky changelog comment of a world's pull requests, behind <c>IGitHubCommentService</c>.</summary>
public class FakeGitHubCommentTests
{
	private static (FakeGitHubCommentService Service, FakePullRequest First, FakePullRequest Second) Create()
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(5).Build();
		var github = FakeGitHub.For(world);
		var prs = github.PullRequests.ToList();
		return (github.CreateCommentService(), prs[0], prs[1]);
	}

	[Test]
	public async Task Upsert_Twice_EditsTheCommentInPlaceAndKeepsItsNodeId(CancellationToken ct)
	{
		var (service, pr, other) = Create();

		var first = await service.UpsertStickyCommentAsync(pr.Owner, pr.Repository, pr.Number, "one", ct);
		var second = await service.UpsertStickyCommentAsync(pr.Owner, pr.Repository, pr.Number, "two", ct);
		var elsewhere = await service.UpsertStickyCommentAsync(other.Owner, other.Repository, other.Number, "other", ct);

		second.Should().Be(first);
		elsewhere.Should().NotBe(first);
		service.Comments.Select(c => (c.PullRequest, c.Body)).Should().BeEquivalentTo([(pr.Number, "two"), (other.Number, "other")]);
	}

	[Test]
	public async Task Upsert_OnAPullRequestThatIsNotInTheWorld_FailsAndWritesNothing(CancellationToken ct)
	{
		var (service, pr, _) = Create();

		(await service.UpsertStickyCommentAsync(pr.Owner, pr.Repository, 999, "x", ct)).Should().BeNull();
		(await service.DeleteStickyCommentAsync(pr.Owner, pr.Repository, 999, ct)).Should().BeFalse();

		service.Comments.Should().BeEmpty();
	}

	[Test]
	public async Task Delete_RemovesTheCommentAndIsFineWhenThereIsNone(CancellationToken ct)
	{
		var (service, pr, _) = Create();
		_ = await service.UpsertStickyCommentAsync(pr.Owner, pr.Repository, pr.Number, "x", ct);

		(await service.DeleteStickyCommentAsync(pr.Owner, pr.Repository, pr.Number, ct)).Should().BeTrue();
		(await service.DeleteStickyCommentAsync(pr.Owner, pr.Repository, pr.Number, ct)).Should().BeTrue();

		service.Comments.Should().BeEmpty();
	}

	[Test]
	public async Task MinimizeAndUnminimize_ToggleTheComment_AndRefuseAnUnknownNode(CancellationToken ct)
	{
		var (service, pr, _) = Create();
		var node = (await service.UpsertStickyCommentAsync(pr.Owner, pr.Repository, pr.Number, "x", ct))!;

		(await service.MinimizeCommentAsync(node, ct)).Should().BeTrue();
		service.Comments.Single().Minimized.Should().BeTrue();
		(await service.UnminimizeCommentAsync(node, ct)).Should().BeTrue();
		service.Comments.Single().Minimized.Should().BeFalse();
		(await service.MinimizeCommentAsync("IC_unknown", ct)).Should().BeFalse();
	}
}
