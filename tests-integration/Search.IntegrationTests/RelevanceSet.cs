// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text.Json;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.Search.Contract;

namespace Search.IntegrationTests;

/// <summary>
/// A judged query set: each query with the pages that answer it, and the lowest share of them a search may get right.
/// The sets live in <c>RelevanceSets/*.json</c>. A floor sits three points, or three queries if that is more, under what the real code scores on the dev index.
/// </summary>
public sealed record RelevanceSet(
	string Name,
	string Description,
	IReadOnlyDictionary<string, RelevanceFloor> Floors,
	IReadOnlyList<JudgedQuery> Queries
)
{
	private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

	private static string Folder => Path.Combine(AppContext.BaseDirectory, "RelevanceSets");

	public static IEnumerable<string> Names =>
		Directory.EnumerateFiles(Folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order();

	public static RelevanceSet Load(string name) =>
		JsonSerializer.Deserialize<RelevanceSet>(File.ReadAllText(Path.Combine(Folder, name + ".json")), Options)
			?? throw new InvalidOperationException($"The relevance set '{name}' is empty.");

	/// <summary>
	/// Runs every query whose answer page is in the index, so a smaller index scores the pages it has and not the pages it lacks.
	/// <paramref name="search"/> returns the result urls in order.
	/// </summary>
	public async Task<RelevanceScore> MeasureAsync(
		ISet<string> pagesInIndex,
		Func<string, CancellationToken, Task<IReadOnlyList<string>>> search,
		CancellationToken ct
	)
	{
		var runnable = Queries.Where(q => q.Urls.Any(pagesInIndex.Contains)).ToList();
		if (runnable.Count == 0)
			return new RelevanceScore(0, Queries.Count, 0, 0, []);

		using var gate = new SemaphoreSlim(6);
		var ranks = await Task.WhenAll(runnable.Select(async q =>
		{
			await gate.WaitAsync(ct);
			try
			{
				var urls = await search(q.Q, ct);
				var index = urls.ToList().FindIndex(q.Urls.Contains);
				return index < 0 ? 0 : index + 1;
			}
			finally
			{
				_ = gate.Release();
			}
		}));

		var outsideTopThree = runnable
			.Zip(ranks, (q, rank) => (q, rank))
			.Where(x => x.rank is 0 or > 3)
			.Select(x => $"{(x.rank == 0 ? "not found" : $"rank {x.rank}")}: \"{x.q.Q}\" -> {x.q.Urls[0]}")
			.ToList();
		return new RelevanceScore(
			runnable.Count,
			Queries.Count,
			ranks.Count(r => r == 1) / (double)runnable.Count,
			ranks.Count(r => r is >= 1 and <= 3) / (double)runnable.Count,
			outsideTopThree
		);
	}

	public IEnumerable<string> AllUrls => Queries.SelectMany(q => q.Urls).Distinct();

	public static async Task<HashSet<string>> PagesInIndexAsync(
		ElasticsearchClientAccessor accessor,
		IEnumerable<string> urls,
		CancellationToken ct
	)
	{
		var found = new HashSet<string>();
		foreach (var chunk in urls.Distinct().Chunk(500))
		{
			var response = await accessor.Client.SearchAsync<DocumentationDocument>(
				s => s
					.Indices(accessor.SearchIndex)
					.Size(chunk.Length)
					.Query(new BoolQuery
					{
						Filter = [new TermsQuery("url", new TermsQueryField(chunk.Select(u => (FieldValue)u).ToArray()))],
						// A hidden page is in the index but no search returns it, so it is not a page a query can find.
						MustNot = [new TermQuery { Field = "hidden", Value = true }]
					})
					.Source(sf => sf.Filter(f => f.Includes(new[] { "url", "title", "search_title", "path" }))),
				ct
			);
			// A failed lookup would read as "no page of this set is in the index" and skip the test, hiding the failure.
			if (!response.IsValidResponse)
			{
				throw new InvalidOperationException(
					$"Could not look up the pages of the set in '{accessor.SearchIndex}': {response.ElasticsearchServerError?.Error?.Reason ?? response.DebugInformation}"
				);
			}

			foreach (var hit in response.Hits)
			{
				if (hit.Source?.Url is { } url)
					_ = found.Add(url);
			}
		}
		return found;
	}
}

public sealed record RelevanceFloor(double First, double Top3);

public sealed record JudgedQuery(string Q, IReadOnlyList<string> Urls);

/// <summary>The share of the measured queries whose answer is the first result and the share where it is in the first three.</summary>
public sealed record RelevanceScore(int Measured, int Total, double First, double Top3, IReadOnlyList<string> OutsideTopThree)
{
	/// <summary>The queries whose answer is not in the first three results, so a failure names what to look at.</summary>
	public string Misses => $"Outside the top 3 ({OutsideTopThree.Count}):\n  {string.Join("\n  ", OutsideTopThree)}";

	public string Describe(RelevanceFloor floor) =>
		string.Create(
			CultureInfo.InvariantCulture,
			$"first {First:P1} (floor {floor.First:P0}), top 3 {Top3:P1} (floor {floor.Top3:P0}) over {Measured} of {Total} queries"
		);

	public bool Meets(RelevanceFloor floor) => First >= floor.First && Top3 >= floor.Top3;
}
