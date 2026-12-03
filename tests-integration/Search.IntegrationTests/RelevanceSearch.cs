// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.Search.Contract;
using Nullean.Judy.Running;
using Nullean.Snapshots.Relevance;

namespace Search.IntegrationTests;

/// <summary>
/// Runs a judgement set (<c>relevance/*.judgements.yaml</c>) against one of the search paths. The set says which pages answer each
/// query and which gates a path must hold. judy scores the run, and <c>MatchRelevanceSnapshot</c> keeps the ranks.
/// </summary>
public static class RelevanceSearch
{
	private static readonly string[] SourceFields = ["url", "title", "search_title", "path"];

	/// <summary>A judy target over a search path: <paramref name="search"/> returns the result urls in order.</summary>
	public static DelegateTarget Target(string name, Func<string, CancellationToken, Task<IReadOnlyList<string>>> search) =>
		new(name, async (request, ct) =>
		{
			var urls = await search(request.Query, ct);
			return new SearchOutcome([.. urls.Select(url => new Hit(url, null, null, null))], null);
		});

	/// <summary>
	/// Runs the set. A judged page that is not in the index counts as a miss, and the report lists the queries that point only at such
	/// pages as stale, so a stale judgement and a search regression look different.
	/// </summary>
	public static Task<RelevanceReport> RunAsync(
		string setFile,
		ElasticsearchClientAccessor accessor,
		DelegateTarget target,
		CancellationToken ct
	) =>
		RelevanceRun.RunAsync(
			setFile,
			target,
			new RunOptions { Concurrency = 6, Presence = async (urls, token) => await PagesInIndexAsync(accessor, urls, token) },
			cancellationToken: ct
		);

	/// <summary>How many queries of the run still point at a page in the index.</summary>
	public static int Measured(RelevanceReport report) => report.Results.Queries - report.Results.Stale;

	/// <summary>A smaller index, such as a local one, holds too few of the set's pages for its numbers to mean anything.</summary>
	public static bool HoldsEnoughPages(RelevanceReport report) => Measured(report) >= Math.Max(20, report.Results.Queries / 4);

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
					.Source(sf => sf.Filter(f => f.Includes(SourceFields))),
				ct
			);
			// A failed lookup would read as "no page of this set is in the index", so it fails the run instead of hiding.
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
