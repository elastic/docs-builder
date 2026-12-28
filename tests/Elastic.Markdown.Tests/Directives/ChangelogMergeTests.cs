// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;
using Elastic.Markdown.Myst.Directives.Changelog;
using Nullean.Snapshots;
using Nullean.Snapshots.Html;

namespace Elastic.Markdown.Tests.Directives;

/// <summary>
/// Tests for automatic merging of bundles with the same target version/date.
/// Merging is now the default behavior (no longer requires `:merge:` option).
/// </summary>
[InheritsTests]
public class ChangelogMergeSameTargetTests : DirectiveTest<ChangelogBlock>
{
	public ChangelogMergeSameTargetTests() : base(
			// language=markdown
			"""
		:::{changelog}
		:::
		"""
		)
	{
		// Cloud Serverless scenario: multiple repos contributing to the same dated release
		FileSystem.AddFile(
			"docs/changelog/bundles/kibana-2025-08-05.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: kibana
			  target: 2025-08-05
			entries:
			- title: Kibana feature for August 5th
			  type: feature
			  products:
			  - product: kibana
			    target: 2025-08-05
			  areas:
			  - Dashboard
			  prs:
			  - "111111"
			"""
			)
		);

		FileSystem.AddFile(
			"docs/changelog/bundles/elasticsearch-2025-08-05.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: elasticsearch
			  target: 2025-08-05
			entries:
			- title: Elasticsearch feature for August 5th
			  type: feature
			  products:
			  - product: elasticsearch
			    target: 2025-08-05
			  areas:
			  - Search
			  prs:
			  - "222222"
			- title: Elasticsearch bugfix for August 5th
			  type: bug-fix
			  products:
			  - product: elasticsearch
			    target: 2025-08-05
			  prs:
			  - "222223"
			"""
			)
		);

		FileSystem.AddFile(
			"docs/changelog/bundles/serverless-2025-08-05.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: elasticsearch-serverless
			  target: 2025-08-05
			entries:
			- title: Serverless feature for August 5th
			  type: feature
			  products:
			  - product: elasticsearch-serverless
			    target: 2025-08-05
			  areas:
			  - API
			  prs:
			  - "333333"
			"""
			)
		);

		// A different release date with single bundle
		FileSystem.AddFile(
			"docs/changelog/bundles/kibana-2025-08-01.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: kibana
			  target: 2025-08-01
			entries:
			- title: Kibana feature for August 1st
			  type: feature
			  products:
			  - product: kibana
			    target: 2025-08-01
			  prs:
			  - "444444"
			"""
			)
		);
	}

	[Test]
	public void MergesBundlesWithSameTargetByDefault() =>
		// Three bundles with 2025-08-05 should be merged into one
		// Plus one bundle with 2025-08-01 = 2 total bundles
		Block!.LoadedBundles.Should().HaveCount(2);

	[Test]
	public void MergedBundleContainsAllEntries()
	{
		// The 2025-08-05 merged bundle should have 4 entries (1 + 2 + 1)
		var aug5Bundle = Block!.LoadedBundles.FirstOrDefault(b => b.Version == "2025-08-05");
		aug5Bundle.Should().NotBeNull();
		aug5Bundle!.Entries.Should().HaveCount(4);
	}

	[Test]
	public void MergedBundleHasCombinedRepoName()
	{
		var aug5Bundle = Block!.LoadedBundles.FirstOrDefault(b => b.Version == "2025-08-05");
		aug5Bundle.Should().NotBeNull();
		// Repos should be combined and sorted alphabetically
		aug5Bundle!.Repo.Should().Contain("elasticsearch");
		aug5Bundle.Repo.Should().Contain("kibana");
		aug5Bundle.Repo.Should().Contain("elasticsearch-serverless");
		aug5Bundle.Repo.Should().Contain("+");
	}

	[Test]
	public void RendersOnlyOneVersionHeaderPerMergedTarget()
	{
		// Should render only one version header for 2025-08-05, not three separate ones
		// Count occurrences of the formatted display version in h2 context
		var aug05Count = CountOccurrences(Html, ">August 5, 2025<");
		var aug01Count = CountOccurrences(Html, ">August 1, 2025<");

		aug05Count.Should().Be(1, "Should have exactly 1 version header for August 5, 2025 (merged)");
		aug01Count.Should().Be(1, "Should have exactly 1 version header for August 1, 2025");
	}

	[Test]
	public void RendersHtml() => Html.Should().MatchHtmlSnapshot(DocsHtml.Body());

	[Test]
	public void MaintainsCorrectDateOrder()
	{
		// August 5, 2025 should appear before August 1, 2025 (descending order)
		var idx05 = Html.IndexOf("August 5, 2025", StringComparison.Ordinal);
		var idx01 = Html.IndexOf("August 1, 2025", StringComparison.Ordinal);

		idx05.Should().BeLessThan(idx01, "August 5, 2025 should appear before August 1, 2025");
	}

	private static int CountOccurrences(string text, string pattern)
	{
		var count = 0;
		var index = 0;
		while ((index = text.IndexOf(pattern, index, StringComparison.Ordinal)) != -1)
		{
			count++;
			index += pattern.Length;
		}
		return count;
	}
}

