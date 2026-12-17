// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.Creation;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Configuration;
using FakeItEasy;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs.Create;

/// <summary>
/// Tests promotion-report parsing feeding <see cref="ChangelogCreationService"/> (same expansion
/// <c>changelog add --report</c> performs before creation).
/// </summary>
public class AddReportOptionTests() : CreateChangelogTestBase()
{
	[Test]
	public async Task CreateChangelog_FromPromotionReportHtmlFile_CreatesOneYamlPerPr()
	{
		var html =
			"""
			<html><body>
			  <a href="https://github.com/elastic/elasticsearch/pull/7001">PR #7001</a>
			  <a href="https://github.com/elastic/elasticsearch/pull/7002">PR #7002</a>
			</body></html>
			""";
		var reportFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "promotion.html");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(reportFile)!);
		await FileSystem.File.WriteAllTextAsync(reportFile, html, TestContext.Current!.Execution.CancellationToken);

		var pr1 = new GitHubPrInfo { Title = "First from report", Labels = ["type:feature"] };
		var pr2 = new GitHubPrInfo { Title = "Second from report", Labels = ["type:bug"] };
		A.CallTo(() => MockGitHubService.FetchPrInfoAsync(A<string>.That.Contains("7001"), null, null, A<CancellationToken>._)).Returns(
			pr1
		);
		A.CallTo(() => MockGitHubService.FetchPrInfoAsync(A<string>.That.Contains("7002"), null, null, A<CancellationToken>._)).Returns(
			pr2
		);

		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature: "type:feature"
			    bug-fix: "type:bug"
			    breaking-change:
			lifecycles:
			  - preview
			  - beta
			  - ga
			""";
		var configPath = await CreateConfigDirectory(configContent);

		var parser = new PromotionReportParser(LoggerFactory, FileSystem);
		var prUrls = await parser.ParseReportToPrUrlsAsync(Collector, reportFile, TestContext.Current!.Execution.CancellationToken);
		prUrls.Should().NotBeNull();
		prUrls!.Should().HaveCount(2);

		var service = CreateService();
		var input = new CreateChangelogArguments
		{
			Prs = prUrls,
			Products = [new ProductArgument { Product = "elasticsearch", Lifecycle = "ga" }],
			Config = configPath,
			Output = CreateOutputDirectory(),
		};

		var result = await service.CreateChangelog(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var outputDir = input.Output!;
		var files = FileSystem.Directory.GetFiles(outputDir, "*.yaml");
		files.Should().HaveCount(2);
		ChangelogEntryYaml
			.DumpEntries(FileSystem, outputDir)
			.Should()
			.MatchInlineSnapshot(
				"""
			=== 7001.yaml ===
			prs:
			  - "https://github.com/elastic/elasticsearch/pull/7001"
			type: feature
			products:
			  - product: elasticsearch
			    lifecycle: ga
			title: First from report
			=== 7002.yaml ===
			prs:
			  - "https://github.com/elastic/elasticsearch/pull/7002"
			type: bug-fix
			products:
			  - product: elasticsearch
			    lifecycle: ga
			title: Second from report
			"""
			);
	}

	[Test]
	public async Task PromotionReportParser_ReportFileMissing_EmitsError()
	{
		var missing = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "nope.html");
		var parser = new PromotionReportParser(LoggerFactory, FileSystem);

		var prUrls = await parser.ParseReportToPrUrlsAsync(Collector, missing, TestContext.Current!.Execution.CancellationToken);

		prUrls.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
	}

	private sealed class ReportHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
	{
		public List<string> Requests { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests.Add(request.RequestUri!.ToString());
			return Task.FromResult(responder(request));
		}
	}

	[Test]
	public async Task PromotionReportParser_ReportUrl_IsFetchedThroughTheGivenHandler()
	{
		using var handler = new ReportHandler(
			_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
			{
				Content = new StringContent(
					"<a href=\"https://github.com/elastic/kibana/pull/11\">one</a> <a href=\"https://github.com/elastic/kibana/pull/12\">two</a>"
				)
			}
		);
		var parser = new PromotionReportParser(LoggerFactory, FileSystem, handler);

		var prUrls = await parser.ParseReportToPrUrlsAsync(
			Collector,
			"https://buildkite.com/elastic/report/builds/1",
			TestContext.Current!.Execution.CancellationToken
		);

		Collector.Errors.Should().Be(0);
		prUrls.Should().BeEquivalentTo(["https://github.com/elastic/kibana/pull/11", "https://github.com/elastic/kibana/pull/12"]);
		handler.Requests.Should().Equal("https://buildkite.com/elastic/report/builds/1");
	}

	[Test]
	public async Task PromotionReportParser_RedirectToADisallowedHost_IsNotFollowed()
	{
		using var handler = new ReportHandler(_ =>
		{
			var redirect = new HttpResponseMessage(System.Net.HttpStatusCode.Found);
			redirect.Headers.Location = new Uri("https://evil.example.test/report");
			return redirect;
		});
		var parser = new PromotionReportParser(LoggerFactory, FileSystem, handler);

		var prUrls = await parser.ParseReportToPrUrlsAsync(
			Collector,
			"https://buildkite.com/elastic/report/builds/1",
			TestContext.Current!.Execution.CancellationToken
		);

		prUrls.Should().BeNull();
		Collector.Errors.Should().Be(1);
		handler.Requests.Should().ContainSingle("the redirect target was never requested");
	}
}
