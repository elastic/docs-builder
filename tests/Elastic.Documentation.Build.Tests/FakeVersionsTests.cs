// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>Versions chosen from the seed: the same for a seed, different between seeds, and they change what a page says is released.</summary>
public class FakeVersionsTests
{
	private static int StackMinor(int seed) => FakeVersions.For(seed).GetVersioningSystem(VersioningSystemId.Stack).Current.Minor;

	[Test]
	public void For_IsTheSameForASeedAndCoversEveryMinorOverSeeds()
	{
		FakeVersions.For(3).Should().Be(FakeVersions.For(3));
		Enumerable.Range(1, 60).Select(StackMinor).Distinct().Order().Should().Equal(0, 1, 2, 3, 4);
		FakeVersions.For(3).GetVersioningSystem(VersioningSystemId.Serverless).Current.Major.Should().Be(1);
	}

	[Test]
	public async Task Build_WithRandomVersions_HasNoDiagnosticsAndTheBadgesFollowTheCurrentVersion()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var late = Enumerable.Range(1, 60).First(s => StackMinor(s) == 4);
		var pages = new Dictionary<bool, string>();
		foreach (var random in new[] { false, true })
		{
			var builder = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(late).Versioned();
			var world = (random ? builder.RandomVersions() : builder).Build();
			var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);
			site.Diagnostics.Select(d => $"{d.Severity} {d.File}: {d.Message}").Should().BeEmpty();
			// page 4 of a product says "deprecated 9.1"
			pages[random] = site.Read("reference/alpha-000/page-04/index.html");
		}
		pages[false].Should().Contain("Deprecation planned", "at 9.0.0 the deprecation in 9.1 is still to come");
		pages[true].Should().Contain("<span class=\"applies-badge__version\">9.1&#x2B;</span>", "at 9.4 it is in force");
		pages[true].Should().NotContain("Deprecation planned");
	}

	[Test]
	public void RandomVersions_GiveProductsDifferentVersioningSystemsAndLeaveThemOutOtherwise()
	{
		var chosen = FakeWorldBuilder.Create().Size(WorldSize.Medium).RandomVersions().Build().Products.Products.Values;
		var plain = FakeWorldBuilder.Create().Size(WorldSize.Medium).Build().Products.Products.Values;

		chosen.Select(p => p.VersioningSystem?.Id).Distinct().Count().Should().BeGreaterThan(1);
		plain.Select(p => p.VersioningSystem?.Id).Distinct().Should().ContainSingle();
	}
}
