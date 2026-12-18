// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Refactor.Tracking;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Markdown.Tests.Tracking;

/// <summary>Runs <c>diff validate</c> on a mock file system with a fake tracker: no temp folder and no git.</summary>
public class LocalChangeTrackingInMemoryTests
{
	private sealed class FakeTracker(params GitChange[] changes) : IRepositoryTracker
	{
		public IReadOnlyCollection<GitChange> GetChangedFiles() => changes;
	}

	[Test]
	public async Task ValidateRedirects_OnAMockCheckout_UsesTheGivenFileSystemAndTracker()
	{
		var fs = new MockFileSystem(new Dictionary<string, MockFileData>
		{
			["/repo/.git/HEAD"] = new("ref: refs/heads/main\n"),
			["/repo/docset.yml"] = new("project: test\ntoc:\n- file: index.md\n"),
			["/repo/index.md"] = new("# Home"),
			["/repo/redirects.yml"] = new("redirects: {}\n")
		});
		var collector = new TestDiagnosticsCollector();
		_ = collector.StartAsync(TestContext.Current!.Execution.CancellationToken);
		var tracked = new List<string>();
		var service = new LocalChangeTrackingService(new TestLoggerFactory(), TestHelpers.CreateConfigurationContext(
			fs
		), resolveFileSystem: path => DocumentationFileSystem.Resolve(path, new DocumentationScopeOptions { Inner = fs }), trackerFactory: (
			root,
			relativePath
		) =>
		{
			tracked.Add($"{root.FullName}|{relativePath}");
			return new FakeTracker(new GitChange("old-page.md", GitChangeType.Deleted));
		});

		var scoped = DocumentationFileSystem.Resolve("/repo", new DocumentationScopeOptions { Inner = fs });
		var ok = await service.ValidateRedirects(collector, "/repo", scoped);

		ok.Should().BeFalse();
		var root = fs.DirectoryInfo.New("/repo").FullName;
		tracked.Should().Equal($"{root}|.");
		collector
			.Diagnostics
			.ToSnapshotText()
			.Replace('\\', '/')
			.Replace(root.Replace('\\', '/'), "/repo")
			.Should()
			.MatchInlineSnapshot(
				"error /repo/redirects.yml Missing 'old-page.md' in redirects.yml. 'old-page.md' was deleted but it has no redirect targets. This will lead to broken links."
			);
	}
}
