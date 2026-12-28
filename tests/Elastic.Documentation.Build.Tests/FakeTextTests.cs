// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The text of a generated world reads like documentation, is the same for a seed and keeps every link target a heading.</summary>
public class FakeTextTests
{
	[Test]
	public async Task SectionHeadings_OfAnyPage_DifferFromEachOtherSoEverySectionHasItsOwnAnchor() =>
		await Gen
			.Int
			.Select(Gen.Int[1, 200], Gen.Int[1, 8])
			.SampleAsync(
				t =>
				{
					var headings = FakeText.SectionHeadings(t.Item1, "alpha-000", t.Item2, t.Item3);
					headings.Should().HaveCount(t.Item3).And.OnlyHaveUniqueItems();
					headings.Select(FakeText.Anchor).Should().OnlyHaveUniqueItems();
					return Task.CompletedTask;
				},
				iter: 200,
				seed: Gen.Seed.Single()
			);

	[Test]
	public void Text_OfTheSameSeed_IsTheSameAndOfAnotherSeedDiffers()
	{
		FakeText.PageTitle(1, "alpha-000", 1).Should().Be(FakeText.PageTitle(1, "alpha-000", 1));
		FakeText.SectionBody(1, "alpha-000", 1, 1).Should().Be(FakeText.SectionBody(1, "alpha-000", 1, 1));
		Enumerable.Range(1, 20).Select(seed => FakeText.PageTitle(seed, "alpha-000", 1)).Distinct().Should().HaveCountGreaterThan(5);
	}

	[Test]
	public void Anchor_OfAHeading_IsItsWordsJoinedByDashes() =>
		FakeText.Anchor("Configure a read only index template").Should().Be("configure-a-read-only-index-template");

	[Test]
	public void ProductName_PastTheNouns_NumbersTheRepeat()
	{
		FakeText.ProductName(0).Should().Be("Elastic Ingest pipeline");
		FakeText.ProductName(40).Should().Be("Elastic Ingest pipeline 2");
	}

	[Test]
	public async Task World_OfAnyTopicalSeed_BuildsWithoutErrorsAndLinksToHeadingsThatExist()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		foreach (var seed in new[] { 1, 7, 42 })
		{
			var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(seed).Build();
			world.CrossLinks.Should().NotBeEmpty();
			var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);
			site.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty($"seed {seed}");
		}
	}
}
