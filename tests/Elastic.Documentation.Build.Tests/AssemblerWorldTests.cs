// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>Any generated set of repositories assembles in memory: no error, and every page of every repository is rendered.</summary>
public class AssemblerWorldTests
{
	/// <summary>0 to 3 repositories of 1 to 4 pages each: an index and pages that link to each other and to the other repositories.</summary>
	private static readonly Gen<IReadOnlyList<(string Name, IReadOnlyDictionary<string, string> Pages)>> Extras = Gen
		.Int[1, 4]
		.List[0, 3]
		.Select(
			pageCounts =>
				(IReadOnlyList<(string Name, IReadOnlyDictionary<string, string> Pages)>)[
					.. pageCounts.Select((count, index) => (Name: $"extra-{index}", Pages: Pages($"extra-{index}", count)))
				]
		);

	private static IReadOnlyDictionary<string, string> Pages(string name, int count)
	{
		var pages = new Dictionary<string, string>
		{
			["index.md"] =
				$"# {name}\n\nSee the [search APIs](elasticsearch://search-apis.md) and the [dashboards](kibana://dashboards.md).{(count > 1 ? "\n\nNext: [page 1](page-1.md).\n" : "\n")}"
		};
		for (var page = 1; page < count; page++)
		{
			var next = page + 1 < count ? $"\n\nNext: [page {page + 1}](page-{page + 1}.md).\n" : "\n";
			pages[$"page-{page}.md"] = $"# Page {page} of {name}\n\nBack to the [start](index.md).{next}";
		}
		return pages;
	}

	[Test]
	public async Task Build_OfAnyGeneratedRepositories_RendersEveryPageWithoutErrors()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		await Extras.SampleAsync(
			async extras =>
			{
				var content = FakeRepositories.CreateWith(extras);

				var site = await InMemoryAssemblerSite.BuildAsync(ct, content);

				site.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
				foreach (var (name, pages) in extras)
					foreach (var path in pages.Keys)
					{
						var html = path == "index.md" ? $"reference/{name}/index.html" : $"reference/{name}/{path[..^3]}/index.html";
						site.Files.Should().Contain($"docs/{html}");
					}
			},
			iter: 8,
			seed: Gen.Seed.Single()
		);
	}
}
