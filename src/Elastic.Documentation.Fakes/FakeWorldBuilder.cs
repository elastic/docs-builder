// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// Describes a fake world and builds it: <c>FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(7).Product("elasticsearch").Page("elasticsearch", "extra.md", "# Extra").Build()</c>.
/// Products and pages the caller names are kept; the size adds generated products and pages up to its shape.
/// </summary>
public sealed class FakeWorldBuilder
{
	private readonly List<(string Id, string Display)> _products = [];
	private readonly List<(string Repository, string Path, string Markdown)> _pages = [];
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
		_products.Add((id, display ?? id));
		return this;
	}

	/// <summary>Adds a page below the docs folder of the repository of <paramref name="repository"/>, a product the world holds.</summary>
	public FakeWorldBuilder Page(string repository, string path, string markdown)
	{
		_pages.Add((repository, path, markdown));
		return this;
	}

	public FakeWorld Build()
	{
		var products = ProductsOf();
		var plan = new WorldGenerator(_seed, _crossLinks ? _shape : _shape with { CrossLinksPerPage = 0 }).Generate(
			products.Select(p => p.Id).ToArray()
		);
		var content = plan.Content;
		foreach (var (repository, path, markdown) in _pages)
			_ = content.File(repository, path, markdown);
		foreach (var repository in _pages.Select(p => p.Repository).Distinct())
			_ = content.File(repository, "docset.yml", WorldGenerator.Docset(repository, content.FilesOf(repository).Keys));

		return new FakeWorld
		{
			Seed = _seed,
			Size = _size,
			Products = new ProductCatalog
			{
				Products = products.Select(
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
			Content = content,
			CrossLinks = plan.CrossLinks
		};
	}

	private List<(string Id, string Display)> ProductsOf()
	{
		var products = _products.ToList();
		var known = products.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
		_ = known.Add(NarrativeRepository.RepositoryName);
		for (var i = 0; products.Count < _shape.Products; i++)
		{
			var id = $"{WorldGenerator.Words[i % WorldGenerator.Words.Length]}-{i:000}";
			if (known.Add(id))
				products.Add((id, $"Product {id}"));
		}
		return products;
	}
}
