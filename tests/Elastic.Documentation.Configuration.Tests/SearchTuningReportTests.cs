// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Configuration.Tests.Golden;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Search;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Documentation.Configuration.Tests;

/// <summary>What a build reports about <c>search.yml</c>: the findings of the search tuning rules, through the diagnostics collector.</summary>
public class SearchTuningReportTests
{
	private sealed class CapturingCollector() : DiagnosticsCollector([])
	{
		private readonly List<Diagnostic> _diagnostics = [];

		public new IReadOnlyCollection<Diagnostic> Diagnostics => _diagnostics;

		public override void Write(Diagnostic diagnostic)
		{
			IncrementSeverityCount(diagnostic);
			_diagnostics.Add(diagnostic);
		}
	}

	private const string Rule =
		"  - rule_id: r1\n    type: pinned\n    criteria:\n      - type: exact\n        metadata: m\n        values: [a]\n    actions:\n      ids: [x]\n";

	private static CapturingCollector Report(string yaml, string? storedAs = null)
	{
		using var provider = GoldenConfig.CreateProvider(GoldenConfig.Search, yaml, replaceStoredAs: storedAs);
		var collector = new CapturingCollector();
		SearchTuningLoader.ReportFindings(SearchTuningLoader.Load(provider), provider, collector);
		return collector;
	}

	// this repository's smoke test builds its docs with --strict: a warning here would fail it, a hint does not
	[Test]
	public void ReportFindings_RealConfigFile_ReportsNoWarningsOrErrors()
	{
		var path = Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "search.yml");

		var collector = Report(File.ReadAllText(path));

		collector.Warnings.Should().Be(0);
		collector.Errors.Should().Be(0);
		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			hint search.yml Synonym group starting with 'edot cf' has only multi-word terms, so none of them is a lookup key of the bidirectional synonym map and the group does not affect the query-time title lookup; it is still published in the Elasticsearch synonym set.
			hint search.yml Synonym group starting with 'elasticsearch service' has only multi-word terms, so none of them is a lookup key of the bidirectional synonym map and the group does not affect the query-time title lookup; it is still published in the Elasticsearch synonym set.
			hint search.yml Synonym group starting with 'traffic filter' has only multi-word terms, so none of them is a lookup key of the bidirectional synonym map and the group does not affect the query-time title lookup; it is still published in the Elasticsearch synonym set.
			"""
			);
	}

	[Test]
	public void ReportFindings_LegacySynonymsFile_IsAWarning()
	{
		var collector = Report("synonyms: []\n", "synonyms.yml");

		collector.Warnings.Should().Be(1);
		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning synonyms.yml Search tuning was read from the legacy file synonyms.yml because there is no search.yml. Rename it to search.yml."
			);
	}

	[Test]
	public void ReportFindings_UnknownRuleType_IsAWarning()
	{
		var collector = Report($"rules:\n{Rule.Replace("pinned", "banana")}");

		collector.Warnings.Should().Be(1);
		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning search.yml Query rule 'r1' has type 'banana', which is not pinned or exclude, so it is read as pinned."
			);
	}

	[Test]
	public void ReportFindings_UnknownCriteriaType_IsAWarning()
	{
		var collector = Report($"rules:\n{Rule.Replace("exact", "banana")}");

		collector.Warnings.Should().Be(1);
		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning search.yml A criteria of query rule 'r1' has type 'banana', which is not exact, fuzzy or prefix, so it is read as exact."
			);
	}

	[Test]
	public void ReportFindings_DuplicateRuleId_IsAWarning()
	{
		var collector = Report($"rules:\n{Rule}{Rule}");

		collector.Warnings.Should().Be(1);
		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("warning search.yml query-rule-id-unique: 'r1' appears 2 times.");
	}

	[Test]
	public void ReportFindings_RuleWithoutCriteria_IsAWarning()
	{
		var collector = Report("rules:\n  - rule_id: r1\n    type: pinned\n    actions:\n      ids: [x]\n");

		collector.Warnings.Should().Be(1);
		collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("warning search.yml Query rule 'r1' has no criteria.");
	}

	[Test]
	public void ReportFindings_SynonymGroupOfMultiWordTermsOnly_IsAHint()
	{
		var collector = Report("synonyms:\n  - ['traffic filter', 'network security']\n");

		collector.Hints.Should().Be(1);
		collector.Warnings.Should().Be(0);
		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"hint search.yml Synonym group starting with 'traffic filter' has only multi-word terms, so none of them is a lookup key of the bidirectional synonym map and the group does not affect the query-time title lookup; it is still published in the Elasticsearch synonym set."
			);
	}

	[Test]
	[Arguments("synonyms:\n  - [apm, 'application performance monitoring']\n")]
	[Arguments("synonyms:\n  - [esql, 'es|ql => esql']\n")]
	[Arguments("synonyms:\n  - ['aggs => aggregations', 'agg => aggregations']\n")]
	public void ReportFindings_IntentionalMultiWordSynonyms_ReportNothing(string yaml) =>
		Report(yaml).Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
}
