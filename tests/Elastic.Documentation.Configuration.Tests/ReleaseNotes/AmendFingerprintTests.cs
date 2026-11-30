// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Documentation.Configuration.Tests.ReleaseNotes;

public class AmendFingerprintTests
{
	private static BundledEntry Entry(string name, string checksum, string title = "Published entry", string? pr = null) =>
		new()
		{
			File = new BundledFile { Name = name, Checksum = checksum },
			Type = ChangelogEntryType.Feature,
			Title = title,
			Prs = pr is null ? null : [pr]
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
	public void Compute_ScrubbedCopy_HasTheSameFingerprint()
	{
		// The scrubber drops private references and scrubs text fields, so neither may matter
		var authored = Amend(
			[
				Entry(
					"a.yaml",
					"111",
					title: "See https://github.com/elastic/private/issues/1",
					pr: "https://github.com/elastic/private/pull/1"
				)
			],
			description: "Intro with a private link"
		);
		var published = Amend([Entry("a.yaml", "111", title: "See")], description: "Intro");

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
}
