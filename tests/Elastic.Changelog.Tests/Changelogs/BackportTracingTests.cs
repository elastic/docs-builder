// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// <see cref="BackportTracing"/> swaps the backports in a commit range for the pull requests they came from,
/// and leaves everything else in the range alone. A title that reads like a backport, or a configured label, marks one.
/// </summary>
public class BackportTracingTests() : ChangelogTestBase()
{
	private static readonly (string, string) Repository = ("elastic", "widget");

	private static CommitRangePullRequest Pr(int number, params string[] labels) =>
		new() { Number = number, Url = $"https://github.com/elastic/widget/pull/{number}", CommitShas = [$"sha-{number}"], Labels = labels };

	private static CommitRangePullRequest Titled(int number, string title) => Pr(number) with { Title = title };

	private static readonly BackportsConfiguration BackportLabel = new() { Labels = ["backport"] };

	private static CommitRangeResolution Range(params CommitRangePullRequest[] prs) =>
		new() { TotalCommits = prs.Length, PullRequests = prs, CommitsWithoutPullRequest = [] };

	private static BackportRoots Roots(params int[] roots) => new(roots, BackportRootRoute.Title, RoutesDisagree: false);

	private static IGitHubBackportService Backports(Dictionary<int, BackportRoots?> answer)
	{
		var service = A.Fake<IGitHubBackportService>();
		_ = A.CallTo(
			() => service.ResolveRootsAsync(
				A<IDiagnosticsCollector>._,
				A<string>._,
				A<string>._,
				A<IReadOnlyCollection<int>>._,
				A<IReadOnlyDictionary<int, DateTimeOffset>>._,
				A<Cancel>._
			)
		).Returns((IReadOnlyDictionary<int, BackportRoots?>?)answer);
		return service;
	}

	private Task<BackportTrace> TraceAsync(
		IGitHubBackportService service,
		CommitRangeResolution range,
		BackportsConfiguration? configuration
	) =>
		new BackportTracing(service).TraceAsync(
			Collector,
			Repository,
			configuration,
			range,
			TestContext.Current!.Execution.CancellationToken
		);

	private Task<BackportTrace> TraceAsync(IGitHubBackportService service, CommitRangeResolution range) =>
		TraceAsync(service, range, BackportLabel);

	[Test]
	public async Task Trace_LabeledBackport_IsReplacedByItsOriginalInPlace()
	{
		var service = Backports(new() { [20] = Roots(5) });

		var trace = await TraceAsync(service, Range(Pr(10), Pr(20, "backport"), Pr(30)));

		trace.Resolution.PullRequests.Select(p => p.Number).Should().Equal(10, 5, 30);
		trace.Resolution.PullRequests[1].Url.Should().Be("https://github.com/elastic/widget/pull/5");
		trace.Resolution.PullRequests[1].CommitShas.Should().Equal("sha-20");
		trace.Traced.Should().ContainSingle().Which.Backport.Should().Be(20);
		trace.Unresolved.Should().BeEmpty();
	}

	[Test]
	public async Task Trace_OriginalAlreadyInRange_IsKeptOnceWithAllCommits()
	{
		var service = Backports(new() { [20] = Roots(5) });

		var trace = await TraceAsync(service, Range(Pr(5), Pr(20, "backport")));

		trace.Resolution.PullRequests.Should().ContainSingle();
		trace.Resolution.PullRequests[0].CommitShas.Should().BeEquivalentTo(["sha-5", "sha-20"]);
	}

	[Test]
	public async Task Trace_TwoBackportsOfOnePullRequest_YieldOneOriginal()
	{
		var service = Backports(new() { [20] = Roots(5), [21] = Roots(5) });

		var trace = await TraceAsync(service, Range(Pr(20, "backport"), Pr(21, "backport")));

		trace.Resolution.PullRequests.Should().ContainSingle().Which.CommitShas.Should().BeEquivalentTo(["sha-20", "sha-21"]);
	}

