// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Security.Cryptography;
using System.Text;
using Elastic.Changelog.GitHub;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// The releases of a <see cref="FakeGitHub"/> behind <see cref="IGitHubReleaseService"/>, with no HTTP in between. A release has no assets,
/// and every tag's initial commit is derived from the tag, so a test can say what the service must return.
/// </summary>
public sealed class FakeGitHubReleaseService(FakeGitHub github) : IGitHubReleaseService
{
	public static string InitialCommitOf(string tag) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tag)))[..40];

	public Task<GitHubReleaseInfo?> FetchReleaseAsync(string owner, string repo, string? version, CancellationToken ctx = default)
	{
		var releases = Of(owner, repo);
		var release = version is null ? releases.LastOrDefault() : releases.FirstOrDefault(r => r.Tag == version || r.Tag == $"v{version}");
		return Task.FromResult(release is null ? null : ToInfo(release));
	}

	public Task<IReadOnlyList<GitHubReleaseInfo>> FetchReleasesAsync(
		string owner,
		string repo,
		int count,
		CancellationToken ctx = default
	) => Task.FromResult<IReadOnlyList<GitHubReleaseInfo>>([.. Of(owner, repo).AsEnumerable().Reverse().Take(count).Select(ToInfo)]);

	public Task<PreviousTagResult> FetchPreviousTagAsync(string owner, string repo, string currentTag, CancellationToken ctx = default)
	{
		var tags = Of(owner, repo).Select(r => r.Tag).ToList();
		var index = tags.IndexOf(currentTag);
		return Task.FromResult(index switch
		{
			< 0 => PreviousTagResult.LookupFailed,
			0 => PreviousTagResult.FirstRelease,
			_ => PreviousTagResult.Found(tags[index - 1])
		});
	}

	public Task<string?> DownloadAssetTextAsync(GitHubReleaseAsset asset, CancellationToken ctx = default) =>
		Task.FromResult<string?>(null);

	public Task<string?> FetchInitialCommitAsync(string owner, string repo, string tagRef, CancellationToken ctx = default) =>
		Task.FromResult(Of(owner, repo).Any(r => r.Tag == tagRef) ? InitialCommitOf(tagRef) : null);

	private List<FakeRelease> Of(string owner, string repo) =>
		[.. github.Releases.Where(r => r.Owner == owner && r.Repository == repo).OrderBy(r => r.PublishedAt)];

	private static GitHubReleaseInfo ToInfo(FakeRelease release) =>
		new() { TagName = release.Tag, Name = release.Tag, Body = release.Body, HtmlUrl = release.Url, PublishedAt = release.PublishedAt };
}
