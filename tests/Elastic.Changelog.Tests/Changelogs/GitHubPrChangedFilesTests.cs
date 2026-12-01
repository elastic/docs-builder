// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using AwesomeAssertions;
using Elastic.Changelog.GitHub;

namespace Elastic.Changelog.Tests.Changelogs;

public class GitHubPrChangedFilesTests : ChangelogTestBase
{
	private sealed class StubHandler(string json) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
	}

	[Test]
	public async Task FetchChangedFilesAsync_ListsTheDestinationOfARenameAndSkipsRemovedFiles()
	{
		// language=json
		const string json =
			"""
			[
			  { "filename": "docs/changelog/added.yaml", "status": "added" },
			  { "filename": "docs/changelog/modified.yaml", "status": "modified" },
			  { "filename": "docs/changelog/note-renamed.yml", "previous_filename": "docs/other/old.yml", "status": "renamed" },
			  { "filename": "docs/changelog/copied.yaml", "status": "copied" },
			  { "filename": "docs/changelog/changed.yaml", "status": "changed" },
			  { "filename": "docs/changelog/removed.yaml", "status": "removed" },
			  { "filename": "docs/changelog/unchanged.yaml", "status": "unchanged" }
			]
			""";
		var service = new GitHubPrService(LoggerFactory, new GitHubApiTransport(new StubHandler(json), "test-token"));

		var files = await service.FetchChangedFilesAsync("elastic", "repo", 42, TestContext.Current!.Execution.CancellationToken);

		files.Should().Equal(
			"docs/changelog/added.yaml",
			"docs/changelog/modified.yaml",
			"docs/changelog/note-renamed.yml",
			"docs/changelog/copied.yaml",
			"docs/changelog/changed.yaml"
		);
	}

	[Test]
	public async Task FetchRemovedFilesAsync_ListsRemovedFilesAndTheOldPathOfARename()
	{
		// language=json
		const string json =
			"""
			[
			  { "filename": "docs/changelog/added.yaml", "status": "added" },
			  { "filename": "docs/changelog/note-renamed.yml", "previous_filename": "docs/other/old.yml", "status": "renamed" },
			  { "filename": "docs/changelog/removed.yaml", "status": "removed" }
			]
			""";
		var service = new GitHubPrService(LoggerFactory, new GitHubApiTransport(new StubHandler(json), "test-token"));

		var files = await service.FetchRemovedFilesAsync("elastic", "repo", 42, TestContext.Current!.Execution.CancellationToken);

		files.Should().Equal("docs/other/old.yml", "docs/changelog/removed.yaml");
	}
}
