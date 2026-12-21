// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.Testing;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// A release of a generated world bundled by the real bundling service from a commit range: the range, the pull requests, the summaries and
/// the backports all come from the world's fake GitHub, and the entries are read from no checked-in changelog.
/// </summary>
[NotInParallel]
public class FakeWorldBundleTests() : ChangelogTestBase()
{
	private async Task<(FakeWorld World, IReadOnlyList<FakePullRequest> InRange, string Bundle)> BundleReleaseAsync()
	{
		var world = FakeWorldBuilder.Create().Product("elasticsearch").Size(WorldSize.Small).Seed(3).Build();
		var github = FakeGitHub.For(world, pullRequestsPerProduct: 4, releasesPerProduct: 2);
		var inRange = github
			.PullRequests
			.Where(p => p.Repository == "elasticsearch" && github.ReleaseOf(p).Tag == "v9.2.0")
			.OrderBy(p => p.Number)
			.ToList();
		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "bundles");
		FileSystem.Directory.CreateDirectory(outputDir);
		// language=yaml
		var config =
			$$"""
			pivot:
			  types:
			    feature: ">feature"
			    enhancement: ">enhancement"
			    bug-fix: ">bug"
			    breaking-change:
			bundle:
			  output_directory: {{outputDir}}
			  repo: elasticsearch
			  owner: elastic
			  use_local_changelogs: true
			  profiles:
			    release:
			      output_products: "elasticsearch {version}"
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "bundle-config", "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, config, TestContext.Current!.Execution.CancellationToken);
		var service = new ChangelogBundlingService(
			LoggerFactory,
			FileSystem,
			ConfigurationContext,
			prService: github.CreatePrService(),
			commitRangeService: github.CreateCommitRangeService(),
			backportService: github.CreateBackportService(),
			summaries: github.CreateSummaryProvider()
		);

		var bundled = false;
		var report = await NoIoGuard.RunAsync(
			async () => bundled = await service.BundleChangelogs(
				Collector,
				new BundleChangelogsArguments
				{
					Profile = "release",
					ProfileArgument = "9.2.0",
					Config = configPath,
					StartGitRef = "v9.1.0",
					EndGitRef = "v9.2.0"
				},
				TestContext.Current!.Execution.CancellationToken
			)
		);

		report.IsClean.Should().BeTrue(report.ToString());

		Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		bundled.Should().BeTrue();
		var file = FileSystem.Directory.GetFiles(outputDir, "*.yaml", SearchOption.AllDirectories).Should().ContainSingle().Subject;
		var bundle = await FileSystem.File.ReadAllTextAsync(file, TestContext.Current!.Execution.CancellationToken);
		return (world, inRange, bundle);
	}

	[Test]
	public async Task BundleChangelogs_OfAReleaseRangeOfAWorld_HasOneEntryPerPullRequestOfTheRange()
	{
		var (_, inRange, bundle) = await BundleReleaseAsync();

		bundle.Should().Contain("git_ref: v9.2.0");
		foreach (var pr in inRange)
		{
			bundle.Should().Contain($"title: {pr.Title}");
			bundle.Should().Contain($"Change {pr.Number} of elasticsearch is released.", "the release note of its body is the description");
		}
		bundle.Split("title:").Length.Should().Be(inRange.Count + 1, "every pull request of the range, and no other, is an entry");
	}

	[Test]
	public async Task Publish_OfTheBundleOfARelease_IsFetchedBackFromTheRegistryWithItsEntries()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var (world, inRange, bundle) = await BundleReleaseAsync();
		var registry = FakeChangelogRegistry.For(world, releases: 1, entriesPerRelease: 2).Publish("elasticsearch", "9.2.0", bundle);
		using var handler = registry.Handler();
		var fetcher = new ReleaseNotesFetcher(LoggerFactory, new MockFileSystem(), EmptyEnvironmentVariables.Instance, handler);

		var fetched = await fetcher.FetchAsync(Collector, ["elasticsearch"], ctx: ct);

		Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		var published = fetched.BundlesByProduct["elasticsearch"].Single(b => b.Entries.Any(e => e.Title == inRange[0].Title));
		published.Entries.Select(e => e.Title).Should().BeEquivalentTo(inRange.Select(p => p.Title));
		fetched.BundlesByProduct["elasticsearch"].Should().HaveCount(2, "the generated 9.1.0 release is still there");
	}
}
