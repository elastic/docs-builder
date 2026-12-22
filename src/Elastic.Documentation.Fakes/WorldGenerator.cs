// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

internal sealed record WorldPlan(FakeSiteContent Content, IReadOnlyList<FakeCrossLink> CrossLinks, IReadOnlyList<FakeFault> Faults);

/// <summary>What a caller chose about the shape of a world, besides its size.</summary>
internal sealed record WorldOptions(
	LinkTopology Links,
	NavigationShape Navigation,
	bool Versioned,
	Fault Faults,
	bool NavigationPreview = false,
	SyntaxMode Syntax = SyntaxMode.None,
	IReadOnlyList<FakeApi>? Apis = null,
	bool Layouts = false
)
{
	public static WorldOptions Default { get; } = new(LinkTopology.Mesh, NavigationShape.Flat, false, Fault.None);
}

/// <summary>Writes the repositories of a world: the same seed, shape and specs always give the same files.</summary>
internal sealed class WorldGenerator(int seed, WorldShape shape, WorldOptions options)
{
	private static readonly string Narrative = NarrativeRepository.RepositoryName;

	private static readonly string[] GetStarted = ["get-started"];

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
		var content = new FakeSiteContent
		{
			AssemblerYaml = WithFlags(AssemblerYaml(repositories), options.NavigationPreview, options.Apis is { Count: > 0 }),
			NavigationYaml = string.Empty
		};
		var depth = Math.Max(shape.NarrativeDepth, options.Navigation.Levels ?? 0);
		var narrative = new NarrativeWriter(seed, content, Math.Min(depth, 8), options.Syntax, options.Layouts).Write(
			specs,
			shape.GuideSections
		);
		var (navigationYaml, previewYaml, urlPaths) = Compose(repositories, narrative);
		content.NavigationYaml = navigationYaml;
		content.NavigationPreviewYaml = previewYaml;
		content.UrlPaths = urlPaths;
		content.Apis = options.Apis ?? [];
		_ = content.File(Narrative, "docset.yml", $"project: {Narrative}\ntoc:\n{narrative.DocsetToc}{ApiDeclarations(content.Apis)}");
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
		var redirectEntries = new Dictionary<string, string>();
		for (var page = 1; page <= counts[repository]; page++)
		{
			var path = options.Navigation.PathOf(page);
			pages[path] = PageMarkdown(spec, path, page, repositories, counts, random, crossLinks);
			if (options.Syntax != SyntaxMode.None)
				AddSyntax(pages, path, FakeSyntax.PickFor(seed, spec.Id, page));
			if (options.Navigation.IsHidden(page))
				_ = spec.Hidden.Add(path);
			if (options.Navigation.IsRedirected(page))
				spec.Redirects[$"moved-page-{page:00}.md"] = path;
			else if (options.Layouts && page % 4 == 2)
				AddRedirect(spec, page, path, redirectEntries);
		}
		if (options.Syntax == SyntaxMode.All && spec.Id == repositories[0])
			AddSyntaxPages(pages);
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
		foreach (var folder in pages
			.Keys
			.Where(k => k.EndsWith(".md", StringComparison.Ordinal))
			.SelectMany(FoldersOf)
			.Distinct()
			.ToArray())
			_ = pages.TryAdd($"{folder}/index.md", $"# {folder[(folder.LastIndexOf('/') + 1)..]}\n\nPages of {folder}.\n");
		foreach (var (product, page, anchor) in spec.Links)
			pages["index.md"] += $"\nSee [{product} {page}]({product}://{page}#{anchor}).\n";

