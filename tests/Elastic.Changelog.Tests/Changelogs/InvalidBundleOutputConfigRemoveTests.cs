// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// A configuration that the load rejects (two profiles with one primary product, an output_directory that is a file) must stop
/// <c>changelog remove --all</c> in option mode before it deletes anything: without the configured <c>bundle.directory</c> the
/// command would fall back to the working directory and delete matching files there.
/// </summary>
public class InvalidBundleOutputConfigRemoveTests : ChangelogTestBase
{
	private const string Entry =
		"""
		title: Elasticsearch feature
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/100
		""";

	private static CancellationToken Ct => TestContext.Current!.Execution.CancellationToken;

	[Test]
	[Arguments("""
		bundle:
		  directory: docs/changelog
		  profiles:
		    es-release:
		      product: elasticsearch
		    es-patch:
		      product: elasticsearch
		""", "all resolve to the same")]
	[Arguments("""
		bundle:
		  directory: docs/changelog
		  output_directory: docs/releases/bundle.yaml
		""", "must be a directory, not a file path")]
	public async Task RemoveAll_InOptionMode_WithAnInvalidBundleConfig_FailsAndDeletesNothing(string bundleYaml, string message)
	{
		var root = Paths.WorkingDirectoryRoot.FullName;
		var configPath = Path.Join(root, "docs", "changelog.yml");
		var configuredDirectory = Path.Join(root, "docs", "changelog");
		FileSystem.Directory.CreateDirectory(configuredDirectory);
		await FileSystem.File.WriteAllTextAsync(configPath, bundleYaml, Ct);
		var configured = Path.Join(configuredDirectory, "100.yaml");
		var inWorkingDirectory = Path.Join(root, "200.yaml");
		await FileSystem.File.WriteAllTextAsync(configured, Entry, Ct);
		await FileSystem.File.WriteAllTextAsync(inWorkingDirectory, Entry, Ct);

		var service = new ChangelogRemoveService(LoggerFactory, FileSystem, ConfigurationContext);
		var result = await service.RemoveChangelogs(Collector, new ChangelogRemoveArguments { Config = configPath, All = true }, Ct);

		result.Should().BeFalse();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains(message));
		FileSystem.File.Exists(configured).Should().BeTrue();
		FileSystem.File.Exists(inWorkingDirectory).Should().BeTrue();
	}
}
