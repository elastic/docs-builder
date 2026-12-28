// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Documentation.Fake;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Fake.Tests;

public class FakeSiteReadTests
{
	[Test]
	public async Task Read_OfAScratchSite_RefusesAFileOutsideItsFolder()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		using var site = await FakeSites.BuildAsync(
			"assembler",
			FakeOptions.Default with { Size = WorldSize.Small },
			OutputStore.Scratch,
			ct
		);
		var parent = Path.GetDirectoryName(site.Resources is ScratchFolder scratch ? scratch.Path : throw new InvalidOperationException())!;
		var outside = Path.Join(parent, $"docs-fake-outside-{Guid.NewGuid():N}.txt");
		await File.WriteAllTextAsync(outside, "secret", ct);
		try
		{
			site.Read($"../{Path.GetFileName(outside)}").Should().BeNull();
			site.Read($"..\\{Path.GetFileName(outside)}").Should().BeNull();
			site.Read(site.Files[0]).Should().NotBeNull();
			FluentActions.Invoking(() => scratch.Scoped().File.ReadAllText(outside)).Should().Throw<Exception>();
		}
		finally
		{
			File.Delete(outside);
		}
	}
}