/// <summary>
/// Tests that bundles with different target versions remain separate (not merged).
/// </summary>
[InheritsTests]
public class ChangelogMergeDifferentTargetsTests : DirectiveTest<ChangelogBlock>
{
	public ChangelogMergeDifferentTargetsTests() : base(
			// language=markdown
			"""
		:::{changelog}
		:::
		"""
		)
	{
		// Bundles with different targets should remain separate
		FileSystem.AddFile(
			"docs/changelog/bundles/9.3.0.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: elasticsearch
			  target: 9.3.0
			entries:
			- title: Feature in 9.3.0
			  type: feature
			  products:
			  - product: elasticsearch
			    target: 9.3.0
			  prs:
			  - "111111"
			"""
			)
		);

		FileSystem.AddFile(
			"docs/changelog/bundles/9.2.0.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: elasticsearch
			  target: 9.2.0
			entries:
			- title: Feature in 9.2.0
			  type: feature
			  products:
			  - product: elasticsearch
			    target: 9.2.0
			  prs:
			  - "222222"
			"""
			)
		);

		FileSystem.AddFile(
			"docs/changelog/bundles/9.1.0.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: elasticsearch
			  target: 9.1.0
			entries:
			- title: Feature in 9.1.0
			  type: feature
			  products:
			  - product: elasticsearch
			    target: 9.1.0
			  prs:
			  - "333333"
			"""
			)
		);
	}

	[Test]
	public void KeepsDifferentTargetsSeparate()
	{
		// All three bundles have different targets, so no merging should happen
		Block!.LoadedBundles.Should().HaveCount(3);
	}

	[Test]
	public void RendersHtml() => Html.Should().MatchHtmlSnapshot(DocsHtml.Body());

	[Test]
	public void MaintainsSemverOrder()
	{
		var idx93 = Html.IndexOf("9.3.0", StringComparison.Ordinal);
		var idx92 = Html.IndexOf("9.2.0", StringComparison.Ordinal);
		var idx91 = Html.IndexOf("9.1.0", StringComparison.Ordinal);

		idx93.Should().BeLessThan(idx92, "9.3.0 should appear before 9.2.0");
		idx92.Should().BeLessThan(idx91, "9.2.0 should appear before 9.1.0");
	}
}

/// <summary>
/// Tests that merging works correctly with a single bundle (no actual merge needed).
/// </summary>
[InheritsTests]
public class ChangelogMergeSingleBundleTests : DirectiveTest<ChangelogBlock>
{
	public ChangelogMergeSingleBundleTests() : base(
			// language=markdown
			"""
		:::{changelog}
		:::
		"""
		) =>
		FileSystem.AddFile(
			"docs/changelog/bundles/9.3.0.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: elasticsearch
			  target: 9.3.0
			entries:
			- title: Feature in 9.3.0
			  type: feature
			  products:
			  - product: elasticsearch
			    target: 9.3.0
			  prs:
			  - "111111"
			- title: Bug fix in 9.3.0
			  type: bug-fix
			  products:
			  - product: elasticsearch
			    target: 9.3.0
			  prs:
			  - "111112"
			"""
			)
		);

	[Test]
	public void SingleBundleRemainsUnchanged() => Block!.LoadedBundles.Should().HaveCount(1);

	[Test]
	public void SingleBundleHasCorrectVersion() => Block!.LoadedBundles[0].Version.Should().Be("9.3.0");

	[Test]
	public void SingleBundleHasAllEntries() => Block!.LoadedBundles[0].Entries.Should().HaveCount(2);

	[Test]
	public void RendersHtml() => Html.Should().MatchHtmlSnapshot(DocsHtml.Body());
}

