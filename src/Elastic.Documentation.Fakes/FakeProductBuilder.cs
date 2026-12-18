// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Fakes;

/// <summary>What a caller asked for one product: the world fills in the rest. Built through <see cref="FakeProductBuilder"/>.</summary>
internal sealed class ProductSpec(string id)
{
	public string Id { get; } = id;
	public string Display { get; set; } = id;
	public int? PageCount { get; set; }
	public string? AppliesTo { get; set; }
	public Dictionary<string, string> Pages { get; } = [];
	public Dictionary<string, int> GeneratedFolders { get; } = [];
	public HashSet<string> Hidden { get; } = [];
	public Dictionary<string, string> Redirects { get; } = [];
	public List<(string Product, string Page, string Anchor)> Links { get; } = [];
}

/// <summary>
/// Describes one product of a <see cref="FakeWorldBuilder"/>. Everything is checked when the world is built: a hidden page, a redirect or
/// a link that points at nothing makes <see cref="FakeWorldBuilder.Build"/> throw, so a world that builds is one that resolves.
/// </summary>
public sealed class FakeProductBuilder
{
	private readonly ProductSpec _spec;

	internal FakeProductBuilder(ProductSpec spec) => _spec = spec;

	public FakeProductBuilder Display(string display)
	{
		_spec.Display = display;
		return this;
	}

	/// <summary>The number of generated pages, <c>page-01.md</c> and on, besides the index. At least one.</summary>
	public FakeProductBuilder Pages(int count)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
		_spec.PageCount = count;
		return this;
	}

	/// <summary>Adds a page below the docs folder. A path with one slash, <c>query-dsl/terms.md</c>, puts the page in a folder of the table of contents.</summary>
	public FakeProductBuilder Page(string path, string markdown)
	{
		_spec.Pages[path] = markdown;
		return this;
	}

	/// <summary>Adds a folder of generated pages, <c>page-01.md</c> and on, with an index.</summary>
	public FakeProductBuilder Folder(string name, int pages)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(pages, 0);
		_spec.GeneratedFolders[name] = pages;
		return this;
	}

	/// <summary>Keeps a page out of the navigation: it is still built.</summary>
	public FakeProductBuilder Hidden(string path)
	{
		_ = _spec.Hidden.Add(path);
		return this;
	}

	/// <summary>Redirects <paramref name="from"/> to a page of this product.</summary>
	public FakeProductBuilder Redirect(string from, string to)
	{
		_spec.Redirects[from] = to;
		return this;
	}

	/// <summary>Puts this <c>applies_to</c> in the front matter of every generated page, for example <c>stack: ga 9.0</c>.</summary>
	public FakeProductBuilder AppliesTo(string appliesTo)
	{
		_spec.AppliesTo = appliesTo;
		return this;
	}

	/// <summary>Links the index page to a heading of a page of another product.</summary>
	public FakeProductBuilder LinksTo(string product, string page, string anchor)
	{
		_spec.Links.Add((product, page, anchor));
		return this;
	}
}
