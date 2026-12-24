// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>R17 (a type or area in <c>rules.bundle</c> that never matches an entry, a warning): a finding of the configuration check, reported after the loader's own.</summary>
public class ChangelogConfigurationBundleRulesTests : ChangelogTestBase
{
	private async Task<string> DiagnosticsOfAsync(string yaml, bool loads = true)
	{
		var docsDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			yaml.ReplaceLineEndings("\n"),
			TestContext.Current!.Execution.CancellationToken
		);

		var loader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var config = (await loader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();
		if (loads)
			config.Should().NotBeNull("a warning never stops the load");
		else
		{
			config.Should().BeNull("an error stops the load, so every command that reads the configuration fails");
			Collector.Errors.Should().BeGreaterThan(0);
		}
		// Messages only: the file path differs per platform and the snapshot writer masks it in platform-specific ways.
		return string.Join(
			"\n",
			Collector.Diagnostics.WithoutAmbient().Select(d => $"{d.Severity.ToString().ToLowerInvariant()} {d.Message}")
		);
	}

	private const string Pivot =
		"""
		pivot:
		  types:
		    feature: ">feature"
		    bug-fix: ">bug"
		    breaking-change: ">breaking"
		  areas:
		    Search: ":search"
		    Alerting: ":alerting"
		""";

	[Test]
	public async Task BundleRuleType_NotAnEntryType_WarnsAndNamesTheValidTypes() =>
		(await DiagnosticsOfAsync(
			$"""
			{Pivot}
			rules:
			  bundle:
			    exclude_types: "bugfix"
			"""
		)).Should().MatchInlineSnapshot(
			"warning rules.bundle.exclude_types: 'bugfix' is not a changelog entry type, so it never matches an entry. Valid types: feature, enhancement, security, bug-fix, breaking-change, deprecation, known-issue, docs, regression, other"
		);

	[Test]
	public async Task BundleRuleType_OtherWhichThePivotDoesNotMap_IsKnown() =>
		(await DiagnosticsOfAsync(
			$"""
			{Pivot}
			rules:
			  bundle:
			    exclude_types: "other, docs"
			"""
		)).Should().MatchInlineSnapshot("");

	[Test]
	public async Task BundleRuleArea_NotInThePivot_Warns() =>
		(await DiagnosticsOfAsync(
			$"""
			{Pivot}
			rules:
			  bundle:
			    include_areas:
			      - Search
			      - Searching
			"""
		)).Should().MatchInlineSnapshot(
			"warning rules.bundle.include_areas: 'Searching' is not in pivot.areas, so it never matches an entry. Areas: Search, Alerting"
		);

	[Test]
	public async Task BundleRuleArea_InThePivotWhateverTheCase_IsKnown() =>
		(await DiagnosticsOfAsync(
			$"""
			{Pivot}
			rules:
			  bundle:
			    exclude_areas: "search, ALERTING"
			"""
		)).Should().MatchInlineSnapshot("");

	[Test]
	public async Task BundleRuleArea_WhenThePivotListsNoAreas_IsNotChecked() =>
		(await DiagnosticsOfAsync(
			"""
			rules:
			  bundle:
			    exclude_areas: "Internal"
			"""
		)).Should().MatchInlineSnapshot("");

	[Test]
	public async Task BundleRulePerProduct_TypeAndArea_WarnWithTheirPath() =>
		(await DiagnosticsOfAsync(
			$"""
			{Pivot}
			rules:
			  bundle:
			    products:
			      kibana:
			        exclude_types: [docs, fixes]
			        exclude_areas: [Dashboards]
			"""
		)).Should().MatchInlineSnapshot(
			"""
			warning rules.bundle.products.kibana.exclude_types: 'fixes' is not a changelog entry type, so it never matches an entry. Valid types: feature, enhancement, security, bug-fix, breaking-change, deprecation, known-issue, docs, regression, other
			warning rules.bundle.products.kibana.exclude_areas: 'Dashboards' is not in pivot.areas, so it never matches an entry. Areas: Search, Alerting
			"""
		);
}
