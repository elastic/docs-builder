// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text.RegularExpressions;
using Elastic.Changelog.GitHub;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// The pull requests of a <see cref="FakeGitHub"/> behind <see cref="IGitHubPrService"/>, with no HTTP in between. How the real service asks
/// GitHub (REST for a pull request, GraphQL for whether numbers exist) is its own business, so a test that only needs the answers swaps
/// the whole service and the fake needs to know nothing about either. <see cref="FakeGitHub.Handler"/> is for a test that wants the real
/// service and its parsing.
/// </summary>
public sealed partial class FakeGitHubPrService(FakeGitHub github) : IGitHubPrService
{
	public Task<GitHubPrInfo?> FetchPrInfoAsync(string prUrl, string? owner = null, string? repo = null, CancellationToken ctx = default)
	{
		var pr = Find(prUrl, owner, repo);
		return Task.FromResult(
			pr is null
				? null
				: new GitHubPrInfo
				{
					Title = pr.Title,
					Body = pr.Body,
					Labels = pr.Labels,
					LinkedIssues = [$"https://github.com/{pr.Owner}/{pr.Repository}/issues/{pr.Number}"],
					HeadSha = pr.HeadSha,
					HeadRef = pr.HeadRef,
					IsFork = false
				}
		);
	}

	public Task<GitHubIssueInfo?> FetchIssueInfoAsync(
		string issueUrl,
		string? owner = null,
		string? repo = null,
		CancellationToken ctx = default
	)
	{
		var pr = Find(issueUrl, owner, repo);
		return Task.FromResult(
			pr is null ? null : new GitHubIssueInfo { Title = $"Issue {pr.Number} of {pr.Repository}", Labels = pr.Labels }
		);
	}

	public Task<string?> FetchCommitAuthorAsync(string owner, string repo, string sha, CancellationToken ctx = default) =>
		Task.FromResult<string?>(null);

	public Task<string?> FetchLastFileCommitAuthorAsync(
		string owner,
		string repo,
		string filePath,
		string branch,
		CancellationToken ctx = default
	) => Task.FromResult<string?>(null);

	public Task<IReadOnlyList<string>?> FetchChangedFilesAsync(string owner, string repo, int prNumber, CancellationToken ctx = default) =>
		Task.FromResult<IReadOnlyList<string>?>(Find(owner, repo, prNumber)?.Files);

	public Task<IReadOnlyList<string>?> FetchRemovedFilesAsync(string owner, string repo, int prNumber, CancellationToken ctx = default) =>
		Task.FromResult<IReadOnlyList<string>?>(Find(owner, repo, prNumber) is null ? null : []);

	public Task<IReadOnlyDictionary<int, bool>> CheckPullRequestsExistAsync(
		string owner,
		string repo,
		IReadOnlyList<int> numbers,
		CancellationToken ctx = default
	) => Task.FromResult<IReadOnlyDictionary<int, bool>>(numbers.Distinct().ToDictionary(n => n, n => Find(owner, repo, n) is not null));

	private FakePullRequest? Find(string owner, string repo, int number) =>
		github.PullRequests.FirstOrDefault(p => p.Owner == owner && p.Repository == repo && p.Number == number);

	private FakePullRequest? Find(string reference, string? owner, string? repo)
	{
		var match = Reference().Match(reference);
		if (match.Success)
			return Find(
				match.Groups["owner"].Value,
				match.Groups["repo"].Value,
				int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture)
			);
		return int.TryParse(reference, CultureInfo.InvariantCulture, out var number) && owner is not null && repo is not null
			? Find(owner, repo, number)
			: null;
	}

	// https://github.com/{owner}/{repo}/pull/{n}, https://github.com/{owner}/{repo}/issues/{n} or {owner}/{repo}#{n}
	[GeneratedRegex(@"^(?:https?://github\.com/(?<owner>[^/]+)/(?<repo>[^/]+)/(?:pull|issues)/|(?<owner>[^/#]+)/(?<repo>[^/#]+)#)(?<number>\d+)$", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex Reference();
}
