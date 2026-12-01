// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Documentation.Configuration.Tests.ReleaseNotes;

public class AmendFingerprintTests
{
	private static BundledEntry Entry(
		string name,
		string checksum,
		ChangelogEntryType type = ChangelogEntryType.Feature,
		string title = "Published entry"
	) =>
		new()
		{
			File = new BundledFile { Name = name, Checksum = checksum },
			Type = type,
			Title = title,
			Products = [new ProductReference { ProductId = "elasticsearch" }]
		};

	private static Bundle Amend(
		IReadOnlyList<BundledEntry>? entries = null,
		IReadOnlyList<BundledEntry>? exclude = null,
		string? description = null
	) =>
		new()
		{
			Products = [new BundledProduct { ProductId = "elasticsearch", Target = "9.3.0", Repo = "elasticsearch", Owner = "elastic" }],
			Entries = entries ?? [],
			ExcludeEntries = exclude ?? [],
			Description = description
		};

	[Test]
	public void Compute_NullAreaInTheList_DoesNotThrowAndCountsAsBlank()
	{
		var withNull = Amend([Entry("a.yaml", "111") with { Areas = [null!] }]);
		var withBlank = Amend([Entry("a.yaml", "111") with { Areas = [string.Empty] }]);

		AmendFingerprint.Compute(withNull).Should().Be(AmendFingerprint.Compute(withBlank));
	}

	[Test]
	public void Compute_ScrubbedCopy_HasTheSameFingerprint()
	{
		// The scrubber drops private PR and issue references and scrubs the description, impact and action of an entry, and the intro
		var authored = Amend(
			[
				Entry("a.yaml", "111") with
				{
					Prs = ["https://github.com/elastic/private/pull/1"],
					Issues = ["https://github.com/elastic/private/issues/2"],
					Description = "See https://github.com/elastic/private/issues/1",
					Impact = "Impact with a private link",
					Action = "Action with a private link"
				}
			],
			description: "Intro with a private link"
		);
		var published = Amend(
			[Entry("a.yaml", "111") with { Description = "See", Impact = "Impact", Action = "Action" }],
			description: "Intro"
		);

		AmendFingerprint.Compute(authored).Should().Be(AmendFingerprint.Compute(published));
	}

	[Test]
	public void Compute_EntryOrder_DoesNotMatter() =>
		AmendFingerprint
			.Compute(Amend([Entry("a.yaml", "1"), Entry("b.yaml", "2")]))
			.Should()
			.Be(AmendFingerprint.Compute(Amend([Entry("b.yaml", "2"), Entry("a.yaml", "1")])));

	[Test]
	public void Compute_ADifferentEntry_ChangesTheFingerprint() =>
		AmendFingerprint.Compute(Amend([Entry("a.yaml", "1")])).Should().NotBe(AmendFingerprint.Compute(Amend([Entry("a.yaml", "2")])));

	[Test]
	public void Compute_AnExclusionInsteadOfAnAddition_ChangesTheFingerprint() =>
		AmendFingerprint
			.Compute(Amend([Entry("a.yaml", "1")]))
			.Should()
			.NotBe(AmendFingerprint.Compute(Amend(exclude: [Entry("a.yaml", "1")])));

	[Test]
	public void Compute_SettingClearingOrInheritingTheIntro_ChangesTheFingerprint()
	{
		var inherit = AmendFingerprint.Compute(Amend());
		var clear = AmendFingerprint.Compute(Amend(description: ""));
		var replace = AmendFingerprint.Compute(Amend(description: "New intro"));

		new[] { inherit, clear, replace }.Distinct().Should().HaveCount(3);
	}

	[Test]
	public void Compute_AFieldTheScrubberKeeps_ChangesTheFingerprint()
	{
		// Same source file name and checksum: the entry can still be edited in the amend, and the scrubber keeps these fields
		var baseline = AmendFingerprint.Compute(Amend([Entry("a.yaml", "1")]));

		new[]
		{
			AmendFingerprint.Compute(Amend([Entry("a.yaml", "1", type: ChangelogEntryType.BugFix)])),
			AmendFingerprint.Compute(Amend([Entry("a.yaml", "1", title: "Another title")])),
			AmendFingerprint.Compute(Amend([Entry("a.yaml", "1") with { Areas = ["search"] }])),
			AmendFingerprint.Compute(Amend([Entry("a.yaml", "1") with { Highlight = true }])),
			AmendFingerprint.Compute(Amend([Entry("a.yaml", "1") with { FeatureId = "feature-1" }])),
			AmendFingerprint.Compute(Amend([Entry("a.yaml", "1") with { Products = [new ProductReference { ProductId = "kibana" }] }]))
		}.Should().AllSatisfy(changed => changed.Should().NotBe(baseline));
	}

	[Test]
	public void Compute_OneAreaWithACommaVersusTwoAreas_ChangesTheFingerprint() =>
		AmendFingerprint
			.Compute(Amend([Entry("a.yaml", "1") with { Areas = ["alerts,rules"] }]))
			.Should()
			.NotBe(AmendFingerprint.Compute(Amend([Entry("a.yaml", "1") with { Areas = ["alerts", "rules"] }])));

	[Test]
	public void Compute_AreaOrder_DoesNotMatter() =>
		AmendFingerprint
			.Compute(Amend([Entry("a.yaml", "1") with { Areas = ["alerts", "rules"] }]))
			.Should()
			.Be(AmendFingerprint.Compute(Amend([Entry("a.yaml", "1") with { Areas = ["rules", "alerts"] }])));
}
