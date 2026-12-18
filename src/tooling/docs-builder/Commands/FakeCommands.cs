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
	/// same seed always gives the same site. Nothing is read from the network, the registries or the checkouts.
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
		var site = await InMemoryAssemblerSite.BuildAsync(
			ct,
			world.Content,
			products: world.Products.Products.Count > 0 ? world.Products : null
		);

		var target = output?.FullName ?? Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "fake", "assembler");
		WriteTo(site, target);
		Summarize(world, site, target);
		if (site.Diagnostics.Any(d => d.Severity == Severity.Error))
			return 1;
		if (!serve)
			return 0;

		var host = new StaticWebHost(port, target);
		await host.RunAsync(ct);
		await host.StopAsync(ct);
		return 0;
	}

	private static WorldSize SizeOf(bool small, bool large, bool extraLarge) => (small, large, extraLarge) switch
	{
		(true, _, _) => WorldSize.Small,
		(_, _, true) => WorldSize.ExtraLarge,
		(_, true, _) => WorldSize.Large,
		_ => WorldSize.Medium
	};

	private static void WriteTo(InMemoryAssemblerSiteResult site, string target)
	{
		IFileSystem disk = new FileSystem();
		if (disk.Directory.Exists(target))
			disk.Directory.Delete(target, true);
		foreach (var file in site.Files)
		{
			var destination = disk.Path.Join(target, file);
			_ = disk.Directory.CreateDirectory(disk.Path.GetDirectoryName(destination)!);
			disk.File.WriteAllBytes(destination, site.FileSystem.File.ReadAllBytes($"{site.OutputRoot}/{file}"));
		}
	}

	private void Summarize(FakeWorld world, InMemoryAssemblerSiteResult site, string target)
	{
		_logger.LogInformation(
			"Built a {Size} fake world (seed {Seed}): {Products} products, {Pages} pages, {Links} cross links, {Files} files",
			world.Size,
			world.Seed,
			world.Products.Products.Count,
			world.PageCount,
			world.CrossLinks.Count,
			site.Files.Length
		);
		foreach (var diagnostic in site.Diagnostics.Where(d => d.Severity == Severity.Error))
			_logger.LogError("{Message}", diagnostic.Message);
		_logger.LogInformation("Wrote the site to {Target}", target);
	}
}
