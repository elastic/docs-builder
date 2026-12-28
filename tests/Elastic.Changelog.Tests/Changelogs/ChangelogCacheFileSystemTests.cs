// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Changelog.Caching;
using Elastic.Changelog.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>The changelog cache lives in the file system it is given: a run in memory leaves nothing on the real disk.</summary>
public class ChangelogCacheFileSystemTests
{
	private static readonly string Directory = Path.GetFullPath("/world/changelog-cache");
	private static readonly DateTimeOffset Updated = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

	[Test]
	public async Task SavedBackports_AreReadBackByAFreshCacheOverTheSameFileSystem()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var fileSystem = new MockFileSystem();
		var first = new ChangelogCache(Directory, NullLogger.Instance, fileSystem: fileSystem);
		first.Backports("elastic", "widget").Set(
			20,
			Updated,
			new CachedBackport(new BackportRoots([5], BackportRootRoute.Title, RoutesDisagree: false))
		);

		await first.SaveAsync(ct);
		var second = new ChangelogCache(Directory, NullLogger.Instance, fileSystem: fileSystem);

		fileSystem.AllFiles.Should().ContainSingle().Which.Should().EndWith("backports.json");
		second.Backports("elastic", "widget").TryGet(20, Updated, out var roots).Should().BeTrue();
		roots.Roots!.Roots.Should().Equal(5);
		System.IO.Directory.Exists(Directory).Should().BeFalse("the real disk was not touched");
	}
}
