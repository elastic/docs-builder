// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Fakes;
using Microsoft.Extensions.Logging;
using Nullean.Argh;
using Nullean.Argh.Documentation;

namespace Documentation.Fake;

internal sealed class FakeCommands(ILoggerFactory logFactory)
{
	private readonly ILogger _logger = logFactory.CreateLogger<FakeCommands>();

	/// <summary>Serve every fake site, with a landing page that rebuilds them with other options.</summary>
	/// <remarks>
	/// The landing page is at the port, and each site is on the ports after it: the assembler, the codex, the isolated site and the
	/// release notes CDN. The world comes from the options: the same size, seed and shapes always give the same sites. The builds
	/// are the real ones, against a fake link index, a fake git and a fake GitHub, so nothing is read from the network or a clone.
	/// </remarks>
	/// <param name="small">A small world: 3 products of 4 pages each.</param>
	/// <param name="large">A large world: 40 products of 40 pages each.</param>
	/// <param name="extraLarge">An extra-large world: 150 products of 120 pages each. The default is medium: 10 products of 12 pages each.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="syntax">Pieces of the syntax guide on the generated pages: none, some or all, which adds a page for each piece.</param>
	/// <param name="links">Which products link to which.</param>
	/// <param name="navigation">How pages sit in the table of contents.</param>
	/// <param name="versioned">Give pages an <c>applies_to</c> that changes from page to page.</param>
	/// <param name="broken">Put one mistake into the assembled world, to see it reported.</param>
	/// <param name="navigationPreview">Build the assembled site with the <c>NAVIGATION_PREVIEW</c> feature flag on.</param>
	/// <param name="noRandomVersions">Build every versioning system at 9.0.0, and give products no versioning system, instead of versions from the seed.</param>
	/// <param name="noLayouts">Leave out the hub pages, the not-found page and the redirects that move anchors.</param>
	/// <param name="noApi">Leave out the generated OpenAPI documents and the API explorer of the assembled site.</param>
	/// <param name="output">Also write every site, and a manifest of them, to this folder.</param>
	/// <param name="port">Port of the landing page. Default: 4000.</param>
	[CommandIntent(Intent.Idempotent)]
	[MutationScope(MutationScope.Directory)]
	[DefaultCommand]
	[CommandName("all")]
	[NoOptionsInjection]
	public async Task<int> All(
		bool small = false,
		bool large = false,
		bool extraLarge = false,
		int seed = 1,
		SyntaxMode syntax = SyntaxMode.Some,
		LinksChoice links = LinksChoice.Mesh,
		NavigationChoice navigation = NavigationChoice.Nested,
		bool versioned = false,
		BrokenChoice broken = BrokenChoice.None,
		bool navigationPreview = false,
		bool noApi = false,
		bool noLayouts = false,
		bool noRandomVersions = false,
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		int port = 4000,
		CancellationToken ct = default
	)
	{
		var options = new FakeOptions(
			FakeOptions.SizeOf(small, large, extraLarge),
			seed,
			links,
			navigation,
			versioned,
			broken,
			navigationPreview,
			syntax,
			!noApi,
			!noRandomVersions,
			!noLayouts
		);
		using var session = new FakeSession(port);
		await session.RebuildAsync(options, ct);
		if (output is not null)
			_ = WriteAll(options, [.. FakeSites.Kinds.Select(kind => session.SiteOf(kind)).OfType<FakeSite>()], output.FullName);
		await new LandingHost(session).RunAsync(_logger, ct);
		return 0;
	}

