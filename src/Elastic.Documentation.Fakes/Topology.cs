// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;

namespace Elastic.Documentation.Fakes;

/// <summary>Which products link to which: the shape of the cross links of a world. Products are taken in the order of the world.</summary>
public sealed class LinkTopology
{
	private readonly Func<int, IReadOnlyList<string>, IReadOnlyList<string>> _targets;

	private LinkTopology(string name, Func<int, IReadOnlyList<string>, IReadOnlyList<string>> targets)
	{
		Name = name;
		_targets = targets;
	}

	public string Name { get; }

	/// <summary>Every product links to any other at random: the default.</summary>
	public static LinkTopology Mesh { get; } = new("mesh", (index, all) => all.Where((_, i) => i != index).ToArray());

	/// <summary>No links between products.</summary>
	public static LinkTopology Islands { get; } = new("islands", (_, _) => []);

	/// <summary>Each product links to the next one only, so the links form a line.</summary>
	public static LinkTopology Chain { get; } = new("chain", (index, all) => index + 1 < all.Count ? [all[index + 1]] : []);

	/// <summary>Every product links to one hub, which links to nobody. The hub is the first product unless named.</summary>
	public static LinkTopology HubAndSpoke(string? hub = null) =>
		new("hub-and-spoke", (index, all) =>
		{
			var hubIndex = hub is null ? 0 : all.ToList().IndexOf(hub);
			if (hubIndex < 0)
				throw new InvalidOperationException($"The hub '{hub}' is not a product of the world.");
			return index == hubIndex ? [] : [all[hubIndex]];
		});

	/// <summary>Products are dealt into <paramref name="clusters"/> families, and link only inside their family.</summary>
	public static LinkTopology Clusters(int clusters)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(clusters, 1);
		return new(
			$"clusters-{clusters.ToString(CultureInfo.InvariantCulture)}",
			(index, all) => all.Where((_, i) => i != index && i % clusters == index % clusters).ToArray()
		);
	}

	internal IReadOnlyList<string> TargetsOf(int index, IReadOnlyList<string> products) => _targets(index, products);
}

/// <summary>How the pages of a product sit in its table of contents.</summary>
public sealed class NavigationShape
{
	private readonly Func<int, string> _directory;
	private readonly Func<int, bool> _hidden;
	private readonly Func<int, bool> _redirected;

	private NavigationShape(string name, Func<int, string> directory, Func<int, bool> hidden, Func<int, bool> redirected, int? pages = null)
	{
		Name = name;
		_directory = directory;
		_hidden = hidden;
		_redirected = redirected;
		Pages = pages;
	}

	public string Name { get; }

	/// <summary>The number of generated pages per product this shape asks for, or none to take the world's size.</summary>
	public int? Pages { get; }

	/// <summary>How many levels of folders the shape nests, for <see cref="Deep"/>.</summary>
	public int? Levels { get; private init; }

	/// <summary>Every page at the top level: the default.</summary>
	public static NavigationShape Flat { get; } = new("flat", _ => string.Empty, _ => false, _ => false);

	/// <summary>Many pages at the top level.</summary>
	public static NavigationShape Wide(int pages) => new("wide", _ => string.Empty, _ => false, _ => false, pages);

