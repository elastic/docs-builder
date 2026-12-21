// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// Describes a fake world and builds it:
/// <c>FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(7).Product("elasticsearch", p => p.Pages(6).Redirect("old.md", "page-01.md")).Build()</c>.
/// Products and pages the caller names are kept; the size adds generated products and pages up to its shape.
/// </summary>
public sealed class FakeWorldBuilder
{
	private readonly List<ProductSpec> _specs = [];
	private readonly List<(string Repository, string Path, string Markdown)> _loosePages = [];
	private int _seed = 1;
	private bool _crossLinks = true;
	private WorldShape _shape = WorldShape.For(WorldSize.Medium);
	private WorldSize _size = WorldSize.Medium;

	public static FakeWorldBuilder Create() => new();

	public FakeWorldBuilder Seed(int seed)
	{
		_seed = seed;
		return this;
	}

	public FakeWorldBuilder Size(WorldSize size)
	{
		_size = size;
		_shape = WorldShape.For(size);
		return this;
	}

	/// <summary>Leaves out the links between repositories, for a build that cannot resolve them, such as a codex.</summary>
	public FakeWorldBuilder WithoutCrossLinks()
	{
		_crossLinks = false;
		return this;
	}

	/// <summary>Declares a product; its repository has the same name.</summary>
	public FakeWorldBuilder Product(string id, string? display = null)
	{
		SpecOf(id).Display = display ?? id;
		return this;
	}

	/// <summary>Declares a product and describes its pages, folders, redirects and links.</summary>
	public FakeWorldBuilder Product(string id, Action<FakeProductBuilder> configure)
	{
		configure(new FakeProductBuilder(SpecOf(id)));
		return this;
	}

	/// <summary>Adds a page below the docs folder of the repository of <paramref name="repository"/>: a product the world holds, or the narrative repository.</summary>
	public FakeWorldBuilder Page(string repository, string path, string markdown)
	{
		_loosePages.Add((repository, path, markdown));
		return this;
	}

	public FakeWorld Build()
	{
		var specs = SpecsOf();
		var shape = _crossLinks ? _shape : _shape with { CrossLinksPerPage = 0 };
		var plan = new WorldGenerator(_seed, shape).Generate(specs, _loosePages);

		return new FakeWorld
		{
			Seed = _seed,
			Size = _size,
			Products = new ProductCatalog
			{
				Products = specs.Select(
					p => new Product
					{
						Id = p.Id,
						DisplayName = p.Display,
						Repository = p.Id,
						VersioningSystem = VersioningSystem.None,
						Features = new ProductFeatures()
					}
				).ToFrozenDictionary(p => p.Id, StringComparer.Ordinal)
			},
			Content = plan.Content,
			CrossLinks = plan.CrossLinks
		};
	}

	private ProductSpec SpecOf(string id)
	{
		var spec = _specs.Find(s => s.Id == id);
		if (spec is not null)
			return spec;
		spec = new ProductSpec(id);
		_specs.Add(spec);
		return spec;
	}

	private List<ProductSpec> SpecsOf()
	{
		var specs = _specs.ToList();
		var known = specs.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
		_ = known.Add(NarrativeRepository.RepositoryName);
		for (var i = 0; specs.Count < _shape.Products; i++)
		{
			var id = $"{WorldGenerator.Words[i % WorldGenerator.Words.Length]}-{i:000}";
			if (known.Add(id))
				specs.Add(new ProductSpec(id) { Display = FakeText.ProductName(i) });
		}
		return specs;
	}
}