	/// <summary>Build a fake assembled site in memory and serve it, or write it to a folder.</summary>
	/// <remarks>
	/// Every product owns a repository, every cross link resolves and the same options always give the same site. The build runs
	/// the real clone step against a fake link index and a fake git, so nothing is read from the network, the registries or a clone.
	/// </remarks>
	/// <param name="small">A small world: 3 products of 4 pages each.</param>
	/// <param name="large">A large world: 40 products of 40 pages each.</param>
	/// <param name="extraLarge">An extra-large world: 150 products of 120 pages each. The default is medium: 10 products of 12 pages each.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="syntax">Pieces of the syntax guide on the generated pages: none, some or all, which adds a page for each piece.</param>
	/// <param name="links">Which products link to which.</param>
	/// <param name="navigation">How pages sit in the table of contents.</param>
	/// <param name="versioned">Give pages an <c>applies_to</c> that changes from page to page.</param>
	/// <param name="broken">Put one mistake into the world, to see it reported.</param>
	/// <param name="navigationPreview">Build the site with the <c>NAVIGATION_PREVIEW</c> feature flag on.</param>
	/// <param name="noRandomVersions">Build every versioning system at 9.0.0, and give products no versioning system, instead of versions from the seed.</param>
	/// <param name="noLayouts">Leave out the hub pages, the not-found page and the redirects that move anchors.</param>
	/// <param name="noApi">Leave out the generated OpenAPI documents and the API explorer.</param>
	/// <param name="output">Also write the site to this folder.</param>
	/// <param name="inMemory">Keep the pages in memory. This is the default, except for an extra-large world.</param>
	/// <param name="scratchFs">Write the pages to a temporary folder that is deleted at the end. Always on for an extra-large world.</param>
	/// <param name="serve">Serve the site at <c>http://localhost:4000</c> until stopped.</param>
	/// <param name="port">Port to serve on. Default: 4000.</param>
	[CommandIntent(Intent.Idempotent)]
	[MutationScope(MutationScope.Directory)]
	[CommandName("assembler")]
	[NoOptionsInjection]
	public async Task<int> Assembler(
		bool small = false,
		bool large = false,
		bool extraLarge = false,
		int seed = 1,
		SyntaxMode syntax = SyntaxMode.Some,
		LinksChoice links = LinksChoice.Mesh,
		NavigationChoice navigation = NavigationChoice.Nested,
		bool versioned = false,
		BrokenChoice broken = BrokenChoice.None,
		bool navigationPreview = false,
		bool noApi = false,
		bool noLayouts = false,
		bool noRandomVersions = false,
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool inMemory = false,
		bool scratchFs = false,
		bool serve = false,
		int port = 4000,
		CancellationToken ct = default
	)
	{
		if (inMemory && scratchFs)
		{
			_logger.LogError("--in-memory and --scratch-fs choose different stores: pass one of them.");
			return 1;
		}
		if (inMemory && extraLarge)
		{
			_logger.LogError("An extra-large world is too big to keep in memory: drop --in-memory, its pages go to a scratch folder.");
			return 1;
		}
		return await RunAsync(
			"assembler",
			new FakeOptions(
				FakeOptions.SizeOf(small, large, extraLarge),
				seed,
				links,
				navigation,
				versioned,
				broken,
				navigationPreview,
				syntax,
				!noApi,
				!noRandomVersions,
				!noLayouts
			),
			output,
			serve,
			port,
			scratchFs,
			ct
		);
	}

	/// <summary>Build a fake codex in memory and serve it, or write it to a folder.</summary>
	/// <remarks>
	/// The repositories of a generated world, with no links between them, are spread over two groups and built with the real codex
	/// build. The same options always give the same codex. Nothing is cloned and nothing is read from the network.
	/// </remarks>
	/// <param name="small">A small world: 3 repositories of 4 pages each.</param>
	/// <param name="large">A large world: 40 repositories of 40 pages each.</param>
	/// <param name="extraLarge">An extra-large world: 150 repositories of 120 pages each. The default is medium: 10 repositories of 12 pages each.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="syntax">Pieces of the syntax guide on the generated pages: none, some or all, which adds a page for each piece.</param>
	/// <param name="navigation">How pages sit in the table of contents.</param>
	/// <param name="versioned">Give pages an <c>applies_to</c> that changes from page to page.</param>
	/// <param name="navigationPreview">Build the codex with the <c>NAVIGATION_PREVIEW</c> feature flag on.</param>
	/// <param name="output">Also write the codex to this folder.</param>
	/// <param name="serve">Serve the codex at <c>http://localhost:4000</c> until stopped.</param>
	/// <param name="port">Port to serve on. Default: 4000.</param>
	[CommandIntent(Intent.Idempotent)]
	[MutationScope(MutationScope.Directory)]
	[CommandName("codex")]
	[NoOptionsInjection]
	public async Task<int> Codex(
		bool small = false,
		bool large = false,
		bool extraLarge = false,
		int seed = 1,
		SyntaxMode syntax = SyntaxMode.Some,
		NavigationChoice navigation = NavigationChoice.Nested,
		bool versioned = false,
		bool navigationPreview = false,
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool serve = false,
		int port = 4000,
		CancellationToken ct = default
	) =>
		await RunAsync(
			"codex",
			new FakeOptions(
				FakeOptions.SizeOf(small, large, extraLarge),
				seed,
				LinksChoice.Islands,
				navigation,
				versioned,
				BrokenChoice.None,
				NavigationPreview: navigationPreview,
				Syntax: syntax
			),
			output,
			serve,
			port,
			false,
			ct
		);

