// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using Elastic.Changelog.GitHub;

namespace Elastic.Documentation.Fakes;

/// <summary>One sticky comment of a <see cref="FakeGitHubCommentService"/>.</summary>
public sealed record FakeComment(string Owner, string Repository, int PullRequest, string NodeId, string Body, bool Minimized);

/// <summary>
/// The sticky changelog comments of the pull requests of a <see cref="FakeGitHub"/> behind <see cref="IGitHubCommentService"/>, kept in
/// memory so a test reads what a run commented. A pull request has at most one sticky comment: upserting edits it in place and keeps its
/// node id, as the real service does. A pull request that is not in the world cannot be commented on, which is a failed operation.
/// </summary>
public sealed class FakeGitHubCommentService(FakeGitHub github) : IGitHubCommentService
{
	private readonly Dictionary<(string Owner, string Repository, int PullRequest), FakeComment> _comments = [];
	private int _nextId;

	/// <summary>The comments now on the pull requests, in the order they were first written.</summary>
	public IReadOnlyList<FakeComment> Comments => [.. _comments.Values.OrderBy(c => c.NodeId, StringComparer.Ordinal)];

	public Task<string?> UpsertStickyCommentAsync(string owner, string repo, int prNumber, string body, Cancel ctx = default)
	{
		if (!Exists(owner, repo, prNumber))
			return Task.FromResult<string?>(null);

		var key = (owner, repo, prNumber);
		var nodeId = _comments.TryGetValue(key, out var existing) ? existing.NodeId : NextNodeId();
		_comments[key] = new FakeComment(owner, repo, prNumber, nodeId, body, existing?.Minimized ?? false);
		return Task.FromResult<string?>(nodeId);
	}

	public Task<bool> DeleteStickyCommentAsync(string owner, string repo, int prNumber, Cancel ctx = default)
	{
		if (!Exists(owner, repo, prNumber))
			return Task.FromResult(false);

		_ = _comments.Remove((owner, repo, prNumber));
		return Task.FromResult(true);
	}

	public Task<bool> MinimizeCommentAsync(string nodeId, Cancel ctx = default) => Task.FromResult(SetMinimized(nodeId, true));

	public Task<bool> UnminimizeCommentAsync(string nodeId, Cancel ctx = default) => Task.FromResult(SetMinimized(nodeId, false));

	private bool SetMinimized(string nodeId, bool minimized)
	{
		var comment = _comments.Values.FirstOrDefault(c => c.NodeId == nodeId);
		if (comment is null)
			return false;
		_comments[(comment.Owner, comment.Repository, comment.PullRequest)] = comment with { Minimized = minimized };
		return true;
	}

	private bool Exists(string owner, string repo, int number) =>
		github.PullRequests.Any(p => p.Owner == owner && p.Repository == repo && p.Number == number);

	private string NextNodeId() => $"IC_fake{(++_nextId).ToString("D4", CultureInfo.InvariantCulture)}";
}
