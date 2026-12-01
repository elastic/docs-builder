// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Contract;

namespace Search.IntegrationTests;

/// <summary>
/// Scores whole judged query sets against the real index and holds each to a floor, so the gains the search relevance rework
/// measured stay measured. <see cref="RelevanceSet"/> says how a set is made and what a floor means.
/// </summary>
public class SearchRelevanceSetTests
{
	public const string FullSearch = "full";
	public const string NavigationSearch = "navigation";

	public static IEnumerable<Func<(string, string)>> SetsAndPaths()
	{
		foreach (var name in RelevanceSet.Names)
		{
			foreach (var path in RelevanceSet.Load(name).Floors.Keys)
				yield return () => (name, path);
		}
	}

	[Test]
	[MethodDataSource(nameof(SetsAndPaths))]
	public async Task Set_MeetsItsFloor(string setName, string path)
	{
		var set = RelevanceSet.Load(setName);
		var (gateway, clientAccessor) = SearchRelevanceTests.CreateFindPageGateway();
		var ct = TestContext.Current!.Execution.CancellationToken;
		Skip.Unless(gateway is not null, "Elasticsearch is not connected");
		Skip.Unless(await gateway.CanConnect(ct), "Elasticsearch is not connected");

		var pagesInIndex = await RelevanceSet.PagesInIndexAsync(clientAccessor, set.AllUrls, ct);
		var fullSearch = SearchRelevanceTests.CreateSearchService(clientAccessor);
		var score = await set.MeasureAsync(
			pagesInIndex,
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
				},
			ct
		);

		var floor = set.Floors[path];
		var message = $"{setName} on {path} search: {score.Describe(floor)}";
		TestContext.Current?.Output.WriteLine(message);
		Skip.Unless(score.Measured >= Math.Max(20, set.Queries.Count / 4), $"The index holds too few of this set's pages: {message}");
		score.Meets(floor).Should().BeTrue($"{message}\n{score.Misses}");
	}
}
