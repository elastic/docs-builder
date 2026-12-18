// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Documentation.Builder.Http;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Microsoft.Extensions.Logging;
using Nullean.Argh;
using Nullean.Argh.Documentation;

namespace Documentation.Builder.Commands;

internal sealed class FakeCommands(ILoggerFactory logFactory)
{
	private readonly ILogger _logger = logFactory.CreateLogger<FakeCommands>();

	/// <summary>Build a fake assembled site in memory and write it to disk, optionally serving it.</summary>
	/// <remarks>
	/// The world is generated from the size and the seed: every product owns a repository, every cross link resolves and the
	/// same seed always gives the same site. The build runs the real clone step against a fake link index and a fake git, so nothing is read from the network, the registries or a clone.
	/// </remarks>
	/// <param name="small">A small world: 3 products of 4 pages each.</param>
	/// <param name="large">A large world: 40 products of 40 pages each.</param>
	/// <param name="extraLarge">An extra-large world: 150 products of 120 pages each. The default is medium: 10 products of 12 pages each.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="output">Folder to write the site to. Defaults to <c>.artifacts/fake/assembler</c> below the working directory.</param>
	/// <param name="serve">Serve the written site at <c>http://localhost:4000</c> until stopped.</param>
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
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool serve = false,
		int port = 4000,
		CancellationToken ct = default
	)
	{
		var size = SizeOf(small, large, extraLarge);
		var world = FakeWorldBuilder.Create().Size(size).Seed(seed).Build();
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);

		var target = output?.FullName ?? Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "fake", "assembler");
		WriteTo(site.FileSystem, site.OutputRoot, site.Files, target);
		Summarize(world, site.Files.Length, site.Diagnostics, target);
		if (site.Diagnostics.Any(d => d.Severity == Severity.Error))
			return 1;
		return serve ? await ServeAsync(target, port, ct) : 0;
	}

	private static async Task<int> ServeAsync(string target, int port, CancellationToken ct)
	{
		var host = new StaticWebHost(port, target);
		await host.RunAsync(ct);
		await host.StopAsync(ct);
		return 0;
	}

	/// <summary>Build a fake codex in memory and write it to disk, optionally serving it.</summary>
	/// <remarks>
	/// The repositories of a generated world, with no links between them, are spread over groups and built with the real codex
	/// build. The same seed always gives the same codex. Nothing is cloned and nothing is read from the network.
	/// </remarks>
	/// <param name="small">A small world: 3 repositories of 4 pages each.</param>
	/// <param name="large">A large world: 40 repositories of 40 pages each.</param>
	/// <param name="extraLarge">An extra-large world: 150 repositories of 120 pages each. The default is medium: 10 repositories of 12 pages each.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="groups">Number of groups the repositories are spread over. Default: 2.</param>
	/// <param name="output">Folder to write the codex to. Defaults to <c>.artifacts/fake/codex</c> below the working directory.</param>
	/// <param name="serve">Serve the written codex at <c>http://localhost:4000</c> until stopped.</param>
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
		int groups = 2,
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool serve = false,
		int port = 4000,
		CancellationToken ct = default
	)
	{
		var world = FakeWorldBuilder.Create().Size(SizeOf(small, large, extraLarge)).Seed(seed).WithoutCrossLinks().Build();
		var site = await FakeCodexSite.BuildAsync(world, groups, ct);

		var target = output?.FullName ?? Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "fake", "codex");
		WriteTo(site.FileSystem, site.OutputRoot, site.Files, target);
		Summarize(world, site.Files.Length, site.Diagnostics, target);
		if (site.Diagnostics.Any(d => d.Severity == Severity.Error))
			return 1;
		return serve ? await ServeAsync(target, port, ct) : 0;
	}

	/// <summary>Build one fake documentation set in memory and write it to disk, optionally serving it.</summary>
	/// <remarks>
	/// One repository of a generated world is built as a single documentation set with the real isolated build, the one behind
	/// <c>docs-builder</c> with no command. The same seed always gives the same pages.
	/// </remarks>
	/// <param name="small">A small world: 4 pages in the documentation set.</param>
	/// <param name="large">A large world: 40 pages in the documentation set.</param>
	/// <param name="extraLarge">An extra-large world: 120 pages in the documentation set. The default is medium: 12 pages.</param>
	/// <param name="seed">Seed of the generated world. Default: 1.</param>
	/// <param name="repository">Product, and so repository, of the world to build. Defaults to the first.</param>
	/// <param name="output">Folder to write the site to. Defaults to <c>.artifacts/fake/isolated</c> below the working directory.</param>
	/// <param name="serve">Serve the written site at <c>http://localhost:4000</c> until stopped.</param>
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
		string? repository = null,
		[Hidden(Schema = true)][ExpandUserProfile, RejectSymbolicLinks] DirectoryInfo? output = null,
		bool serve = false,
		int port = 4000,
		CancellationToken ct = default
	)
	{
		var world = FakeWorldBuilder.Create().Size(SizeOf(small, large, extraLarge)).Seed(seed).WithoutCrossLinks().Build();
		var site = await FakeIsolatedSite.BuildAsync(world, repository, ct);

		var target = output?.FullName ?? Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "fake", "isolated");
		WriteTo(site.FileSystem, site.OutputRoot, site.Files, target);
		Summarize(world, site.Files.Length, site.Diagnostics, target);
		if (site.Diagnostics.Any(d => d.Severity == Severity.Error))
			return 1;
		return serve ? await ServeAsync(target, port, ct) : 0;
	}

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
		var builder = FakeWorldBuilder.Create().Size(SizeOf(small, large, extraLarge)).Seed(seed).WithoutCrossLinks();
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
		if (output is not null)
			WriteFiles(registry, output.FullName);
		if (!serve)
			return 0;

		_logger.LogInformation(
			"Serving on http://localhost:{Port}. Build with DOCS_BUILDER_CHANGELOG_CDN=http://localhost:{Port}",
			port,
			port
		);
		await new FakeCdnHost(port, registry.Files).RunAsync(ct);
		return 0;
	}

	private static void WriteFiles(FakeChangelogRegistry registry, string target)
	{
		IFileSystem disk = new FileSystem();
		foreach (var (path, content) in registry.Files)
		{
			var destination = disk.Path.Join(target, path.TrimStart('/'));
			_ = disk.Directory.CreateDirectory(disk.Path.GetDirectoryName(destination)!);
			disk.File.WriteAllText(destination, content);
		}
	}

	private static WorldSize SizeOf(bool small, bool large, bool extraLarge) => (small, large, extraLarge) switch
	{
		(true, _, _) => WorldSize.Small,
		(_, _, true) => WorldSize.ExtraLarge,
		(_, true, _) => WorldSize.Large,
		_ => WorldSize.Medium
	};

	private static void WriteTo(MockFileSystem memory, string root, IEnumerable<string> files, string target)
	{
		IFileSystem disk = new FileSystem();
		if (disk.Directory.Exists(target))
			disk.Directory.Delete(target, true);
		foreach (var file in files)
		{
			var destination = disk.Path.Join(target, file);
			_ = disk.Directory.CreateDirectory(disk.Path.GetDirectoryName(destination)!);
			disk.File.WriteAllBytes(destination, memory.File.ReadAllBytes($"{root}/{file}"));
		}
	}

	private void Summarize(FakeWorld world, int files, IEnumerable<Diagnostic> diagnostics, string target)
	{
		_logger.LogInformation(
			"Built a {Size} fake world (seed {Seed}): {Products} products, {Pages} pages, {Links} cross links, {Files} files",
			world.Size,
			world.Seed,
			world.Products.Products.Count,
			world.PageCount,
			world.CrossLinks.Count,
			files
		);
		foreach (var diagnostic in diagnostics.Where(d => d.Severity == Severity.Error))
			_logger.LogError("{Message}", diagnostic.Message);
		_logger.LogInformation("Wrote the site to {Target}", target);
	}
}
