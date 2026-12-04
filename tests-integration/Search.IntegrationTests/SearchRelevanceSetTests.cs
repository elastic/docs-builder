// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.Search.Contract;
using Nullean.Judy.Model;
using Nullean.Snapshots.Relevance;

namespace Search.IntegrationTests;

/// <summary>
/// Runs each judged query set (<c>relevance/*.judgements.yaml</c>) against the real index, once for every search path the set has gates
/// for. A gate is the minimum a path must reach, so the gains the search relevance rework measured stay measured. The ranks are a
/// snapshot: a move within noise passes and writes a received file for <c>snap review</c>, a real regression fails.
/// </summary>
public class SearchRelevanceSetTests
{
	public const string FullSearch = "full";
	public const string NavigationSearch = "navigation";
	public const string ApiSearch = "api";

	/// <summary>One case per set and search path the set has gates for, so a skip always means the run could not measure.</summary>
	public static IEnumerable<Func<(string, string)>> SetsAndPaths()
	{
		foreach (var file in Directory.EnumerateFiles(RelevanceSearch.SetsDirectory(), "*.judgements.yaml").Order(StringComparer.Ordinal))
		{
			var name = Path.GetFileName(file)[..^".judgements.yaml".Length];
			// The mcp gate of a set is held by the MCP project's own test, which has the tool to call.
			foreach (var path in JudgementSet.Load(file).Gates.Select(g => g.Target).Distinct(StringComparer.Ordinal).Where(IsSearchPath))
				yield return () => (name, path);
		}
	}

	private static bool IsSearchPath(string path) => path is FullSearch or NavigationSearch or ApiSearch;

	/// <summary>
	/// The judy target for one search path: the urls the path returns for a query, in order. With <paramref name="withText"/> each hit also
	/// carries the page's title and text, for the LLM judge; the ranking is the same either way.
	/// </summary>
	public static Nullean.Judy.Running.DelegateTarget TargetFor(
		string path,
		NavigationSearchService gateway,
		ElasticsearchClientAccessor clientAccessor,
		bool withText
	)
	{
		var fullSearch = SearchRelevanceTests.CreateSearchService(clientAccessor);
		Func<string, CancellationToken, Task<IReadOnlyList<string>>> search =
			async (query, token) =>
				path switch
				{
					FullSearch =>
						(await fullSearch.SearchAsync(new SearchRequest { Query = query, PageNumber = 1, PageSize = 10 }, token))
							.Results
							.Select(r => r.Document.Url)
							.ToList(),
					NavigationSearch =>
						(await gateway.NavigationSearchAsync(
							new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = 10 },
							token
						)).Results.Select(r => r.Url).ToList(),
					ApiSearch =>
						(await gateway.NavigationSearchAsync(
							new NavigationSearchRequest { Query = query, PageNumber = 1, PageSize = 10, TypeFilter = "api" },
							token
						)).Results.Select(r => r.Url).ToList(),
					_ => throw new ArgumentOutOfRangeException(nameof(path), path, "A set path is full, navigation or api.")
				};
		return withText ? RelevanceSearch.TargetWithText(path, clientAccessor, search) : RelevanceSearch.Target(path, search);
	}

	[Test]
	[MethodDataSource(nameof(SetsAndPaths))]
	public async Task The_set_holds_its_gates_on_the_search(string set, string path)
	{
		var (gateway, clientAccessor) = SearchRelevanceTests.CreateFindPageGateway();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");

		var target = TargetFor(path, gateway, clientAccessor, withText: false);

		var setFile = Path.Combine(RelevanceSearch.SetsDirectory(), $"{set}.judgements.yaml");
		var report = await RelevanceSearch.RunAsync(setFile, clientAccessor, target, ct);

		TestContext.Current?.Output.WriteLine(report.Text);
		Skip.Unless(
			RelevanceSearch.HoldsEnoughPages(report),
			$"The index holds too few of this set's pages: {RelevanceSearch.Measured(report)} of {report.Results.Queries} queries point at a page in it"
		);

		report.Should().PassItsGates();
		report.Should().MatchRelevanceSnapshot();
	}
}
