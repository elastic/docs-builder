// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Serverless;
using Elastic.Changelog.Tests.Changelogs;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Serverless;

/// <summary>A serverless bundle is written, renamed and cleaned up in the file system the bundler is given: nothing reaches the real disk.</summary>
public class ServerlessBundlerTests() : ChangelogTestBase()
{
	// language=yaml
	private const string RepositoryChangelogYaml =
		"""
		pivot:
		  types:
		    feature: ">feature"
		    bug-fix: ">bug"
		    breaking-change: ">breaking"
		    deprecation: ">deprecation"
		bundle:
		  repo: kibana
		  owner: elastic
		  profiles:
		    serverless-release:
		      output_products: "cloud-serverless {version}"
		""";

	// language=yaml
	private const string PoolEntry =
		"""
		title: Faster dashboards
		type: feature
		products:
		  - product: cloud-serverless
		    target: 2026-08-13
		    lifecycle: ga
		""";

	private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(responder(request));
	}

	private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

	private ChangelogBundlingService BundlingService()
	{
		using var cdn = new Stub(request =>
		{
			var path = request.RequestUri!.AbsolutePath;
			if (path.EndsWith("/registry.json", StringComparison.Ordinal))
				return Ok("""{ "schema_version": 1, "product": "kibana", "bundles": [ { "file": "100.yaml" } ] }""");
			return path.EndsWith("100.yaml", StringComparison.Ordinal) ? Ok(PoolEntry) : new HttpResponseMessage(HttpStatusCode.NotFound);
		});
		var range = A.Fake<IGitHubCommitRangeService>();
		_ = A.CallTo(
			() => range.ResolvePullRequestsAsync(A<IDiagnosticsCollector>._, A<CommitRangeArguments>._, A<Cancel>._)
		).Returns(new CommitRangeResolution
		{
			TotalCommits = 1,
			PullRequests =
			[
				new CommitRangePullRequest { Number = 100, Url = "https://github.com/elastic/kibana/pull/100", CommitShas = ["sha-100"] }
			],
			CommitsWithoutPullRequest = []
		});
		return new ChangelogBundlingService(
			LoggerFactory,
			FileSystem,
			ConfigurationContext,
			new CdnChangelogEntryFetcher(new TestLoggerFactory(), cdn, sleep: (_, _) => Task.CompletedTask),
			A.Fake<IGitHubPrService>(),
			range
		);
	}

	[Test]
	public async Task BundleAsync_WritesRenamesAndCleansUpInTheGivenFileSystem()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		_ = FileSystem.Directory.CreateDirectory(output);
		using var github = new HttpClient(new Stub(_ => Ok(RepositoryChangelogYaml)))
		{
			BaseAddress = new Uri("https://api.github.example.test/")
		};
		var bundler = new ServerlessBundler(
			LoggerFactory,
			Collector,
			ConfigurationContext,
			github,
			fileSystem: FileSystem,
			bundlingService: BundlingService()
		);

		var result = await bundler.BundleAsync(
			new ServerlessBundleRequest(
				ServerlessPromotion.Services["kibana"],
				"start-ref",
				"end-ref-0123456789",
				"2026-08-13",
				new DirectoryInfo(output)
			)
			{ ShortRefOf = "abcdef0123456789" },
			ct
		);

		Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		result.Success.Should().BeTrue();
		FileSystem
			.Directory
			.GetFiles(output)
			.Select(f => FileSystem.Path.GetFileName(f))
			.Should()
			.Equal("kibana-cloud-serverless-2026-08-13-abcdef012345.yaml");
		result.Paths.Should().ContainSingle().Which.Should().EndWith("kibana-cloud-serverless-2026-08-13-abcdef012345.yaml");
		System.IO.Directory.Exists(output).Should().BeFalse("the real disk was not touched");
	}
}
