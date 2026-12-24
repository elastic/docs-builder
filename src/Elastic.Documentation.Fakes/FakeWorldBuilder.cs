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
	private LinkTopology _links = LinkTopology.Mesh;
	private NavigationShape _navigation = NavigationShape.Flat;
	private bool _versioned;
	private bool _navigationPreview;
	private SyntaxMode _syntax;
	private bool _api;
	private bool _randomVersions;
	private bool _layouts;
	private Fault _faults = Fault.None;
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
	public FakeWorldBuilder WithoutCrossLinks() => Links(LinkTopology.Islands);

	/// <summary>Chooses which products link to which, for example <c>LinkTopology.HubAndSpoke()</c> or <c>LinkTopology.Chain</c>. The default is a mesh.</summary>
	public FakeWorldBuilder Links(LinkTopology topology)
	{
		_links = topology;
		return this;
	}

	/// <summary>Chooses how pages sit in the table of contents, for example <c>NavigationShape.Deep(3)</c> or <c>NavigationShape.Realistic</c>. The default is flat.</summary>
	public FakeWorldBuilder Navigation(NavigationShape shape)
	{
		_navigation = shape;
		return this;
	}

	/// <summary>Turns the <c>navigation-preview</c> feature flag on in the assembler configuration: the site is built with the new navigation and its design system.</summary>
	public FakeWorldBuilder NavigationPreview()
	{
		_navigationPreview = true;
		return this;
	}

	/// <summary>Adds pages with their own layouts and redirects: hub pages for a third of the products, a not-found page, and redirects that move anchors.</summary>
	public FakeWorldBuilder Layouts()
	{
		_layouts = true;
		return this;
	}

	/// <summary>Chooses where each versioning system is now, and which one each product follows, from the seed, so some <c>applies_to</c> badges say released and some planned.</summary>
	public FakeWorldBuilder RandomVersions()
	{
		_randomVersions = true;
		return this;
	}

	/// <summary>Adds OpenAPI documents to the world: the narrative docset declares them and the assembled site gets an API explorer. A bigger world has more and bigger APIs.</summary>
	public FakeWorldBuilder Api()
	{
		_api = true;
		return this;
	}

	/// <summary>Puts pieces of the syntax guide on the generated pages: admonitions, tabs, code with callouts, tables, math, diagrams and more. <see cref="SyntaxMode.All"/> adds a page for each piece.</summary>
	public FakeWorldBuilder Syntax(SyntaxMode mode)
	{
		_syntax = mode;
		return this;
	}

	/// <summary>Gives the generated pages <c>applies_to</c> that changes from page to page: lifecycles and versions of the stack, and serverless on some.</summary>
	public FakeWorldBuilder Versioned()
	{
		_versioned = true;
		return this;
	}

	/// <summary>
	/// Puts the faults into the world after it is checked, so a build reports them: <see cref="FakeWorld.Faults"/> says where each is.
	/// The faults go into the first two products. A build can stop at the first kind of mistake it checks, a bad redirect before the pages, so one fault in a world shows each one.
	/// </summary>
	public FakeWorldBuilder Broken(Fault faults)
	{
		_faults |= faults;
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
		var options = new WorldOptions(
			_links,
			_navigation,
			_versioned,
			_faults,
			_navigationPreview,
			_syntax,
			_api ? FakeOpenApi.For(_seed, _size, [.. specs.Select(x => x.Id)]) : [],
			_layouts
		);
		var plan = new WorldGenerator(_seed, _shape, options).Generate(specs, _loosePages);
		var versions = _randomVersions ? FakeVersions.For(_seed) : null;
		plan.Content.Versions = versions;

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
						VersioningSystem = versions?.GetVersioningSystem(FakeVersions.SystemOf(_seed, p.Id)) ?? VersioningSystem.None,
						Features = new ProductFeatures()
					}
				).ToFrozenDictionary(p => p.Id, StringComparer.Ordinal)
			},
			Content = plan.Content,
			CrossLinks = plan.CrossLinks,
			Faults = plan.Faults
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
