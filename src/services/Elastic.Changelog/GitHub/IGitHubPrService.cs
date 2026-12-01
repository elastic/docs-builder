// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Changelog.GitHub;

/// <summary>
/// Service interface for fetching pull request and issue information from GitHub
/// </summary>
public interface IGitHubPrService
{
	/// <summary>
	/// Fetches pull request information from GitHub
	/// </summary>
	/// <param name="prUrl">The PR URL (e.g., https://github.com/owner/repo/pull/123, owner/repo#123, or just a number if owner/repo are provided)</param>
	/// <param name="owner">Optional: GitHub repository owner (used when prUrl is just a number)</param>
	/// <param name="repo">Optional: GitHub repository name (used when prUrl is just a number)</param>
	/// <param name="ctx">Cancellation token</param>
	/// <returns>PR information or null if fetch fails</returns>
	Task<GitHubPrInfo?> FetchPrInfoAsync(string prUrl, string? owner = null, string? repo = null, CancellationToken ctx = default);

	/// <summary>
	/// Fetches issue information from GitHub
	/// </summary>
	/// <param name="issueUrl">The issue URL (e.g., https://github.com/owner/repo/issues/123, owner/repo#123, or just a number if owner/repo are provided)</param>
	/// <param name="owner">Optional: GitHub repository owner (used when issueUrl is just a number)</param>
	/// <param name="repo">Optional: GitHub repository name (used when issueUrl is just a number)</param>
	/// <param name="ctx">Cancellation token</param>
	/// <returns>Issue information or null if fetch fails</returns>
	Task<GitHubIssueInfo?> FetchIssueInfoAsync(string issueUrl, string? owner = null, string? repo = null, CancellationToken ctx = default);

	/// <summary>Returns the author login of a specific commit (for bot-loop detection in CI).</summary>
	Task<string?> FetchCommitAuthorAsync(string owner, string repo, string sha, CancellationToken ctx = default);

	/// <summary>Returns the author login of the last commit that touched a file (for manual-edit detection in CI).</summary>
	Task<string?> FetchLastFileCommitAuthorAsync(
		string owner,
		string repo,
		string filePath,
		string branch,
		CancellationToken ctx = default
	);

	/// <summary>
	/// Fetches the list of files changed by a pull request that exist in its head: added, modified, changed, and the destination of a
	/// rename or a copy. A removed file is not listed.
	/// Returns null when the API call fails — callers decide whether that is fatal.
	/// </summary>
	Task<IReadOnlyList<string>?> FetchChangedFilesAsync(string owner, string repo, int prNumber, CancellationToken ctx = default);

	/// <summary>
	/// Fetches the paths a pull request takes out of the tree: the removed files, and the old path of a rename.
	/// Returns null when the API call fails.
	/// </summary>
	Task<IReadOnlyList<string>?> FetchRemovedFilesAsync(string owner, string repo, int prNumber, CancellationToken ctx = default);

	/// <summary>
	/// Checks whether each PR number in <paramref name="numbers"/> exists in the repository.
	/// Returns a dictionary of number → exists. Numbers that cannot be determined (transport failure)
	/// are omitted from the result — callers must treat omission as "unknown", not "absent".
	/// </summary>
	Task<IReadOnlyDictionary<int, bool>> CheckPullRequestsExistAsync(
		string owner,
		string repo,
		IReadOnlyList<int> numbers,
		CancellationToken ctx = default
	);
}
