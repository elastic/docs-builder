// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using AwesomeAssertions;
using Elastic.Documentation.ServiceDefaults;
using Nullean.Judy.Elasticsearch;
using Nullean.Judy.Judging;
using Nullean.Judy.Model;
using Nullean.Judy.Running;

namespace Search.IntegrationTests;

/// <summary>
/// Has a model grade the search results nobody has rated. A judgement set lists only a few pages per query, so a good page that is not
/// listed counts as a miss. <c>judy judge</c> does the grading from the command line; this test does it from the test project, with the
/// same search code as <see cref="SearchRelevanceSetTests"/> and EIS on the cluster the tests already search.
/// </summary>
/// <remarks>
/// <para>
/// Explicit, because it calls a model. It counts first and sends nothing unless <c>JUDY_JUDGE=1</c>. <c>JUDY_MAX_CALLS</c> caps the
/// calls per set and path (default 50), <c>JUDY_SET</c> and <c>JUDY_PATH</c> pick one set or one search path, and
/// <c>JUDY_INFERENCE_ID</c> picks the model.
/// </para>
/// <para>
/// The grades go to <c>relevance/{set}.llm.yaml</c> next to the set, each with the model's reason, and are pending until someone runs
/// <c>dotnet judy review relevance/{set}.judgements.yaml</c>. The set is never edited. A grade is cached by query, page text, model and
/// prompt version, so a second run asks again only for what changed, and the three search paths share their grades.
/// </para>
/// </remarks>
public class SearchRelevanceJudgingTests
{
	[Test]
	[Explicit]
	[MethodDataSource(typeof(SearchRelevanceSetTests), nameof(SearchRelevanceSetTests.SetsAndPaths))]
	public async Task Judge_the_unrated_hits_of_the_set(string set, string path)
	{
		Skip.Unless(Matches("JUDY_SET", set) && Matches("JUDY_PATH", path), "Not the set or path JUDY_SET and JUDY_PATH ask for");
		var (gateway, clientAccessor) = SearchRelevanceTests.CreateFindPageGateway();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");

		var send = Environment.GetEnvironmentVariable("JUDY_JUDGE") == "1";
		var maxCalls = int.TryParse(Environment.GetEnvironmentVariable("JUDY_MAX_CALLS"), CultureInfo.InvariantCulture, out var n) ? n : 50;
		var inferenceId = Environment.GetEnvironmentVariable("JUDY_INFERENCE_ID") is { Length: > 0 } id ? id : DefaultInferenceId;

		var setFile = Path.Combine(RelevanceSearch.SetsDirectory(), $"{set}.judgements.yaml");
		var judgements = JudgementSet.Load(setFile);
		var target = SearchRelevanceSetTests.TargetFor(path, gateway, clientAccessor, withText: true);
		var run = await SetRunner.RunAsync(judgements, target, IdNormalizer.None, new RunOptions { Concurrency = 6 }, ct);

		using var client = JudgeClient();
		var cache = JudgeCache.Load(JudgeCache.PathFor(setFile));
		var report = await JudgeRunner.RunAsync(
			judgements,
			run,
			IdNormalizer.None,
			cache,
			new LlmJudge(new EisChat(client, inferenceId, inferenceId)),
			maxCalls,
			dryRun: !send,
			concurrency: 4,
			ct
		);
		if (send)
			cache.Save(JudgeCache.PathFor(setFile));

		TestContext.Current?.Output.WriteLine(
			$"{set} on {path} with {inferenceId}: {(send ? "judged" : "dry run, nothing sent")}. " +
				$"{report.Planned} unrated pages in the top {run.K} would take {report.Calls} calls; the budget is {maxCalls}. " +
				$"Labelled {report.Labelled} pages, {report.OverBudget} queries left over budget, {report.Skipped} pages skipped."
		);
		foreach (var failure in report.Failures)
			TestContext.Current?.Output.WriteLine($"  failed: {failure}");
		_ = report.Failures.Should().BeEmpty("a failed call is not a grade; run again to retry the pages that failed");
	}

	/// <summary>
	/// The default model for judging. EIS answers <c>chat_completion</c> on the cluster the tests already search, with the same key, so
	/// judging needs no second credential. Override with <c>JUDY_INFERENCE_ID</c>; <c>GET _inference/_all</c> lists the ids.
	/// </summary>
	private const string DefaultInferenceId = ".anthropic-claude-5.5-haiku-chat_completion";

	/// <summary>A judy client for the cluster the tests search, to reach EIS through. The caller disposes it.</summary>
	private static EsClient JudgeClient()
	{
		var endpoint = ElasticsearchEndpointFactory.Create(buildType: "assembler").Elasticsearch;
		return new EsClient(endpoint.Uri.ToString(), endpoint.ApiKey, endpoint.Username, endpoint.Password, TimeSpan.FromMinutes(2));
	}

	private static bool Matches(string variable, string value) =>
		Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } wanted || string.Equals(wanted, value, StringComparison.Ordinal);
}
