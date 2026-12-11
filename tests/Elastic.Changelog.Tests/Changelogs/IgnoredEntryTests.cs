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

/// <summary>A file marked <c>ignore: true</c> counts as absent: no bundle includes it, and its pull request is inferred from its metadata.</summary>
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
		new()
		{
			Owner = "elastic",
			Repo = "elasticsearch",
			StartRef = "v1",
			EndRef = "v2",
			FallbackProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }]
		};

	private static async Task<(GitRangeEntryResolutionResult Result, IPullRequestSummaryProvider Summaries)> Resolve(
		int[] numbers,
		params (string Name, string Content)[] pool
	)
	{
		var summaries = A.Fake<IPullRequestSummaryProvider>();
		var known = numbers.ToDictionary(
			n => n,
			n => (PullRequestSummary?)new PullRequestSummary(n, $"Inferred title {n}", [], new ReleaseNoteExtractionResult(null, false), [])
		);
		A.CallTo(
			() => summaries.GetAsync(
				A<IDiagnosticsCollector>._,
				A<string>._,
				A<string>._,
				A<IReadOnlyCollection<CommitRangePullRequest>>._,
				A<Cancel>._
			)
		).Returns(Task.FromResult<IReadOnlyDictionary<int, PullRequestSummary?>?>(known));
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
	public async Task GitRange_IgnoredPoolEntry_IsNotBundledAndThePrIsInferred()
	{
		var (result, _) = await Resolve([100], ("100.yaml", "ignore: true"));

		result.Entries.Should().ContainSingle().Which.Data.Title.Should().Be("Inferred title 100");
		result.Report.Rows.Should().ContainSingle().Which.Source.Should().Be(GitRangePrSourceKind.InferredTitle);
	}

	[Test]
	public async Task GitRange_IgnoreOnAnEntryNamedForAnotherPr_InfersThePrsItLists()
	{
		var (result, _) = await Resolve([100], ("7-follow-up.yml", "ignore: true\n" + Normal));

		result.Entries.Should().ContainSingle().Which.Data.Title.Should().Be("Inferred title 100");
		result.Report.Rows.Should().ContainSingle().Which.Source.Should().Be(GitRangePrSourceKind.InferredTitle);
	}

	[Test]
	public async Task GitRange_EntryWithoutIgnore_IsStillBundled()
	{
		var (result, _) = await Resolve([100], ("100.yaml", Normal));

		result.Entries.Should().ContainSingle();
		result.Report.Rows.Should().ContainSingle().Which.Source.Should().Be(GitRangePrSourceKind.Pool);
	}
}
