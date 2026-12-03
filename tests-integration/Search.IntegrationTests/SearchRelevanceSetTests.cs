// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Contract;
using Nullean.Snapshots;
using Nullean.Snapshots.Relevance;
using Nullean.Snapshots.TUnit;

namespace Search.IntegrationTests;

/// <summary>
/// Runs each judged query set (<c>relevance/*.judgements.yaml</c>) against the real index. A set holds the gates a search path must
/// reach, so the gains the search relevance rework measured stay measured. The ranks are a snapshot: a move within noise passes and
/// writes a received file for <c>snap review</c>, a real regression fails.
/// </summary>
public class SearchRelevanceSetTests
{
	public const string FullSearch = "full";
	public const string NavigationSearch = "navigation";

	[Test]
	[RelevanceFiles]
	public Task Full_search_holds_the_gates_of_the_set(SnapshotFile file) => HoldsAsync(file, FullSearch);

	[Test]
	[RelevanceFiles]
	public Task Navigation_search_holds_the_gates_of_the_set(SnapshotFile file) => HoldsAsync(file, NavigationSearch);

	private static async Task HoldsAsync(SnapshotFile file, string path)
	{
		var (gateway, clientAccessor) = SearchRelevanceTests.CreateFindPageGateway();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");

		var fullSearch = SearchRelevanceTests.CreateSearchService(clientAccessor);
		var target = RelevanceSearch.Target(
			path,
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
					_ => throw new ArgumentOutOfRangeException(nameof(path), path, "A set path is full or navigation.")
				}
		);

		var report = await RelevanceSearch.RunAsync(file.Path, clientAccessor, target, ct);

		// A set lists a gate for each path it was tuned on, so a set without one for this path has nothing to hold here.
		Skip.Unless(report.Gates.Count > 0, $"{file.Name} has no gate for the {path} search");
		TestContext.Current?.Output.WriteLine(report.Text);
		Skip.Unless(
			RelevanceSearch.HoldsEnoughPages(report),
			$"The index holds too few of this set's pages: {RelevanceSearch.Measured(report)} of {report.Results.Queries} queries point at a page in it"
		);

		report.Should().PassItsGates();
		report.Should().MatchRelevanceSnapshot();
	}
}