	/// <summary>Build one fake documentation set in memory and serve it, or write it to a folder.</summary>
	/// <remarks>
	/// One repository of a generated world is built as a single documentation set with the real isolated build, the one behind
	/// <c>docs-builder</c> with no command. The same options always give the same pages.
	/// </remarks>
	/// <param name="small">A small world: 4 pages in the documentation set.</param>
	/// <param name="large">A large world: 40 pages in the documentation set.</param>
	/// <param name="extraLarge">An extra-large world: 120 pages in the documentation set. The default is medium: 12 pages.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="syntax">Pieces of the syntax guide on the generated pages: none, some or all, which adds a page for each piece.</param>
	/// <param name="navigation">How pages sit in the table of contents.</param>
	/// <param name="versioned">Give pages an <c>applies_to</c> that changes from page to page.</param>
	/// <param name="navigationPreview">Build the site with the <c>NAVIGATION_PREVIEW</c> feature flag on.</param>
	/// <param name="output">Also write the site to this folder.</param>
	/// <param name="serve">Serve the site at <c>http://localhost:4000</c> until stopped.</param>
	/// <param name="port">Port to serve on. Default: 4000.</param>
	[CommandIntent(Intent.Idempotent)]
	[MutationScope(MutationScope.Directory)]
	[CommandName("isolated")]
	[NoOptionsInjection]
	public async Task<int> Isolated(
		bool small = false,
		bool large = false,
		bool extraLarge = false,
		int seed = 1,
		SyntaxMode syntax = SyntaxMode.Some,
		NavigationChoice navigation = NavigationChoice.Nested,
		bool versioned = false,
		bool navigationPreview = false,
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool serve = false,
		int port = 4000,
		CancellationToken ct = default
	) =>
		await RunAsync(
			"isolated",
			new FakeOptions(
				FakeOptions.SizeOf(small, large, extraLarge),
				seed,
				LinksChoice.Islands,
				navigation,
				versioned,
				BrokenChoice.None,
				NavigationPreview: navigationPreview,
				Syntax: syntax
			),
			output,
			serve,
			port,
			false,
			ct
		);

	/// <summary>Serve a fake release notes CDN for a generated world, and optionally write it to disk.</summary>
	/// <remarks>
	/// Every product of the world has releases, <c>9.1.0</c> and on, each with a few entries, published as the CDN does:
	/// <c>/bundle/{product}/registry.json</c> and <c>/bundle/{product}/{version}.yaml</c>. Point a build at it with
	/// <c>DOCS_BUILDER_CHANGELOG_CDN=http://localhost:4200</c>.
	/// </remarks>
	/// <param name="small">A small world: 3 products.</param>
	/// <param name="large">A large world: 40 products.</param>
	/// <param name="extraLarge">An extra-large world: 150 products. The default is medium: 10 products.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="products">Comma-separated products to publish besides the generated ones, such as <c>elasticsearch,kibana</c>. Use ids from <c>products.yml</c> for a build that checks them.</param>
	/// <param name="releases">Releases per product. Default: 2.</param>
	/// <param name="entries">Entries per release. Default: 3.</param>
	/// <param name="output">Also write the CDN files to this folder.</param>
	/// <param name="serve">Serve the CDN at <c>http://localhost:4200</c> until stopped.</param>
	/// <param name="port">Port to serve on. Default: 4200.</param>
	[CommandIntent(Intent.Idempotent)]
	[MutationScope(MutationScope.Directory)]
	[CommandName("changelog")]
	[NoOptionsInjection]
	public async Task<int> Changelog(
		bool small = false,
		bool large = false,
		bool extraLarge = false,
		int seed = 1,
		string? products = null,
		int releases = 2,
		int entries = 3,
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool serve = false,
		int port = 4200,
		CancellationToken ct = default
	)
	{
		var builder = FakeWorldBuilder.Create().Size(FakeOptions.SizeOf(small, large, extraLarge)).Seed(seed).WithoutCrossLinks();
		foreach (var product in (products ?? string.Empty).Split(
			',',
			StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
		))
			_ = builder.Product(product);
		var registry = FakeChangelogRegistry.For(builder.Build(), releases, entries);
		_logger.LogInformation(
			"Built a fake release notes CDN: {Products} products, {Releases} releases of {Entries} entries each, {Files} files",
			registry.Products.Count,
			registry.Releases,
			registry.EntriesPerRelease,
			registry.Files.Count
		);
		var site = FakeSites.FromRegistry(registry);
		if (output is not null)
			WriteTo(site, output.FullName);
		if (!serve)
			return 0;

		_logger.LogInformation(
			"Serving on http://localhost:{Port}. Build with DOCS_BUILDER_CHANGELOG_CDN=http://localhost:{Port}",
			port,
			port
		);
		await new MemorySiteHost(port, () => site).RunAsync(ct);
		return 0;
	}

