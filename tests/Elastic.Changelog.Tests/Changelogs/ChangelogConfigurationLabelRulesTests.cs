// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>R13 (a label mapped twice) and R29 (two profiles bundling one product): findings of the configuration check, reported after the loader's own.</summary>
public class ChangelogConfigurationLabelRulesTests : ChangelogTestBase
{
	private async Task<string> DiagnosticsOfAsync(string yaml)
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
		var config = await loader.LoadChangelogConfiguration(Collector, configPath, TestContext.Current!.Execution.CancellationToken);
		config.Should().NotBeNull("a warning or a hint never stops the load");
		// Windows renders the root with backslashes, which the slash-normalised needle never matches
		return Collector
			.Diagnostics
			.WithoutAmbient()
			.ToSnapshotText()
			.Replace('\\', '/')
			.Replace(Paths.WorkingDirectoryRoot.FullName.Replace('\\', '/'), "{root}", StringComparison.Ordinal)
			// the snapshot writer already masks a root it recognizes (Windows) as {repo}
			.Replace("{repo}/docs/", "{root}/docs/", StringComparison.Ordinal);
	}

	[Test]
	public async Task LabelUnderTwoTypes_WarnsOnceAndNamesBoth() =>
		(await DiagnosticsOfAsync(
			"""
			pivot:
			  types:
			    feature: ">enhancement, >new"
			    bug-fix: ">bug"
			    breaking-change: ">breaking, >New"
			"""
		)).Should().MatchInlineSnapshot(
			"warning {root}/docs/changelog.yml pivot.types: label '>New' is mapped to both 'feature' and 'breaking-change'. Only the last mapping is used; remove the label from the one it does not belong to."
		);

	[Test]
	public async Task LabelUnderTwoProducts_Warns() =>
		(await DiagnosticsOfAsync(
			"""
			pivot:
			  products:
			    elasticsearch:
			      - ":product/search"
			    kibana:
			      - ":product/search"
			"""
		)).Should().MatchInlineSnapshot(
			"warning {root}/docs/changelog.yml pivot.products: label ':product/search' is mapped to both 'elasticsearch' and 'kibana'. Only the last mapping is used; remove the label from the one it does not belong to."
		);

	[Test]
	public async Task LabelUnderTwoFeatures_Warns() =>
		(await DiagnosticsOfAsync(
			"""
			pivot:
			  features:
			    'feature:one':
			      - "flag"
			    'feature:two':
			      - "flag"
			"""
		)).Should().MatchInlineSnapshot(
			"warning {root}/docs/changelog.yml pivot.features: label 'flag' is mapped to both 'feature:one' and 'feature:two'. Only the last mapping is used; remove the label from the one it does not belong to."
		);

	[Test]
	public async Task LabelUnderTwoAreas_ReportsNothing() =>
		(await DiagnosticsOfAsync(
			"""
			pivot:
			  areas:
			    Search: ":Search"
			    Relevance: ":Search"
			"""
		)).Should().MatchInlineSnapshot("");

	[Test]
	public async Task LabelRepeatedUnderOneType_ReportsNothing() =>
		(await DiagnosticsOfAsync(
			"""
			pivot:
			  types:
			    feature: ">enhancement, >enhancement"
			    bug-fix: ">bug"
			    breaking-change: ">breaking"
			"""
		)).Should().MatchInlineSnapshot("");

	[Test]
	public async Task TwoProfilesWithOneProduct_HintsAfterTheDeprecationWarning() =>
		(await DiagnosticsOfAsync(
			"""
			bundle:
			  profiles:
			    es-release:
			      product: elasticsearch
			      output: "es-{version}.yaml"
			    es-patch:
			      product: elasticsearch
			    kibana-release:
			      product: kibana
			"""
		)).Should().MatchInlineSnapshot(
			"""
			warning {root}/docs/changelog.yml bundle.profiles.es-release.output is deprecated. Bundle output names are derived by convention as {repo}-{product}-{version}.yaml. Remove this field.
			hint {root}/docs/changelog.yml bundle.profiles es-release, es-patch all bundle product 'elasticsearch'. Check that each one is meant to produce its own bundle.
			"""
		);

	[Test]
	public async Task RealShapedConfiguration_ReportsNothing() =>
		(await DiagnosticsOfAsync(
			"""
			pivot:
			  types:
			    feature: ">enhancement"
			    bug-fix: ">bug"
			    breaking-change:
			      labels: ">breaking"
			      subtypes:
			        api: ">breaking-api"
			  areas:
			    Search: ":Search"
			    Relevance: [":Search", ":Relevance"]
			  products:
			    elasticsearch: ":product/elasticsearch"
			    kibana: ":product/kibana"
			rules:
			  create:
			    exclude: ">non-issue, >test"
			bundle:
			  directory: docs/changelog
			  output_directory: docs/releases
			  profiles:
			    es-release:
			      product: elasticsearch
			    kibana-release:
			      product: kibana
			"""
		)).Should().MatchInlineSnapshot("");
}
