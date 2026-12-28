// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// The commit ranges of a <see cref="FakeGitHub"/> behind <see cref="IGitHubCommitRangeService"/>. A range is between two release tags of a
/// repository and holds the pull requests of the releases after the start up to and including the end (<see cref="FakeGitHub.ReleaseOf"/>),
/// each as one commit. A ref that is not a tag of the repository is reported as an error and resolves to nothing, as an unknown ref does.
/// </summary>
public sealed class FakeGitHubCommitRangeService(FakeGitHub github) : IGitHubCommitRangeService
{
	public Task<CommitRangeResolution?> ResolvePullRequestsAsync(IDiagnosticsCollector collector, CommitRangeArguments args, Cancel ctx)
	{
		var tags = github
			.Releases
			.Where(r => r.Owner == args.Owner && r.Repository == args.Repo)
			.OrderBy(r => r.PublishedAt)
			.Select(r => r.Tag)
			.ToList();
		var start = tags.IndexOf(args.StartRef);
		var end = tags.IndexOf(args.EndRef);
		if (start < 0 || end < 0 || start > end)
		{
			collector.EmitError(
				string.Empty,
				$"GitHub could not compare {args.StartRef}...{args.EndRef} in {args.Owner}/{args.Repo}: both refs must be releases and the start must not be after the end."
			);
			return Task.FromResult<CommitRangeResolution?>(null);
		}

		var pullRequests = github
			.PullRequests
			.Where(pr => pr.Owner == args.Owner && pr.Repository == args.Repo)
			.Where(pr =>
			{
				var release = tags.IndexOf(github.ReleaseOf(pr).Tag);
				return release > start && release <= end;
			})
			.OrderBy(pr => pr.Number)
			.Select(
				pr => new CommitRangePullRequest
				{
					Number = pr.Number,
					Url = pr.Url,
					CommitShas = [pr.HeadSha],
					Labels = pr.Labels,
					Title = pr.Title,
					UpdatedAt = github.ReleaseOf(pr).PublishedAt
				}
			)
			.ToList();
		return Task.FromResult<CommitRangeResolution?>(new CommitRangeResolution
		{
			TotalCommits = pullRequests.Count,
			PullRequests = pullRequests,
			CommitsWithoutPullRequest = []
		});
	}
}
