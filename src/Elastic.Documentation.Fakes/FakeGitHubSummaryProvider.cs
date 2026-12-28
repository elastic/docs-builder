// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Changelog;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// The pull request summaries of a <see cref="FakeGitHub"/> behind <see cref="IPullRequestSummaryProvider"/>, with no HTTP in between. The
/// release note, impact and action come from the pull request's body through the real <see cref="ReleaseNotesExtractor"/>, so what a world
/// writes in a body is what the changelog flow reads out of it. How the real provider batches its GraphQL reads stays its own business.
/// </summary>
public sealed class FakeGitHubSummaryProvider(FakeGitHub github) : IPullRequestSummaryProvider
{
	public Task<IReadOnlyDictionary<int, PullRequestSummary?>?> GetAsync(
		IDiagnosticsCollector collector,
		string owner,
		string repo,
		IReadOnlyCollection<CommitRangePullRequest> pullRequests,
		Cancel ctx
	) =>
		Task.FromResult<IReadOnlyDictionary<int, PullRequestSummary?>?>(
			pullRequests.Select(p => p.Number).Distinct().ToDictionary(number => number, number => Summarize(owner, repo, number))
		);

	private PullRequestSummary? Summarize(string owner, string repo, int number)
	{
		var pr = github.PullRequests.FirstOrDefault(p => p.Owner == owner && p.Repository == repo && p.Number == number);
		return pr is null
			? null
			: new PullRequestSummary(
				pr.Number,
				pr.Title,
				pr.Labels,
				ReleaseNotesExtractor.ExtractReleaseNote(pr.Body),
				[$"https://github.com/{pr.Owner}/{pr.Repository}/issues/{pr.Number}"],
				ReleaseNotesExtractor.FindImpact(pr.Body),
				ReleaseNotesExtractor.FindAction(pr.Body)
			);
	}
}
