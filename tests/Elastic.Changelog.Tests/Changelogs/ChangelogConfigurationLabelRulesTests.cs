// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>R13 (a label mapped twice, a warning), R26 (an output_directory that is a file) and R29 (two profiles with one primary product), both errors: findings of the configuration check, reported after the loader's own.</summary>
public class ChangelogConfigurationLabelRulesTests : ChangelogTestBase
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
			"warning Label '>new' is mapped in pivot.types to 'feature', 'breaking-change'; only the last one wins."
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
			"warning Label ':product/search' is mapped in pivot.products to 'elasticsearch', 'kibana'; only the last one wins."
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
			"warning Label 'flag' is mapped in pivot.features to 'feature:one', 'feature:two'; only the last one wins."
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
	public async Task TwoProfilesWithOneProduct_FailTheLoadAfterTheDeprecationWarning() =>
		(await DiagnosticsOfAsync(
			"""
			bundle:
			  profiles:
			    es-release:
			      product: elasticsearch
			      output: "es-{version}.yaml"
			    es-patch:
			      product: Elasticsearch
			    kibana-release:
			      product: kibana
			""",
			loads: false
		)).Should().MatchInlineSnapshot(
			"""
			warning bundle.profiles.es-release.output is deprecated. Bundle output names are derived by convention as {repo}-{product}-{version}.yaml. Remove this field.
			error Profiles 'es-patch', 'es-release' all resolve to the same '{repo}-elasticsearch-{version}.yaml' bundle target for any given version. Bundle names are derived by convention from the authoring repo and the profile's primary output product, so each profile must target a distinct product.
			"""
		);

	[Test]
	public async Task TwoProfilesWithOnePrimaryProductFromOutputProducts_FailTheLoad() =>
		(await DiagnosticsOfAsync(
			"""
			bundle:
			  profiles:
			    one:
			      product: kibana
			    two:
			      output_products: "kibana 9.0, elasticsearch"
			""",
			loads: false
		)).Should().MatchInlineSnapshot(
			"error Profiles 'one', 'two' all resolve to the same '{repo}-kibana-{version}.yaml' bundle target for any given version. Bundle names are derived by convention from the authoring repo and the profile's primary output product, so each profile must target a distinct product."
		);

	[Test]
	public async Task BundleOutputDirectoryThatIsAFile_FailsTheLoad() =>
		(await DiagnosticsOfAsync(
			"""
			bundle:
			  output_directory: docs/releases/bundle.yaml
			""",
			loads: false
		)).Should().MatchInlineSnapshot(
			"error bundle.output_directory 'docs/releases/bundle.yaml' must be a directory, not a file path. The bundle file name is derived by convention."
		);

	[Test]
	public async Task ProfileOutputDirectoryThatIsAFile_FailsTheLoadAfterTheDeprecationWarning() =>
		(await DiagnosticsOfAsync(
			"""
			bundle:
			  profiles:
			    es-release:
			      product: elasticsearch
			      output_directory: docs/releases/es.YML
			""",
			loads: false
		)).Should().MatchInlineSnapshot(
			"""
			warning bundle.profiles.es-release.output_directory is deprecated. The output directory is derived automatically as bundle.output_directory/{product}.
			error Profile 'es-release': 'output_directory' must be a directory, not a file path. The bundle file name is derived by convention as '{repo}-{product}-{version}.yaml'. To choose a folder, set output_directory the same way option-mode --output does when it is a directory.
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