	/// <summary>Build every fake site and write them, with a manifest, to a folder.</summary>
	/// <remarks>
	/// The assembler, the codex, the isolated site and the release notes CDN go to <c>{output}/{kind}</c>, and <c>manifest.json</c> says
	/// what each holds. The same options always write the same files, so a CI job can keep the folder or diff it against another build.
	/// The exit code is 1 when a build reported an error.
	/// </remarks>
	/// <param name="small">A small world: 3 products of 4 pages each.</param>
	/// <param name="large">A large world: 40 products of 40 pages each.</param>
	/// <param name="extraLarge">An extra-large world: 150 products of 120 pages each. The default is medium: 10 products of 12 pages each.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="syntax">Pieces of the syntax guide on the generated pages: none, some or all, which adds a page for each piece.</param>
	/// <param name="links">Which products link to which.</param>
	/// <param name="navigation">How pages sit in the table of contents.</param>
	/// <param name="versioned">Give pages an <c>applies_to</c> that changes from page to page.</param>
	/// <param name="navigationPreview">Build the assembled site with the <c>NAVIGATION_PREVIEW</c> feature flag on.</param>
	/// <param name="noApi">Leave out the generated OpenAPI documents and the API explorer of the assembled site.</param>
	/// <param name="noLayouts">Leave out the hub pages, the not-found page and the redirects that move anchors.</param>
	/// <param name="noRandomVersions">Build every versioning system at 9.0.0 instead of versions from the seed.</param>
	/// <param name="output">The folder to write to, required. It is emptied first.</param>
	[CommandIntent(Intent.Idempotent)]
	[MutationScope(MutationScope.Directory)]
	[CommandName("snapshot")]
	[NoOptionsInjection]
	public async Task<int> Snapshot(
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool small = false,
		bool large = false,
		bool extraLarge = false,
		int seed = 1,
		SyntaxMode syntax = SyntaxMode.Some,
		LinksChoice links = LinksChoice.Mesh,
		NavigationChoice navigation = NavigationChoice.Nested,
		bool versioned = false,
		bool navigationPreview = false,
		bool noApi = false,
		bool noLayouts = false,
		bool noRandomVersions = false,
		CancellationToken ct = default
	)
	{
		if (output is null)
		{
			_logger.LogError("Say where to write the sites with --output <folder>.");
			return 2;
		}
		var options = new FakeOptions(
			FakeOptions.SizeOf(small, large, extraLarge),
			seed,
			links,
			navigation,
			versioned,
			BrokenChoice.None,
			navigationPreview,
			syntax,
			!noApi,
			!noRandomVersions,
			!noLayouts
		);
		var sites = new List<FakeSite>();
		try
		{
			foreach (var kind in FakeSites.Kinds)
				sites.Add(await FakeSites.BuildAsync(kind, options, FakeSites.StoreFor(options, false), ct));
			return Report(WriteAll(options, sites, output.FullName));
		}
		finally
		{
			foreach (var site in sites)
				site.Dispose();
		}
	}

	private int Report(SnapshotManifest manifest)
	{
		foreach (var error in manifest.Sites.SelectMany(s => s.Errors.Select(e => $"{s.Kind}: {e}")))
			_logger.LogError("{Message}", error);
		return manifest.Sites.Any(s => s.Errors.Count > 0) ? 1 : 0;
	}

	private SnapshotManifest WriteAll(FakeOptions options, IReadOnlyList<FakeSite> sites, string target)
	{
		var manifest = SiteSnapshot.Write(new FileSystem(), target, options, sites);
		_logger.LogInformation("Wrote {Sites} sites and {Manifest} to {Target}", sites.Count, SiteSnapshot.ManifestFile, target);
		return manifest;
	}

	private async Task<int> RunAsync(
		string kind,
		FakeOptions options,
		DirectoryInfo? output,
		bool serve,
		int port,
		bool scratchFs,
		Cancel ct
	)
	{
		var world = FakeSites.WorldOf(kind, options);
		using var site = await FakeSites.BuildAsync(kind, options, FakeSites.StoreFor(options, scratchFs), ct);
		_logger.LogInformation(
			"Built a {Size} fake {Kind} (seed {Seed}): {Products} products, {Pages} pages, {Links} cross links, {Files} files",
			world.Size,
			kind,
			world.Seed,
			world.Products.Products.Count,
			world.PageCount,
			world.CrossLinks.Count,
			site.Files.Count
		);
		foreach (var error in site.Errors)
			_logger.LogError("{Message}", error);
		if (output is not null)
			WriteTo(site, output.FullName);
		if (site.Errors.Count > 0)
			return 1;
		if (!serve)
			return 0;

		_logger.LogInformation("Serving on http://localhost:{Port}{Start}", port, site.StartPath);
		await new MemorySiteHost(port, () => site).RunAsync(ct);
		return 0;
	}

	private void WriteTo(FakeSite site, string target)
	{
		IFileSystem disk = new FileSystem();
		if (disk.Directory.Exists(target))
			disk.Directory.Delete(target, true);
		SiteSnapshot.WriteSite(disk, target, site);
		_logger.LogInformation("Wrote the site to {Target}", target);
	}
}
