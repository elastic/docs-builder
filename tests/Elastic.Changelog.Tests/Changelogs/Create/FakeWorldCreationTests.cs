// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Creation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.Testing;

namespace Elastic.Changelog.Tests.Changelogs.Create;

/// <summary>The real creation service over the pull requests of a generated world, through the world's fake <c>IGitHubPrService</c>.</summary>
[NotInParallel]
public class FakeWorldCreationTests() : ChangelogTestBase()
{
	// language=yaml
	private const string Config =
		"""
		pivot:
		  types:
		    feature: ">feature"
		    enhancement: ">enhancement"
		    bug-fix: ">bug"
		    breaking-change:
		lifecycles:
		  - preview
		  - beta
		  - ga
		""";

	[Test]
	public async Task CreateChangelog_ForEveryPullRequestOfAProductOfAWorld_WritesOneEntryPerPullRequestWithItsTitle()
	{
		var world = FakeWorldBuilder.Create().Product("elasticsearch").Size(WorldSize.Small).Seed(3).Build();
		var github = FakeGitHub.For(world, pullRequestsPerProduct: 3);
		var pullRequests = github.PullRequests.Where(p => p.Repository == "elasticsearch").OrderBy(p => p.Number).ToList();
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "creation");
		FileSystem.Directory.CreateDirectory(configDir);
		var configPath = FileSystem.Path.Join(configDir, "changelog.yml");
		await FileSystem.File.WriteAllTextAsync(configPath, Config, TestContext.Current!.Execution.CancellationToken);
		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "entries");
		var service = new ChangelogCreationService(LoggerFactory, ConfigurationContext, FileSystem, github.CreatePrService());

		var created = false;
		var report = await NoIoGuard.RunAsync(
			async () => created = await service.CreateChangelog(
				Collector,
				new CreateChangelogArguments
				{
					Prs = [.. pullRequests.Select(p => p.Url)],
					Products = [new ProductArgument { Product = "elasticsearch", Lifecycle = "ga" }],
					Config = configPath,
					Output = output
				},
				TestContext.Current!.Execution.CancellationToken
			)
		);

		report.IsClean.Should().BeTrue(report.ToString());

		Collector.Diagnostics.Select(d => d.Message).Should().BeEmpty();
		created.Should().BeTrue();
		var files = FileSystem.Directory.GetFiles(output, "*.yaml");
		files.Should().HaveCount(pullRequests.Count);
		var contents = new List<string>();
		foreach (var file in files)
			contents.Add(await FileSystem.File.ReadAllTextAsync(file, TestContext.Current!.Execution.CancellationToken));
		foreach (var pr in pullRequests)
		{
			var entry = contents.Single(c => c.Contains(pr.Url, StringComparison.Ordinal));
			entry.Should().Contain($"title: {pr.Title}");
			entry.Should().Contain($"type: {TypeOf(pr)}");
		}
	}

	private static string TypeOf(FakePullRequest pr) =>
		pr.Labels.Contains(">feature") ? "feature" : pr.Labels.Contains(">enhancement") ? "enhancement" : "bug-fix";
}
