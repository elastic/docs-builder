// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.Testing;

namespace Elastic.Documentation.Build.Tests;

/// <summary>
/// The builds of a generated world reach nothing outside the process: no connection that gets past the injected handlers and no
/// file in the real temp or application data folder. The guard sits at the process level, so it also sees IO the seams do not cover.
/// </summary>
[NotInParallel]
public class FakeWorldNoIoTests
{
	private static FakeWorld World() => FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).WithoutCrossLinks().Build();

	[Test]
	public async Task Guard_SeesAConnectionAndAFileFromCodeThatBypassesTheSeams()
	{
		var report = await NoIoGuard.RunAsync(async () =>
		{
			using var client = new HttpClient();
			using var _ = await client.GetAsync("http://docs-builder-no-io.invalid/registry.json");
			await File.WriteAllTextAsync(Path.Join(Path.GetTempPath(), "leak.txt"), "x");
		});

		report.Connections.Should().Equal("docs-builder-no-io.invalid");
		report.NewFiles.Should().Equal("temp/leak.txt");
	}

	[Test]
	public async Task Guard_SeesARequestFromAClientThatWasInUseBeforeItStarted()
	{
		using var early = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
		// The client sends once before the guard, so it holds a connection pool that no later change of the default proxy reaches.
		await FluentActions.Awaiting(() => early.GetAsync("http://127.0.0.1:1/")).Should().ThrowAsync<HttpRequestException>();

		var report = await NoIoGuard.RunAsync(
			async () => await FluentActions
				.Awaiting(() => early.GetAsync("http://docs-builder-late.invalid/"))
				.Should()
				.ThrowAsync<HttpRequestException>()
		);

		report.Connections.Should().Equal("docs-builder-late.invalid");
	}

	[Test]
	public async Task Assembler_BuiltFromAFakeClone_ReachesNothingOutsideTheProcess()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(3).Build();
		InMemoryAssemblerSiteResult? site = null;

		var report = await NoIoGuard.RunAsync(
			async () => site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products)
		);

		report.IsClean.Should().BeTrue(report.ToString());
		site!.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty();
		site.Files.Should().NotBeEmpty();
	}

	[Test]
	public async Task Codex_BuiltInMemory_ReachesNothingOutsideTheProcess()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = World();
		FakeCodexSiteResult? site = null;

		var report = await NoIoGuard.RunAsync(async () => site = await FakeCodexSite.BuildAsync(world, 2, ct));

		report.IsClean.Should().BeTrue(report.ToString());
		site!.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty();
		site.Files.Should().NotBeEmpty();
	}

	[Test]
	public async Task Isolated_BuiltInMemory_ReachesNothingOutsideTheProcess()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = World();
		FakeIsolatedSiteResult? site = null;

		var report = await NoIoGuard.RunAsync(async () => site = await FakeIsolatedSite.BuildAsync(world, null, ct));

		report.IsClean.Should().BeTrue(report.ToString());
		site!.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty();
		site.Files.Should().NotBeEmpty();
	}
}
