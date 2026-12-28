// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Tests.Changelogs.BundleLoading;

/// <summary>Bundles for one target merge into one release that keeps the first release date; the loader says so when the dates differ.</summary>
public class BundleMergeReleaseDateTests
{
	private static LoadedBundle Loaded(string file, string version, string repo, DateOnly? date) =>
		new(version, repo, "elastic", new Bundle { ReleaseDate = date }, $"/docs/releases/{file}", []);

	[Test]
	public void MergeBundlesByTarget_SameTargetWithDifferentDates_WarnsAndKeepsTheFirst()
	{
		var findings = new List<string>();
		var bundles = new[]
		{
			Loaded("kibana-2026-05-06.yaml", "2026-05-06", "kibana", new DateOnly(2026, 5, 6)),
			Loaded("elasticsearch-2026-05-06.yaml", "2026-05-06", "elasticsearch", new DateOnly(2026, 5, 7))
		};

		var merged = BundleLoader.MergeBundlesByTarget(bundles, findings.Add);

		merged.Should().ContainSingle().Which.Data.ReleaseDate.Should().Be(new DateOnly(2026, 5, 6));
		findings.Should().Equal(
			"Bundles for '2026-05-06' give different release dates: 'kibana-2026-05-06.yaml' (2026-05-06), 'elasticsearch-2026-05-06.yaml' (2026-05-07). They are shown as one release with the first date, 2026-05-06. Give them the same release-date, or remove it from the others."
		);
	}

	[Test]
	public void MergeBundlesByTarget_SameTargetWithTheSameDateOrOnlyOne_DoesNotWarn()
	{
		var findings = new List<string>();
		var bundles = new[]
		{
			Loaded("a.yaml", "9.3.0", "kibana", new DateOnly(2026, 5, 6)),
			Loaded("b.yaml", "9.3.0", "elasticsearch", new DateOnly(2026, 5, 6)),
			Loaded("c.yaml", "9.4.0", "kibana", new DateOnly(2026, 6, 1)),
			Loaded("d.yaml", "9.4.0", "elasticsearch", null)
		};

		var merged = BundleLoader.MergeBundlesByTarget(bundles, findings.Add);

		merged.Should().HaveCount(2);
		findings.Should().BeEmpty();
	}

	[Test]
	public void MergeBundlesByTarget_OneConflictingTarget_DoesNotStopTheOthersFromMerging()
	{
		var findings = new List<string>();
		var bundles = new[]
		{
			Loaded("a.yaml", "9.3.0", "kibana", new DateOnly(2026, 5, 6)),
			Loaded("b.yaml", "9.3.0", "elasticsearch", new DateOnly(2026, 5, 9)),
			Loaded("c.yaml", "9.4.0", "kibana", null),
			Loaded("d.yaml", "9.4.0", "elasticsearch", new DateOnly(2026, 6, 1))
		};

		var merged = BundleLoader.MergeBundlesByTarget(bundles, findings.Add);

		merged
			.Select(b => (b.Version, b.Repo))
			.Should()
			.BeEquivalentTo([("9.3.0", "elasticsearch+kibana"), ("9.4.0", "elasticsearch+kibana")]);
		merged.Single(b => b.Version == "9.4.0").Data.ReleaseDate.Should().Be(new DateOnly(2026, 6, 1));
		findings.Should().ContainSingle().Which.Should().StartWith("Bundles for '9.3.0'");
	}
}
