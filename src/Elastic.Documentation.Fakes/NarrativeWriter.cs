// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

/// <summary>The narrative folders that are mounted in the navigation, besides the reference and the release notes.</summary>
internal sealed record NarrativePlan(
	string DocsetToc,
	IReadOnlyList<string> Sections,
	IReadOnlyDictionary<string, List<string>> NestedTocs
);

/// <summary>
/// Writes the narrative repository: guide sections that are trees of folders and nested <c>toc.yml</c> files down to
/// <c>maxDepth</c> levels, with listing pages on some of them, a release notes folder for every product and a reference page that
/// lists the products. The products are not part of it: they are mounted under <c>reference</c> by the navigation.
/// </summary>
internal sealed class NarrativeWriter(
	int seed,
	FakeSiteContent content,
	int maxDepth,
	SyntaxMode syntax = SyntaxMode.None,
	bool layouts = false
)
{
	private static readonly string Narrative = NarrativeRepository.RepositoryName;

	// a toc inside a toc is mounted in the navigation like any other, below the toc it is in
	private readonly Dictionary<string, List<string>> _nested = [];
	private static readonly string[] GetStarted = ["get-started"];
	private static readonly string[] LeadingTocs = ["file: index.md", "toc: get-started"];
	private static readonly string[] TrailingTocs = ["toc: reference", "toc: troubleshoot", "toc: release-notes"];
	private static readonly string[] GuideNames = ["solutions", "manage-data", "explore-analyze", "deploy-manage", "extend"];

	public NarrativePlan Write(IReadOnlyList<ProductSpec> products, int sectionCount)
	{
		var sections = GuideNames
			.OrderBy(name => FakeText.RandomFor(seed, name, 0, -2).Next())
			.Take(Math.Clamp(sectionCount, 1, GuideNames.Length))
			.ToArray();
		_ = content.File(Narrative, "index.md", Home(products, sections));
		if (layouts)
			_ = content.File(Narrative, "404.md", "---\nlayout: not-found\n---\n\n# 404 - Page not found\n");
		WriteSection("get-started", Math.Min(2, maxDepth));
		foreach (var section in sections)
			WriteSection(section, maxDepth);
		WriteSection("troubleshoot", Math.Min(3, maxDepth));
		WriteReference(products);
		WriteReleaseNotes(products);
		var toc = string.Concat(
			LeadingTocs
				.Concat(sections.Select(s => $"toc: {s}"))
				.Concat(TrailingTocs)
				.Concat(layouts ? ["hidden: 404.md"] : [])
				.Select(e => $"  - {e}\n")
		);
		return new NarrativePlan(toc, sections, _nested);
	}

	/// <summary>The home page, in the landing layout: a card for each guide section and for the first products, as the real site's is.</summary>
	private string Home(IReadOnlyList<ProductSpec> products, string[] sections)
	{
		var guides = string.Concat(
			GetStarted.Concat(sections).Select(
				s =>
					$"\n:::{{link-card}}\ntitle: {Title(s)}\nlink: /{s}/index.md\ndescription: {FakeText.PageTitle(seed, s, 0)}.\nlinks:\n  - label: {FakeText.PageTitle(seed, s + "/page-01.md", 1)}\n    url: /{s}/page-01.md\n:::\n"
			)
		);
		var references = string.Concat(
			products.Take(6).Select(
				p =>
					$"\n:::{{link-card}}\ntitle: {p.Display}\nlink: {p.Id}://index.md\ndescription: The reference of {p.Display}.\nlinks:\n  - label: Release notes\n    url: /release-notes/{p.Id}/index.md\n:::\n"
			)
		);
		return $"---\nlayout: landing-page\n---\n\n# Welcome\n\nThe documentation of every product, from one place.\n\n::::{{card-group}}\n:title: Guides\n:id: guides\n{guides}::::\n\n::::{{card-group}}\n:title: Reference\n:id: reference\n{references}::::\n";
	}

	private static string Title(string name) =>
		string.Join(' ', name.Split('-').Select((w, i) => i == 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w));

	private void WriteSection(string name, int depth)
	{
		_ = content.File(Narrative, $"{name}/index.md", Index(name, listing: true));
		_ = content.File(Narrative, $"{name}/toc.yml", $"toc:\n  - file: index.md\n{Tree(name, name, 1, depth, 2)}");
	}

	/// <summary>The entries of one folder: its pages, then up to two folders, each a folder of this toc or a toc of its own.</summary>
	private string Tree(string toc, string directory, int level, int depth, int indent)
	{
		var pad = new string(' ', indent);
		var yaml = new StringBuilder();
		var pages = 2 + FakeText.RandomFor(seed, directory, level, 1).Next(2);
		for (var page = 1; page <= pages; page++)
		{
			var path = $"{directory}/page-{page:00}.md";
			_ = content.File(Narrative, path, Page(path, page) + SyntaxOf(path, page));
			_ = yaml.Append(CultureInfo.InvariantCulture, $"{pad}- file: page-{page:00}.md\n");
		}
		if (level >= depth)
			return yaml.ToString();
		var random = FakeText.RandomFor(seed, directory, level, 2);
		var folders = random.Next(100) < 35 ? 2 : 1;
		for (var folder = 1; folder <= folders; folder++)
		{
			// the first folder always goes on to the full depth, the second stops where the seed says
			var childDepth = folder == 1 ? depth : level + random.Next(1, Math.Max(2, depth - level + 1));
			var name = $"{FakeText.Anchor(FakeText.PageTitle(seed, directory, 100 + folder)).Split('-')[0]}-{level}{folder}";
			var childPath = $"{directory}/{name}";
			_ = content.File(Narrative, $"{childPath}/index.md", Index(childPath, listing: random.Next(2) == 0));
			var asToc = random.Next(100) < 30;
			if (asToc)
			{
				_ = content.File(
					Narrative,
					$"{childPath}/toc.yml",
					$"toc:\n  - file: index.md\n{Tree(childPath, childPath, level + 1, childDepth, 2)}"
				);
				_ = yaml.Append(CultureInfo.InvariantCulture, $"{pad}- toc: {name}\n");
				if (!_nested.TryGetValue(toc, out var list))
					_nested[toc] = list = [];
				list.Add(childPath);
			}
			else
				_ = yaml.Append(
					CultureInfo.InvariantCulture,
					$"{pad}- folder: {name}\n{pad}  children:\n{pad}    - file: index.md\n{Tree(toc, childPath, level + 1, childDepth, indent + 4)}"
				);
		}
		return yaml.ToString();
	}

	/// <summary>The syntax pieces of a page, with the files they need written to the narrative repository.</summary>
	private string SyntaxOf(string path, int page)
	{
		if (syntax == SyntaxMode.None)
			return string.Empty;
		var pieces = FakeSyntax.PickFor(seed, path, page);
		foreach (var (file, text) in pieces.SelectMany(p => p.Files ?? new Dictionary<string, string>()))
			_ = content.File(Narrative, file, text);
		return FakeSyntax.Append(pieces);
	}

	private string Index(string place, bool listing) =>
		$"# {FakeText.PageTitle(seed, place, 0)}\n\n{FakeText.SectionBody(seed, place, 0, 1)}\n"
			+ (listing ? "\n:::{list-sub-pages}\n:::\n" : string.Empty);

	private string Page(string path, int page) =>
		$"# {FakeText.PageTitle(seed, path, page)}\n\n## {FakeText.SectionHeadings(seed, path, page, 2)[0]}\n\n{FakeText.SectionBody(seed, path, page, 1)}\n\n## {FakeText.SectionHeadings(seed, path, page, 2)[1]}\n\n{FakeText.SectionBody(seed, path, page, 2)}\n";

	private void WriteReference(IReadOnlyList<ProductSpec> products)
	{
		_ = content.File(
			Narrative,
			"reference/index.md",
			$"---\nlayout: directory\ndescription: Explore the reference documentation for the Elastic Stack. Whether you are configuring security protocols, enhancing search functionalities, or integrating with cloud services, our detailed manuals, API guides, and configuration settings provide the information you need.\n---\n\n# Reference\n\nThe reference of every product.\n\n{string.Concat(products.Select(p => $"- [{p.Display}]({p.Id}://index.md)\n"))}"
		);
		_ = content.File(Narrative, "reference/toc.yml", "toc:\n  - file: index.md\n");
	}

	/// <summary>The release notes: a folder for each product with a page for each of its versions, newest first.</summary>
	private void WriteReleaseNotes(IReadOnlyList<ProductSpec> products)
	{
		_ = content.File(
			Narrative,
			"release-notes/index.md",
			$"# Release notes\n\nWhat changed in each version of each product.\n\n:::{{list-sub-pages}}\n:::\n"
		);
		var toc = new StringBuilder("toc:\n  - file: index.md\n");
		foreach (var product in products)
		{
			var versions = VersionsOf(product.Id);
			_ = content.File(
				Narrative,
				$"release-notes/{product.Id}/index.md",
				$"# {product.Display} release notes\n\nThe versions of {product.Display}, newest first.\n\n:::{{list-sub-pages}}\n:::\n"
			);
			_ = toc.Append(CultureInfo.InvariantCulture, $"  - folder: {product.Id}\n    children:\n      - file: index.md\n");
			foreach (var version in versions)
			{
				var file = $"{version.Replace('.', '-')}.md";
				_ = content.File(Narrative, $"release-notes/{product.Id}/{file}", ReleaseNotes(product, version));
				_ = toc.Append(CultureInfo.InvariantCulture, $"      - file: {file}\n");
			}
		}
		_ = content.File(Narrative, "release-notes/toc.yml", toc.ToString());
	}

	/// <summary>The versions a product released, newest first: between two and five, from the seed.</summary>
	internal string[] VersionsOf(string product)
	{
		var random = FakeText.RandomFor(seed, product, 0, -4);
		var minor = random.Next(1, 4);
		var count = random.Next(2, 6);
		return [.. Enumerable.Range(0, count).Select(i => $"9.{minor + count - 1 - i}.{random.Next(0, 3)}")];
	}

	private string ReleaseNotes(ProductSpec product, string version) =>
		$"# {product.Display} {version}\n\n## Features and enhancements\n\n"
			+ string.Concat(Enumerable.Range(1, 3).Select(i => $"- {FakeText.PageTitle(seed, $"{product.Id}/{version}", i)}.\n"))
			+ $"\n## Fixes\n\n- {FakeText.PageTitle(seed, $"{product.Id}/{version}", 9)}.\n";
}