	/// <summary>The pages are dealt into <paramref name="folders"/> folders and the top level, in turn.</summary>
	public static NavigationShape Foldered(int folders)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(folders, 1);
		return new("foldered", page => (page - 1) % (folders + 1) is var d and > 0 ? $"group-{d}" : string.Empty, _ => false, _ => false);
	}

	/// <summary>
	/// Folders nested <paramref name="levels"/> deep: the pages are dealt into the top level and the folders
	/// <c>level-1</c>, <c>level-1/level-2</c> and so on, in turn.
	/// </summary>
	public static NavigationShape Deep(int levels)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
		return new(
			"deep",
			page => string.Join(
				'/',
				Enumerable.Range(1, (page - 1) % (levels + 1)).Select(l => $"level-{l.ToString(CultureInfo.InvariantCulture)}")
			),
			_ => false,
			_ => false
		)
		{ Levels = levels };
	}

	/// <summary>
	/// A tree of folders up to <paramref name="levels"/> deep that branches three ways at each level, with named folders: pages are
	/// dealt over the levels in turn, and over the branches as the pages go on, so a product with many pages has many folders.
	/// </summary>
	public static NavigationShape Nested(int levels)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
		return new(
			"nested",
			page =>
			{
				var depth = (page - 1) % (levels + 1);
				var branch = (page - 1) / (levels + 1);
				var segments = new List<string>();
				for (var level = 0; level < depth; level++)
				{
					segments.Add(WorldGenerator.Words[((level * 3) + (branch % 3)) % WorldGenerator.Words.Length] + "-guides");
					branch /= 3;
				}
				return string.Join('/', segments);
			},
			_ => false,
			_ => false
		);
	}

	/// <summary>Three folders, some top-level pages hidden from the navigation and some pages redirected from a moved path.</summary>
	public static NavigationShape Realistic { get; } = new(
		"realistic",
		page => (page - 1) % 4 is var d and > 0 ? $"group-{d}" : string.Empty,
		page => page > 1 && (page - 1) % 4 == 0 && page % 3 == 2,
		page => page % 9 == 0
	);

	/// <summary>The path of generated page <paramref name="page"/> (1-based): <c>page-01.md</c> below its folders.</summary>
	internal string PathOf(int page)
	{
		var directory = _directory(page);
		var file = $"page-{page.ToString("00", CultureInfo.InvariantCulture)}.md";
		return directory.Length == 0 ? file : $"{directory}/{file}";
	}

	internal bool IsHidden(int page) => _hidden(page);

	internal bool IsRedirected(int page) => _redirected(page);
}

/// <summary>A mistake a world can be asked to hold, to see a build report it: the world says where it put each one.</summary>
[Flags]
public enum Fault
{
	None = 0,

	/// <summary>The index page of the first product links to a page of the second that does not exist.</summary>
	DanglingCrossLink = 1,

	/// <summary>The index page of the first product links to a heading of a page of the second that does not exist.</summary>
	MissingAnchor = 2,

	/// <summary>The first product redirects a moved page to a page that does not exist.</summary>
	BadRedirect = 4
}

/// <summary>One mistake of a world: the product and page it is in, and the text a build names when it reports it.</summary>
public sealed record FakeFault(Fault Kind, string Repository, string Page, string Detail);

/// <summary>Puts the mistakes a caller asked for into a finished world, after it has been checked: the checks would refuse them.</summary>
internal sealed class FaultInjector(FakeSiteContent content, IReadOnlyList<string> products)
{
	public IReadOnlyList<FakeFault> Inject(Fault faults)
	{
		var injected = new List<FakeFault>();
		if (faults == Fault.None)
			return injected;
		if (products.Count < 2)
			throw new InvalidOperationException("A world with faults needs at least two products.");
		var (first, second) = (products[0], products[1]);
		if (faults.HasFlag(Fault.DanglingCrossLink))
			injected.Add(Link(Fault.DanglingCrossLink, first, second, "no-such-page.md"));
		if (faults.HasFlag(Fault.MissingAnchor))
			injected.Add(Link(Fault.MissingAnchor, first, second, "page-01.md#no-such-heading", "no-such-heading"));
		if (faults.HasFlag(Fault.BadRedirect))
		{
			var existing = content.FilesOf(first).TryGetValue("redirects.yml", out var yaml)
				? yaml.Replace("redirects:\n", string.Empty, StringComparison.Ordinal)
				: string.Empty;
			_ = content.File(first, "redirects.yml", $"redirects:\n{existing}  'moved.md': 'nowhere.md'\n");
			injected.Add(new FakeFault(Fault.BadRedirect, first, "redirects.yml", "nowhere.md"));
		}
		return injected;
	}

	private FakeFault Link(Fault kind, string from, string to, string target, string? detail = null)
	{
		_ = content.File(from, "index.md", $"{content.FilesOf(from)["index.md"]}\nSee [broken]({to}://{target}).\n");
		return new FakeFault(kind, from, "index.md", detail ?? target);
	}
}
