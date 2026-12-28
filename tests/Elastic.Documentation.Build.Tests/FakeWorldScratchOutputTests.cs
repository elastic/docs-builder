// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Security.Cryptography;
using AwesomeAssertions;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>A build can write the site to a scratch folder instead of keeping it in memory. The site is the same and the folder goes with it.</summary>
[NotInParallel]
public class FakeWorldScratchOutputTests
{
	private static FakeWorld World() => FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).Build();

	// the archive stamps each entry, and a sitemap its pages, with the time they were written: the mock clock in memory, the real one on disk
	private static string[] Hashes(InMemoryAssemblerSiteResult site) =>
		[
			.. site
				.Files
				.Where(f => !f.EndsWith("llm.zip", StringComparison.Ordinal) && !f.Contains("sitemap", StringComparison.Ordinal))
				.Select(f => $"{f} {Convert.ToHexString(SHA256.HashData(site.Output.File.ReadAllBytes($"{site.OutputRoot}/{f}")))}")
		];

	[Test]
	public async Task Assembler_BuiltInScratch_WritesTheSameFilesAsInMemory()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = World();
		using var memory = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);
		using var scratch = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products, OutputStore.Scratch);

		scratch.Files.Should().NotBeEmpty();
		Hashes(scratch).Should().Equal(Hashes(memory));
	}

	[Test]
	public async Task Assembler_WithManyDocsets_WritesTheStaticBundleOnce()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = World();
		using var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);

		site.Files.Should().Contain("docs/_static/assembler.css");
		site.Files.Count(f => f.StartsWith("docs/_static/", StringComparison.Ordinal)).Should().BeGreaterThan(100);
	}

	[Test]
	public async Task Assembler_BuiltInScratch_KeepsNoPageInMemory()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = World();
		using var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products, OutputStore.Scratch);

		site.FileSystem.Directory.Exists(InMemoryAssemblerSite.OutputRoot).Should().BeFalse();
		site.Scratch!.Exists.Should().BeTrue();
		site.Output.Directory.EnumerateFiles(site.OutputRoot, "*.html", SearchOption.AllDirectories).Should().NotBeEmpty();
	}

	[Test]
	public async Task Assembler_BuiltInScratch_RemovesTheFolderOnDispose()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = World();
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products, OutputStore.Scratch);
		var folder = site.OutputRoot;
		Directory.Exists(folder).Should().BeTrue();

		site.Dispose();
		site.Dispose();

		Directory.Exists(folder).Should().BeFalse();
	}

	[Test]
	public async Task Assembler_CancelledWhileBuildingInScratch_RemovesTheFolder()
	{
		var world = World();
		using var cts = new CancellationTokenSource();
		await cts.CancelAsync();
		var before = ScratchFolders();

		await FluentActions
			.Awaiting(() => InMemoryAssemblerSite.BuildViaCloneAsync(cts.Token, world.Content, world.Products, OutputStore.Scratch))
			.Should()
			.ThrowAsync<OperationCanceledException>();

		ScratchFolders().Should().BeEquivalentTo(before);
	}

	[Test]
	public void ScratchFolder_Dispose_RemovesTheFolderWithItsContent()
	{
		var scratch = new ScratchFolder();
		File.WriteAllText(Path.Join(scratch.Path, "page.html"), "x");

		scratch.Dispose();

		Directory.Exists(scratch.Path).Should().BeFalse();
	}

	private static string[] ScratchFolders() => [.. Directory.GetDirectories(Path.GetTempPath(), "docs-fake-*")];
}