	[Test]
	public async Task Trace_BackportOfSeveralPullRequests_ExpandsToEachOriginal()
	{
		var service = Backports(new() { [20] = Roots(5, 6) });

		var trace = await TraceAsync(service, Range(Pr(20, "backport")));

		trace.Resolution.PullRequests.Select(p => p.Number).Should().Equal(5, 6);
	}

	[Test]
	public async Task Trace_OriginalNotFound_KeepsThePullRequestAndReportsIt()
	{
		var service = Backports(new() { [20] = null });

		var trace = await TraceAsync(service, Range(Pr(20, "backport")));

		trace.Resolution.PullRequests.Select(p => p.Number).Should().Equal(20);
		trace.Unresolved.Should().Equal(20);
		trace.ToMarkdown().Should().Contain("#20: original not found");
	}

	[Test]
	public async Task Trace_PullRequestsWithoutALabelOrABackportTitle_AreNotTraced()
	{
		var service = Backports([]);

		var trace = await TraceAsync(service, Range(Pr(10), Pr(20, "backports"), Pr(30, "backport-skip"), Titled(40, "Follow up on #10")));

		trace.Resolution.PullRequests.Select(p => p.Number).Should().Equal(10, 20, 30, 40);
		trace.ToMarkdown().Should().BeEmpty();
		A.CallTo(service).MustNotHaveHappened();
	}

	[Test]
	public async Task Trace_NoBackportsConfigured_TracesPullRequestsWhoseTitleReadsLikeABackport()
	{
		var service = Backports(new() { [20] = Roots(5), [21] = Roots(6) });

		var trace = await TraceAsync(
			service,
			Range(Pr(10), Titled(20, "[9.5] Fix the widget (backport #5)"), Titled(21, "Fix the gadget (#6)")),
			configuration: null
		);

		trace.Resolution.PullRequests.Select(p => p.Number).Should().Equal(10, 5, 6);
		trace.Traced.Select(t => t.Backport).Should().Equal(20, 21);
	}

	[Test]
	public async Task Trace_LabelAddsSupportForATitleWithoutAHint()
	{
		var service = Backports(new() { [20] = Roots(5) });
		var range = Range(Titled(20, "Fix the widget") with { Labels = ["backport"] });

		var withLabel = await TraceAsync(service, range, BackportLabel);
		var withoutLabel = await TraceAsync(Backports([]), range, configuration: null);

		withLabel.Resolution.PullRequests.Select(p => p.Number).Should().Equal(5);
		withoutLabel.Resolution.PullRequests.Select(p => p.Number).Should().Equal(20);
	}

	[Test]
	public async Task Trace_LabelMatchIgnoresCase()
	{
		var service = Backports(new() { [20] = Roots(5) });

		var trace = await TraceAsync(service, Range(Pr(20, "Backport")));

		trace.Resolution.PullRequests.Select(p => p.Number).Should().Equal(5);
	}

	[Test]
	public async Task Trace_GitHubFailure_WarnsAndKeepsTheRangeAsItIs()
	{
		var service = A.Fake<IGitHubBackportService>();
		_ = A
			.CallTo(
				() => service.ResolveRootsAsync(
					A<IDiagnosticsCollector>._,
					A<string>._,
					A<string>._,
					A<IReadOnlyCollection<int>>._,
					A<IReadOnlyDictionary<int, DateTimeOffset>>._,
					A<Cancel>._
				)
			)
			.Invokes(call => call.GetArgument<IDiagnosticsCollector>(0)!.EmitError(string.Empty, "GitHub did not answer."))
			.Returns((IReadOnlyDictionary<int, BackportRoots?>?)null);

		var trace = await TraceAsync(service, Range(Pr(20, "backport")));

		trace.Resolution.PullRequests.Select(p => p.Number).Should().Equal(20);
		trace.Traced.Should().BeEmpty();
		Collector.Errors.Should().Be(0);
		Collector.Warnings.Should().Be(1);
	}
}