		foreach (var (path, markdown) in pages)
			_ = content.File(repository, path, markdown);
		if (spec.Redirects.Count > 0)
			_ = content.File(
				repository,
				"redirects.yml",
				$"redirects:\n{string.Concat(spec.Redirects.Select(r => redirectEntries.GetValueOrDefault(r.Key) ?? $"  '{r.Key}': '{r.Value}'\n"))}"
			);
		_ = content.File(repository, "docset.yml", Docset(repository, pages.Keys, spec.Hidden));
	}

	private static void AddSyntax(Dictionary<string, string> pages, string path, IReadOnlyList<SyntaxPiece> pieces)
	{
		pages[path] += FakeSyntax.Append(pieces);
		foreach (var (file, text) in pieces.SelectMany(p => p.Files ?? new Dictionary<string, string>()))
			pages[file] = text;
	}

	private static void AddSyntaxPages(Dictionary<string, string> pages)
	{
		foreach (var piece in FakeSyntax.Pieces)
		{
			pages[FakeSyntax.PathOf(piece.Id)] = $"# Syntax: {piece.Id}\n\n{piece.Markdown}\n";
			foreach (var (file, text) in piece.Files ?? new Dictionary<string, string>())
				pages[file] = text;
		}
	}

	/// <summary>The index of a product: a hub page for about a third of them in a world with layouts, a plain page otherwise.</summary>
	private string IndexMarkdown(ProductSpec spec)
	{
		if (!options.Layouts || FakeText.RandomFor(seed, spec.Id, 0, -9).Next(3) != 0)
			return $"# {spec.Id} reference\n\nStart with [the first page](page-01.md).\n";
		return $"---\nlayout: hub\n---\n\n:::{{hero}}\n:icon: {spec.Id}\n:title: {spec.Display} documentation hub\n:description: {FakeText.PageTitle(seed, spec.Id, 0)}.\n:primary-action: [Start here](#start)\n:::\n\n## Start\n\nStart with [the first page](page-01.md).\n";
	}

	/// <summary>A redirect that moves anchors with it: one remaps an anchor of the old page, the other drops them all.</summary>
	private void AddRedirect(ProductSpec spec, int page, string target, Dictionary<string, string> entries)
	{
		var from = $"moved-page-{page:00}.md";
		spec.Redirects[from] = target;
		var anchor = FakeText.SectionAnchor(seed, spec.Id, page, 1, shape.SectionsPerPage);
		entries[from] = page % 8 == 2
			? $"  '{from}':\n    to: '{target}'\n    anchors:\n      'old-anchor': '{anchor}'\n"
			: $"  '{from}':\n    to: '{target}'\n    anchors: '!'\n";
	}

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

	/// <summary>The <c>api</c> block of the narrative docset: each API is a key with one entry, as the docset schema asks.</summary>
	private static string ApiDeclarations(IReadOnlyList<FakeApi> apis) =>
		apis.Count == 0
			? string.Empty
			: "api:\n"
				+ string.Concat(
					apis.Select(
						a =>
							$"  {a.Key}:\n    - spec: {a.SpecFile}\n      product: {a.Product}\n      repository: {FakeOpenApi.Repository}\n"
					)
				);

	// the flags go into the environment the builds use, as the environment's own feature_flags do
	private static string WithFlags(string yaml, bool navigationPreview, bool api)
	{
		// website-search loads the elastic.co search the masthead's Search button opens. The script is a module and elastic.co sends no CORS
		// headers, so the fake host serves it from its own origin (MemorySiteHost proxies /search/).
		var flags = string.Concat(
			"      website-search: true\n",
			navigationPreview ? "      navigation-preview: true\n" : string.Empty,
			api ? "      assembler-api-explorer: true\n" : string.Empty
		);
		return yaml.Replace(
			"    allow_indexing: true\n",
			"    allow_indexing: true\n    website_search_url: /search/elastic-website-search.js\n    feature_flags:\n" + flags,
			StringComparison.Ordinal
		);
	}

	/// <summary>
	/// The navigation, as <c>navigation.yml</c> and as <c>navigation_preview.yml</c>: the narrative sections, then the reference with
	/// every product mounted below it, some as islands and some nested in an earlier product, then the troubleshooting and the
	/// release notes. Every product is linked once.
	/// </summary>
	private (string Navigation, string Preview, IReadOnlyDictionary<string, string> Paths) Compose(
		IReadOnlyList<string> repositories,
		NarrativePlan narrative
	)
	{
		var random = FakeText.RandomFor(seed, "navigation", 0, -3);
		var parents = new Dictionary<string, string?>();
		var islands = new HashSet<string>();
		for (var index = 0; index < repositories.Count; index++)
		{
			var repository = repositories[index];
			parents[repository] = (index > 0 && random.Next(3) > 0) ? repositories[random.Next(Math.Max(0, index - 3), index)] : null;
			if (random.Next(2) == 0)
				_ = islands.Add(repository);
		}
		var roots = repositories.Where(r => parents[r] is null).ToArray();
		var guides = GetStarted.Concat(narrative.Sections).ToArray();
		var phantoms = "phantoms:\n  - toc: docs-content://\n";

		string Reference(int indent)
		{
			var pad = new string(' ', indent);
			return $"{pad}- toc: reference\n{pad}  path_prefix: reference\n"
				+ (roots.Length > 0
					? $"{pad}  children:\n"
						+ string.Concat(roots.Select(r => Node(r, "reference", repositories, parents, islands, indent + 4)))
					: string.Empty);
		}

		var navigation = phantoms
			+ "toc:\n"
			+ string.Concat(guides.Select(g => Guide(g, narrative, 2)))
			+ Reference(2)
			+ Guide("troubleshoot", narrative, 2)
			+ "  - toc: release-notes\n"
			+ (options.Apis is { Count: > 0 } ? "  - section: APIs\n    floating: api\n" : string.Empty);
		var preview = phantoms
			+ "toc:\n  - section: Guides\n    children:\n"
			+ string.Concat(guides.Select(g => Guide(g, narrative, 6)))
			+ "  - section: Reference\n    children:\n"
			+ Reference(6)
			+ "  - section: Troubleshoot\n    children:\n"
			+ Guide("troubleshoot", narrative, 6)
			+ "  - section: Release notes\n    children:\n      - toc: release-notes\n"
			+ (options.Apis is { Count: > 0 } ? "  - section: APIs\n    external: /api/\n    floating: api\n" : string.Empty);
		return (navigation, preview, repositories.ToDictionary(r => r, r => UrlPath(r, parents)));
	}

	/// <summary>A narrative toc and the tocs it holds, each mounted below the one it is in.</summary>
	private static string Guide(string toc, NarrativePlan narrative, int indent)
	{
		var pad = new string(' ', indent);
		var yaml = toc.Contains('/')
			? $"{pad}- toc: {NarrativeRepository.RepositoryName}://{toc}\n{pad}  path_prefix: {toc}\n"
			: $"{pad}- toc: {toc}\n";
		if (narrative.NestedTocs.TryGetValue(toc, out var children))
			yaml += $"{pad}  children:\n" + string.Concat(children.Select(c => Guide(c, narrative, indent + 4)));
		return yaml;
	}

	private static string UrlPath(string repository, Dictionary<string, string?> parents) =>
		parents[repository] is { } parent ? $"{UrlPath(parent, parents)}/{repository}" : $"reference/{repository}";

	private static string Node(
		string repository,
		string prefix,
		IReadOnlyList<string> repositories,
		Dictionary<string, string?> parents,
		HashSet<string> islands,
		int indent
	)
	{
		var pad = new string(' ', indent);
		var path = $"{prefix}/{repository}";
		var children = repositories.Where(r => parents[r] == repository).ToArray();
		var yaml = $"{pad}- toc: {repository}://\n{pad}  path_prefix: {path}\n"
			+ (islands.Contains(repository) ? $"{pad}  island: true\n" : string.Empty);
		if (children.Length > 0)
			yaml += $"{pad}  children:\n" + string.Concat(children.Select(c => Node(c, path, repositories, parents, islands, indent + 4)));
		return yaml;
	}
}
