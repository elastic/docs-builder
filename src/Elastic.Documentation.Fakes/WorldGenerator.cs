// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

internal sealed record WorldPlan(FakeSiteContent Content, IReadOnlyList<FakeCrossLink> CrossLinks);

/// <summary>Writes the repositories of a world: the same seed, shape and specs always give the same files.</summary>
internal sealed class WorldGenerator(int seed, WorldShape shape)
{
	private static readonly string Narrative = NarrativeRepository.RepositoryName;

	private IReadOnlyDictionary<string, ProductSpec> _byId = new Dictionary<string, ProductSpec>();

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

	public WorldPlan Generate(IReadOnlyList<ProductSpec> specs, IReadOnlyList<(string Repository, string Path, string Markdown)> loosePages)
	{
		var repositories = specs.Select(s => s.Id).ToArray();
		_byId = specs.ToDictionary(s => s.Id, StringComparer.Ordinal);
		var counts = specs.ToDictionary(s => s.Id, s => s.PageCount ?? shape.PagesPerRepository, StringComparer.Ordinal);
		var content = new FakeSiteContent { AssemblerYaml = AssemblerYaml(repositories), NavigationYaml = NavigationYaml(repositories) };
		WriteNarrative(content, repositories);
		foreach (var (repository, path, markdown) in loosePages)
			AddLoosePage(content, specs, repository, path, markdown);

		var random = new Random(seed);
		var crossLinks = new List<FakeCrossLink>();
		foreach (var spec in specs)
			WriteReference(content, spec, repositories, counts, random, crossLinks);
		var validator = new WorldValidator(content, specs);
		validator.Validate();
		validator.ValidateCrossLinks(crossLinks);
		return new WorldPlan(content, crossLinks);
	}

	private static void AddLoosePage(
		FakeSiteContent content,
		IReadOnlyList<ProductSpec> specs,
		string repository,
		string path,
		string markdown
	)
	{
		if (repository == Narrative)
		{
			_ = content.File(Narrative, path, markdown);
			return;
		}
		var spec = specs.FirstOrDefault(s => s.Id == repository)
			?? throw new InvalidOperationException($"The page '{path}' is for '{repository}', which is not a product of the world.");
		spec.Pages[path] = markdown;
	}

	private void WriteReference(
		FakeSiteContent content,
		ProductSpec spec,
		IReadOnlyList<string> repositories,
		IReadOnlyDictionary<string, int> counts,
		Random random,
		List<FakeCrossLink> crossLinks
	)
	{
		var repository = spec.Id;
		var pages = new Dictionary<string, string> { ["index.md"] = IndexMarkdown(spec) };
		for (var page = 1; page <= counts[repository]; page++)
		{
			var path = $"page-{page:00}.md";
			pages[path] = PageMarkdown(spec, path, page, repositories, counts, random, crossLinks);
		}
		foreach (var (folder, count) in spec.GeneratedFolders)
		{
			pages[$"{folder}/index.md"] = $"# {folder}\n\nPages of {folder}.\n";
			for (var page = 1; page <= count; page++)
			{
				var place = repository + "/" + folder;
				pages[$"{folder}/page-{page:00}.md"] =
					$"# {FakeText.PageTitle(seed, place, page)}\n\n## {FakeText.SectionHeadings(seed, place, page, 1)[0]}\n\n{FakeText.SectionBody(seed, place, page, 1)}\n";
			}
		}
		foreach (var (path, markdown) in spec.Pages)
			pages[path] = markdown;
		foreach (var folder in pages.Keys.Where(p => p.Contains('/')).Select(p => p[..p.IndexOf('/')]).Distinct().ToArray())
			_ = pages.TryAdd($"{folder}/index.md", $"# {folder}\n\nPages of {folder}.\n");
		foreach (var (product, page, anchor) in spec.Links)
			pages["index.md"] += $"\nSee [{product} {page}]({product}://{page}#{anchor}).\n";

		foreach (var (path, markdown) in pages)
			_ = content.File(repository, path, markdown);
		if (spec.Redirects.Count > 0)
			_ = content.File(
				repository,
				"redirects.yml",
				$"redirects:\n{string.Concat(spec.Redirects.Select(r => $"  '{r.Key}': '{r.Value}'\n"))}"
			);
		_ = content.File(repository, "docset.yml", Docset(repository, pages.Keys, spec.Hidden));
	}

