// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

internal sealed record WorldPlan(FakeSiteContent Content, IReadOnlyList<FakeCrossLink> CrossLinks, IReadOnlyList<FakeFault> Faults);

/// <summary>What a caller chose about the shape of a world, besides its size.</summary>
internal sealed record WorldOptions(LinkTopology Links, NavigationShape Navigation, bool Versioned, Fault Faults)
{
	public static WorldOptions Default { get; } = new(LinkTopology.Mesh, NavigationShape.Flat, false, Fault.None);
}

/// <summary>Writes the repositories of a world: the same seed, shape and specs always give the same files.</summary>
internal sealed class WorldGenerator(int seed, WorldShape shape, WorldOptions options)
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
		var counts = specs.ToDictionary(
			s => s.Id,
			s => s.PageCount ?? options.Navigation.Pages ?? shape.PagesPerRepository,
			StringComparer.Ordinal
		);
		var sections = Sections(repositories.Length);
		var (navigationYaml, urlPaths) = Compose(repositories, sections);
		var content = new FakeSiteContent
		{
			AssemblerYaml = AssemblerYaml(repositories),
			NavigationYaml = navigationYaml,
			UrlPaths = urlPaths
		};
		WriteNarrative(content, repositories, sections);
		foreach (var (repository, path, markdown) in loosePages)
			AddLoosePage(content, specs, repository, path, markdown);

		var random = new Random(seed);
		var crossLinks = new List<FakeCrossLink>();
		foreach (var spec in specs)
			WriteReference(content, spec, repositories, counts, random, crossLinks);
		var validator = new WorldValidator(content, specs);
		validator.Validate();
		validator.ValidateCrossLinks(crossLinks);
		return new WorldPlan(content, crossLinks, new FaultInjector(content, repositories).Inject(options.Faults));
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
			var path = options.Navigation.PathOf(page);
			pages[path] = PageMarkdown(spec, path, page, repositories, counts, random, crossLinks);
			if (options.Navigation.IsHidden(page))
				_ = spec.Hidden.Add(path);
			if (options.Navigation.IsRedirected(page))
				spec.Redirects[$"moved-page-{page:00}.md"] = path;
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
		foreach (var folder in pages.Keys.SelectMany(FoldersOf).Distinct().ToArray())
			_ = pages.TryAdd($"{folder}/index.md", $"# {folder[(folder.LastIndexOf('/') + 1)..]}\n\nPages of {folder}.\n");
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
		if (AppliesToLines(spec, page) is { Length: > 0 } appliesTo)
			lines.AddRange(["---", .. appliesTo, "---"]);
		lines.AddRange([$"# {FakeText.PageTitle(seed, spec.Id, page)}", ""]);
		var headings = FakeText.SectionHeadings(seed, spec.Id, page, shape.SectionsPerPage);
		for (var section = 1; section <= shape.SectionsPerPage; section++)
			lines.AddRange([$"## {headings[section - 1]}", "", FakeText.SectionBody(seed, spec.Id, page, section), ""]);
		if (page > 1)
			lines.AddRange([$"Back to [the previous page]({RelativeLink(path, options.Navigation.PathOf(page - 1))}).", ""]);
		var others = options.Links.TargetsOf(Array.IndexOf(repositories.ToArray(), spec.Id), repositories);
		for (var link = 0; link < shape.CrossLinksPerPage && others.Count > 0; link++)
		{
			var target = others[random.Next(others.Count)];
			if (GeneratedPagesOf(target, counts[target]) is not { Length: > 0 } candidates)
				continue;
			var targetNumber = candidates[random.Next(candidates.Length)];
			var targetPage = options.Navigation.PathOf(targetNumber);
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

	private static readonly string[] Lifecycles = ["ga 9.0", "beta 9.1", "preview 9.2", "deprecated 9.1", "ga 9.3"];

	/// <summary>The <c>applies_to</c> lines of the front matter: what the caller set for the product, or with a versioned world, one that changes from page to page.</summary>
	private string[] AppliesToLines(ProductSpec spec, int page)
	{
		if (spec.AppliesTo is { } appliesTo)
			return ["applies_to:", $"  {appliesTo}"];
		if (!options.Versioned)
			return [];
		var stack = $"  stack: {Lifecycles[(page - 1) % Lifecycles.Length]}";
		return page % 2 == 0 ? ["applies_to:", stack, "  serverless: ga"] : ["applies_to:", stack];
	}

	/// <summary>The numbers of the generated pages of a product the caller did not replace: their headings are known.</summary>
	private int[] GeneratedPagesOf(string product, int count) =>
		Enumerable.Range(1, count).Where(n => !_byId[product].Pages.ContainsKey(options.Navigation.PathOf(n))).ToArray();

	/// <summary>The link from the page at <paramref name="from"/> to the page at <paramref name="to"/>, as a relative path.</summary>
	internal static string RelativeLink(string from, string to)
	{
		var fromDirectory = from.Split('/')[..^1];
		var toParts = to.Split('/');
		var common = 0;
		while (common < fromDirectory.Length && common < toParts.Length - 1 && fromDirectory[common] == toParts[common])
			common++;
		return string.Concat(Enumerable.Repeat("../", fromDirectory.Length - common)) + string.Join('/', toParts[common..]);
	}

	/// <summary>Every folder a path is below: <c>a/b/c.md</c> is below <c>a</c> and <c>a/b</c>.</summary>
	private static IEnumerable<string> FoldersOf(string path)
	{
		var parts = path.Split('/');
		for (var depth = 1; depth < parts.Length; depth++)
			yield return string.Join('/', parts[..depth]);
	}

	/// <summary>The table of contents: the pages of the top level, the hidden ones, then a folder for each first path segment, to any depth.</summary>
	public static string Docset(string repository, IEnumerable<string> paths, IReadOnlySet<string>? hidden = null)
	{
		hidden ??= new HashSet<string>();
		var markdown = paths.Where(p => p.EndsWith(".md", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
		return $"project: {repository}\ntoc:\n{Entries(markdown, 2, hidden)}";
	}

	/// <summary>The entries of one folder: its files, index first, its hidden files, then a folder entry for each folder below it.</summary>
	private static string Entries(string[] paths, int indent, IReadOnlySet<string> hidden)
	{
		var pad = new string(' ', indent);
		var files = paths
			.Where(p => !p.Contains('/') && !hidden.Contains(p))
			.OrderBy(p => p != "index.md")
			.ThenBy(p => p, StringComparer.Ordinal);
		var entries = string.Concat(files.Select(p => $"{pad}- file: {p}\n"));
		entries += string.Concat(paths.Where(p => !p.Contains('/') && hidden.Contains(p)).Select(p => $"{pad}- hidden: {p}\n"));
		foreach (var folder in paths
			.Where(p => p.Contains('/'))
			.GroupBy(p => p[..p.IndexOf('/')])
			.OrderBy(g => g.Key, StringComparer.Ordinal))
		{
			var children = folder.Select(p => p[(folder.Key.Length + 1)..]).ToArray();
			entries += $"{pad}- folder: {folder.Key}\n{pad}  children:\n{Entries(children, indent + 4, new HashSet<string>())}";
		}
		return entries;
	}

	private static readonly string[] SectionNames = ["solutions", "deploy-manage", "manage-data", "explore-analyze", "troubleshoot"];

	/// <summary>The narrative folders the repositories are composed under: more repositories, more sections.</summary>
	private string[] Sections(int repositories) =>
		[
			.. SectionNames.OrderBy(name => FakeText.RandomFor(seed, name, 0, -2).Next()).Take(
				Math.Clamp(1 + (repositories / 3), 2, SectionNames.Length)
			)
		];

	private static void WriteNarrative(FakeSiteContent content, IReadOnlyList<string> repositories, string[] sections)
	{
		var toc = "  - file: index.md\n  - toc: get-started\n" + string.Concat(sections.Select(s => $"  - toc: {s}\n"));
		_ = content
			.File(Narrative, "docset.yml", $"project: {Narrative}\ntoc:\n{toc}")
			.File(
				Narrative,
				"index.md",
				$"# Welcome\n\nStart with [get started](get-started/index.md).\n\n{string.Concat(repositories.Select(r => $"- [{r}]({r}://index.md)\n"))}"
			)
			.File(Narrative, "get-started/toc.yml", "toc:\n  - file: index.md\n")
			.File(Narrative, "get-started/index.md", "# Get started\n\nPick a product from the [welcome page](../index.md).\n");
		foreach (var section in sections)
			_ = content.File(Narrative, $"{section}/toc.yml", "toc:\n  - file: index.md\n").File(
				Narrative,
				$"{section}/index.md",
				$"# {section}\n\nThe products of this section are below it.\n"
			);
	}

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

	/// <summary>
	/// Composes the repositories over the sections: each is a child of a section, a child of an earlier repository of its section,
	/// or stands alone, chosen from the seed. Every repository is linked once.
	/// </summary>
	private (string Yaml, IReadOnlyDictionary<string, string> Paths) Compose(IReadOnlyList<string> repositories, string[] sections)
	{
		var random = FakeText.RandomFor(seed, "navigation", 0, -3);
		var parents = new Dictionary<string, string?>();
		var sectionOf = new Dictionary<string, string>();
		for (var index = 0; index < repositories.Count; index++)
		{
			var repository = repositories[index];
			var section = index < sections.Length ? sections[index] : sections[random.Next(sections.Length)];
			sectionOf[repository] = section;
			var siblings = repositories.Take(index).Where(r => sectionOf[r] == section).ToArray();
			parents[repository] = (siblings.Length > 0 && random.Next(3) == 0) ? siblings[random.Next(siblings.Length)] : null;
		}
		var yaml = "phantoms:\n  - toc: docs-content://\ntoc:\n  - toc: get-started\n";
		foreach (var section in sections)
		{
			yaml += $"  - toc: {section}\n";
			var roots = repositories.Where(r => sectionOf[r] == section && parents[r] is null).ToArray();
			if (roots.Length > 0)
				yaml += "    children:\n" + string.Concat(roots.Select(r => Node(r, section, repositories, parents, 6)));
		}
		return (yaml, repositories.ToDictionary(r => r, r => UrlPath(r, sectionOf, parents)));
	}

	private static string UrlPath(string repository, Dictionary<string, string> sectionOf, Dictionary<string, string?> parents) =>
		parents[repository] is { } parent ? $"{UrlPath(parent, sectionOf, parents)}/{repository}" : $"{sectionOf[repository]}/{repository}";

	private static string Node(
		string repository,
		string prefix,
		IReadOnlyList<string> repositories,
		Dictionary<string, string?> parents,
		int indent
	)
	{
		var pad = new string(' ', indent);
		var path = $"{prefix}/{repository}";
		var children = repositories.Where(r => parents[r] == repository).ToArray();
		var yaml = $"{pad}- toc: {repository}://\n{pad}  path_prefix: {path}\n";
		if (children.Length > 0)
			yaml += $"{pad}  children:\n" + string.Concat(children.Select(c => Node(c, path, repositories, parents, indent + 4)));
		return yaml;
	}
}
