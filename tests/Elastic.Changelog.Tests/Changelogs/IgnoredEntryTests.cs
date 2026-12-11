// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;
using FakeItEasy;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>An entry marked <c>ignore: true</c> is a soft delete: no bundle includes it, and its pull request is not inferred from metadata.</summary>
public class IgnoredEntryTests
{
	private const string Normal =
		"""
		title: A fix
		type: bug-fix
		products:
		  - product: elasticsearch
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/100
		""";

	private static CommitRangeResolution Range(params int[] numbers) =>
		new()
		{
			TotalCommits = numbers.Length,
			PullRequests =
			[
				.. numbers.Select(
					n => new CommitRangePullRequest
					{
						Number = n,
						Url = $"https://github.com/elastic/elasticsearch/pull/{n}",
						CommitShas = []
					}
				)
			],
			CommitsWithoutPullRequest = [],
			ExcludedPullRequests = []
		};

	private static GitRangeEntryResolutionOptions Options =>
		new() { Owner = "elastic", Repo = "elasticsearch", StartRef = "v1", EndRef = "v2" };

	private static async Task<(GitRangeEntryResolutionResult Result, IPullRequestSummaryProvider Summaries)> Resolve(
		int[] numbers,
		params (string Name, string Content)[] pool
	)
	{
		var summaries = A.Fake<IPullRequestSummaryProvider>();
		A.CallTo(
			() => summaries.GetAsync(
				A<IDiagnosticsCollector>._,
				A<string>._,
				A<string>._,
				A<IReadOnlyCollection<CommitRangePullRequest>>._,
				A<Cancel>._
			)
		).Returns(Task.FromResult<IReadOnlyDictionary<int, PullRequestSummary?>?>(new Dictionary<int, PullRequestSummary?>()));
		using var decisions = new DecisionLog(NullLogger.Instance);
		await using var collector = new DiagnosticsCollector([]);
		var result = await new GitRangeEntryResolver(summaries, decisions).ResolveAsync(
			collector,
			Range(numbers),
			pool,
			null,
			Options,
			TestContext.Current!.Execution.CancellationToken
		);
		return (result, summaries);
	}

	[Test]
	public async Task GitRange_IgnoredPoolEntry_IsNotBundledAndThePrIsNotInferred()
	{
		var (result, summaries) = await Resolve([100], ("100.yaml", "ignore: true"));

		result.Entries.Should().BeEmpty();
		result.Report.Rows.Should().ContainSingle().Which.Source.Should().Be(GitRangePrSourceKind.Ignored);
		A.CallTo(
			() => summaries.GetAsync(
				A<IDiagnosticsCollector>._,
				A<string>._,
				A<string>._,
				A<IReadOnlyCollection<CommitRangePullRequest>>.That.Matches(prs => prs.Count == 0),
				A<Cancel>._
			)
		).MustHaveHappenedOnceExactly();
	}

	[Test]
	public async Task GitRange_IgnoreOnAnEntryNamedForAnotherPr_IgnoresThePrsItLists()
	{
		var (result, _) = await Resolve([100], ("7-follow-up.yml", "ignore: true\n" + Normal));

		result.Entries.Should().BeEmpty();
		result.Report.Rows.Should().ContainSingle().Which.Source.Should().Be(GitRangePrSourceKind.Ignored);
	}

	[Test]
	public async Task GitRange_EntryWithoutIgnore_IsStillBundled()
	{
		var (result, _) = await Resolve([100], ("100.yaml", Normal));

		result.Entries.Should().ContainSingle();
		result.Report.Rows.Should().ContainSingle().Which.Source.Should().Be(GitRangePrSourceKind.Pool);
	}

	[Test]
	public void GitRange_Report_NamesAnIgnoredRow()
	{
		var report = new GitRangeBundleReport
		{
			StartRef = "v1",
			EndRef = "v2",
			TotalCommits = 1,
			Rows =
			[
				new GitRangePrReportRow
				{
					Number = 100,
					Url = "https://github.com/elastic/elasticsearch/pull/100",
					Source = GitRangePrSourceKind.Ignored,
					EntryFileNames = ["100.yaml"]
				}
			],
			CommitsWithoutPullRequest = []
		};

		report.ToMarkdown().Should().Contain("| ignored (ignore: true) | `100.yaml` |");
	}
}
