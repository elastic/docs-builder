// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Documentation.Builder.Commands;
using Microsoft.Extensions.Logging.Abstractions;

namespace Documentation.Builder.Tests;

public class FakeCommandsTests
{
	[Test]
	public async Task Assembler_OfASmallWorld_WritesTheSiteAndExitsCleanly()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var output = Directory.CreateTempSubdirectory("fake-assembler-");
		try
		{
			var exit = await new FakeCommands(NullLoggerFactory.Instance).Assembler(small: true, seed: 2, output: output, ct: ct);

			exit.Should().Be(0);
			File.Exists(Path.Join(output.FullName, "docs", "reference", "alpha-000", "page-01", "index.html")).Should().BeTrue();
		}
		finally
		{
			output.Delete(true);
		}
	}

	[Test]
	public async Task Codex_OfASmallWorld_WritesTheCodexAndExitsCleanly()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var output = Directory.CreateTempSubdirectory("fake-codex-");
		try
		{
			var exit = await new FakeCommands(NullLoggerFactory.Instance).Codex(small: true, seed: 2, groups: 2, output: output, ct: ct);

			exit.Should().Be(0);
			File.Exists(Path.Join(output.FullName, "docs", "r", "alpha-000", "page-01", "index.html")).Should().BeTrue();
			File.Exists(Path.Join(output.FullName, "docs", "g", "group-2", "index.html")).Should().BeTrue();
		}
		finally
		{
			output.Delete(true);
		}
	}

	[Test]
	public async Task Isolated_OfASmallWorld_WritesTheSiteAndExitsCleanly()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var output = Directory.CreateTempSubdirectory("fake-isolated-");
		try
		{
			var exit = await new FakeCommands(NullLoggerFactory.Instance).Isolated(small: true, seed: 2, output: output, ct: ct);

			exit.Should().Be(0);
			File.Exists(Path.Join(output.FullName, "page-01", "index.html")).Should().BeTrue();
		}
		finally
		{
			output.Delete(true);
		}
	}

	[Test]
	public async Task Changelog_OfASmallWorld_WritesTheCdnFilesOfEveryProduct()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var output = Directory.CreateTempSubdirectory("fake-changelog-");
		try
		{
			var exit = await new FakeCommands(NullLoggerFactory.Instance).Changelog(
				small: true,
				products: "elasticsearch",
				releases: 2,
				entries: 3,
				output: output,
				ct: ct
			);

			exit.Should().Be(0);
			File.ReadAllText(Path.Join(output.FullName, "bundle", "elasticsearch", "registry.json")).Should().Contain("9.2.0.yaml");
			File.Exists(Path.Join(output.FullName, "bundle", "alpha-000", "9.1.0.yaml")).Should().BeTrue();
		}
		finally
		{
			output.Delete(true);
		}
	}
}