/// <summary>
/// Tests that merging preserves sort order when bundles have both semver and date-based versions.
/// </summary>
[InheritsTests]
public class ChangelogMergeMixedVersionTypesTests : DirectiveTest<ChangelogBlock>
{
	public ChangelogMergeMixedVersionTypesTests() : base(
			// language=markdown
			"""
		:::{changelog}
		:::
		"""
		)
	{
		// Semver version
		FileSystem.AddFile(
			"docs/changelog/bundles/9.3.0.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: elasticsearch
			  target: 9.3.0
			entries:
			- title: Feature in 9.3.0
			  type: feature
			  products:
			  - product: elasticsearch
			    target: 9.3.0
			  prs:
			  - "111111"
			"""
			)
		);

		// Date-based version
		FileSystem.AddFile(
			"docs/changelog/bundles/2025-08-05.yaml",
			new MockFileData(
				// language=yaml
				"""
			products:
			- product: kibana
			  target: 2025-08-05
			entries:
			- title: Feature for August 5th
			  type: feature
			  products:
			  - product: kibana
			    target: 2025-08-05
			  prs:
			  - "222222"
			"""
			)
		);
	}

	[Test]
	public void MixedVersionTypesRemainSeparate()
	{
		// Semver and date-based versions should not be merged
		Block!.LoadedBundles.Should().HaveCount(2);
	}

	[Test]
	public void RendersHtml() => Html.Should().MatchHtmlSnapshot(DocsHtml.Body());
}

/// <summary>Two bundles of one target with different release dates merge into one release; the directive gives a hint, so a conflict in published bundles does not fail the build.</summary>
[InheritsTests]
public class ChangelogMergeDifferentReleaseDatesTests : DirectiveTest<ChangelogBlock>
{
	private static string Bundle(string product, string date) =>
		$"""
		products:
		- product: {product}
		  target: 2026-05-06
		release-date: {date}
		entries:
		- title: A change in {product}
		  type: feature
		  products:
		  - product: {product}
		    target: 2026-05-06
		  prs:
		  - "1"
		""";

	public ChangelogMergeDifferentReleaseDatesTests() : base(
			// language=markdown
			"""
		:::{changelog}
		:::
		"""
		)
	{
		FileSystem.AddFile("docs/changelog/bundles/kibana-2026-05-06.yaml", new MockFileData(Bundle("kibana", "2026-05-06")));
		FileSystem.AddFile("docs/changelog/bundles/elasticsearch-2026-05-06.yaml", new MockFileData(Bundle("elasticsearch", "2026-05-07")));
	}

	[Test]
	public void HintsAndStillMergesIntoOneRelease()
	{
		Collector.Errors.Should().Be(0);
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"hint {repo}/docs/index.md:3 Bundles for '2026-05-06' give different release dates: 'kibana-2026-05-06.yaml' (2026-05-06), 'elasticsearch-2026-05-06.yaml' (2026-05-07). They are shown as one release with the first date, 2026-05-06. Give them the same release-date, or remove it from the others."
			);
		Block!.LoadedBundles.Should().ContainSingle();
	}
}