	private static string IndexMarkdown(ProductSpec spec) => $"# {spec.Id} reference\n\nStart with [the first page](page-01.md).\n";

	private string PageMarkdown(
		ProductSpec spec,
		string path,
		int page,
		IReadOnlyList<string> repositories,
		IReadOnlyDictionary<string, int> counts,
		Random random,
		List<FakeCrossLink> crossLinks
	)
	{
		var lines = new List<string>();
		if (spec.AppliesTo is { } appliesTo)
			lines.AddRange(["---", "applies_to:", $"  {appliesTo}", "---"]);
		lines.AddRange([$"# {FakeText.PageTitle(seed, spec.Id, page)}", ""]);
		var headings = FakeText.SectionHeadings(seed, spec.Id, page, shape.SectionsPerPage);
		for (var section = 1; section <= shape.SectionsPerPage; section++)
			lines.AddRange([$"## {headings[section - 1]}", "", FakeText.SectionBody(seed, spec.Id, page, section), ""]);
		if (page > 1)
			lines.AddRange([$"Back to [the previous page](page-{page - 1:00}.md).", ""]);
		var others = repositories.Where(r => r != spec.Id).ToArray();
		for (var link = 0; link < shape.CrossLinksPerPage && others.Length > 0; link++)
		{
			var target = others[random.Next(others.Length)];
			if (GeneratedPagesOf(target, counts[target]) is not { Length: > 0 } candidates)
				continue;
			var targetPage = candidates[random.Next(candidates.Length)];
			var targetNumber = int.Parse(targetPage.AsSpan()[5..^3], System.Globalization.CultureInfo.InvariantCulture);
			var anchor = FakeText.SectionAnchor(
				seed,
				target,
				targetNumber,
				random.Next(1, shape.SectionsPerPage + 1),
				shape.SectionsPerPage
			);
			crossLinks.Add(new FakeCrossLink(spec.Id, path, target, targetPage, anchor));
			lines.AddRange([$"See [{target} {targetPage}]({target}://{targetPage}#{anchor}).", ""]);
		}
		return string.Join("\n", lines);
	}

	/// <summary>The generated pages of a product the caller did not replace: their headings are known.</summary>
	private string[] GeneratedPagesOf(string product, int count) =>
		Enumerable.Range(1, count).Select(n => $"page-{n:00}.md").Where(p => !_byId[product].Pages.ContainsKey(p)).ToArray();

	/// <summary>The table of contents: the pages of the top level, the hidden ones, then a folder for each first path segment.</summary>
	public static string Docset(string repository, IEnumerable<string> paths, IReadOnlySet<string>? hidden = null)
	{
		hidden ??= new HashSet<string>();
		var markdown = paths.Where(p => p.EndsWith(".md", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
		var top = markdown
			.Where(p => !p.Contains('/') && !hidden.Contains(p))
			.OrderBy(p => p != "index.md")
			.ThenBy(p => p, StringComparer.Ordinal);
		var toc = string.Concat(top.Select(p => $"  - file: {p}\n"));
		toc += string.Concat(markdown.Where(hidden.Contains).Select(p => $"  - hidden: {p}\n"));
		foreach (var folder in markdown
			.Where(p => p.Contains('/'))
			.GroupBy(p => p[..p.IndexOf('/')])
			.OrderBy(g => g.Key, StringComparer.Ordinal))
		{
			var children = folder
				.Select(p => p[(folder.Key.Length + 1)..])
				.OrderBy(p => p != "index.md")
				.ThenBy(p => p, StringComparer.Ordinal);
			toc += $"  - folder: {folder.Key}\n    children:\n{string.Concat(children.Select(p => $"      - file: {p}\n"))}";
		}
		return $"project: {repository}\ntoc:\n{toc}";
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
		  dev:
		    uri: https://dev.elastic.co
		    path_prefix: docs
		    content_source: next
		    allow_indexing: false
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
