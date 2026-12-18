// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

internal sealed record WorldPlan(FakeSiteContent Content, IReadOnlyList<FakeCrossLink> CrossLinks);

/// <summary>Writes the repositories of a world: the same seed and shape always give the same files.</summary>
internal sealed class WorldGenerator(int seed, WorldShape shape)
{
	private static readonly string Narrative = NarrativeRepository.RepositoryName;

	internal static readonly string[] Words =
	[
		"alpha",
		"bravo",
		"charlie",
		"delta",
		"echo",
		"foxtrot",
		"golf",
		"hotel",
		"india",
		"juliet",
		"kilo",
		"lima"
	];

	public WorldPlan Generate(IReadOnlyList<string> repositories)
	{
		var random = new Random(seed);
		var content = new FakeSiteContent { AssemblerYaml = AssemblerYaml(repositories), NavigationYaml = NavigationYaml(repositories) };
		var crossLinks = new List<FakeCrossLink>();
		WriteNarrative(content, repositories);
		foreach (var repository in repositories)
			WriteReference(content, repository, repositories, random, crossLinks);
		return new WorldPlan(content, crossLinks);
	}

	public static string Docset(string repository, IEnumerable<string> paths) =>
		$"project: {repository}\ntoc:\n{string.Concat(paths.Where(p => p.EndsWith(".md", StringComparison.Ordinal) && !p.Contains('/')).Order(StringComparer.Ordinal).Select(p => $"  - file: {p}\n"))}";

	private void WriteReference(
		FakeSiteContent content,
		string repository,
		IReadOnlyList<string> repositories,
		Random random,
		List<FakeCrossLink> crossLinks
	)
	{
		var pages = new List<string> { "index.md" };
		_ = content.File(repository, "index.md", $"# {repository} reference\n\nStart with [the first page](page-01.md).\n");
		for (var page = 1; page <= shape.PagesPerRepository; page++)
		{
			var path = $"page-{page:00}.md";
			pages.Add(path);
			_ = content.File(repository, path, PageMarkdown(repository, path, page, repositories, random, crossLinks));
		}
		_ = content.File(repository, "docset.yml", Docset(repository, pages));
	}

	private string PageMarkdown(
		string repository,
		string path,
		int page,
		IReadOnlyList<string> repositories,
		Random random,
		List<FakeCrossLink> crossLinks
	)
	{
		var lines = new List<string> { $"# Page {page}", "" };
		for (var section = 1; section <= shape.SectionsPerPage; section++)
			lines.AddRange([$"## Section {section}", "", $"Text of section {section} of page {page}.", ""]);
		if (page > 1)
			lines.AddRange([$"Back to [the previous page](page-{page - 1:00}.md).", ""]);
		var others = repositories.Where(r => r != repository).ToArray();
		for (var link = 0; link < shape.CrossLinksPerPage && others.Length > 0; link++)
		{
			var target = others[random.Next(others.Length)];
			var targetPage = $"page-{random.Next(1, shape.PagesPerRepository + 1):00}.md";
			var anchor = $"section-{random.Next(1, shape.SectionsPerPage + 1)}";
			crossLinks.Add(new FakeCrossLink(repository, path, target, targetPage, anchor));
			lines.AddRange([$"See [{target} {targetPage}]({target}://{targetPage}#{anchor}).", ""]);
		}
		return string.Join("\n", lines);
	}

	private static void WriteNarrative(FakeSiteContent content, IReadOnlyList<string> repositories) =>
		_ = content
			.File(Narrative, "docset.yml", $"project: {Narrative}\ntoc:\n  - file: index.md\n  - toc: get-started\n")
			.File(
				Narrative,
				"index.md",
				$"# Welcome\n\nStart with [get started](get-started/index.md).\n\n{string.Concat(repositories.Select(r => $"- [{r}]({r}://index.md)\n"))}"
			)
			.File(Narrative, "get-started/toc.yml", "toc:\n  - file: index.md\n")
			.File(Narrative, "get-started/index.md", "# Get started\n\nPick a product from the [welcome page](../index.md).\n");

	private static string AssemblerYaml(IReadOnlyList<string> repositories) =>
		// language=yaml
		"""
		environments:
		  prod:
		    uri: https://www.elastic.co
		    path_prefix: docs
		    content_source: current
		    allow_indexing: true
		narrative:
		  checkout_strategy: full
		references:
		"""
			+ string.Concat(repositories.Select(r => $"\n  {r}:"))
			+ "\n";

	private static string NavigationYaml(IReadOnlyList<string> repositories) =>
		"phantoms:\n  - toc: docs-content://\ntoc:\n  - toc: get-started\n"
			+ string.Concat(repositories.Select(r => $"  - toc: {r}://\n    path_prefix: reference/{r}\n"));
}
