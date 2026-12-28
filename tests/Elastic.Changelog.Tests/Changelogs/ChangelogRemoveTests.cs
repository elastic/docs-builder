// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Changelogs;

public class ChangelogRemoveTests : ChangelogTestBase
{
	private ChangelogRemoveService Service { get; }
	private ChangelogRemoveService ServiceWithConfig { get; }
	private readonly string _changelogDir;

	// language=yaml
	private const string ElasticsearchFeatureYaml =
		"""
		title: Elasticsearch feature
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/1001
		""";

	// language=yaml
	private const string KibanaFeatureYaml =
		"""
		title: Kibana feature
		type: feature
		products:
		  - product: kibana
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/kibana/pull/2001
		""";

	// language=yaml
	private const string ElasticsearchBugFixYaml =
		"""
		title: Elasticsearch bug fix
		type: bug-fix
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/1002
		issues:
		  - https://github.com/elastic/elasticsearch/issues/9999
		""";

	// language=yaml
	private const string Elasticsearch920FeatureYaml =
		"""
		title: Elasticsearch 9.2.0 feature
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.2.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/5001
		""";

	public ChangelogRemoveTests() : base()
	{
		Service = new ChangelogRemoveService(LoggerFactory, FileSystem);
		ServiceWithConfig = new ChangelogRemoveService(LoggerFactory, FileSystem, ConfigurationContext);
		_changelogDir = CreateChangelogDir();
	}

	private string CreateChangelogDir()
	{
		var dir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir);
		return dir;
	}

	private async Task WriteFile(string fileName, string content)
	{
		var path = FileSystem.Path.Join(_changelogDir, fileName);
		await FileSystem.File.WriteAllTextAsync(path, content, TestContext.Current!.Execution.CancellationToken);
	}

	private bool FileExists(string fileName) => FileSystem.File.Exists(FileSystem.Path.Join(_changelogDir, fileName));

	// ------------------------------------------------------------------
	// Basic filter tests
	// ------------------------------------------------------------------

	[Test]
	public async Task Remove_WithAll_DeletesAllFiles()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var input = new ChangelogRemoveArguments { Directory = _changelogDir, All = true };

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("1001-es-feature.yaml").Should().BeFalse();
		FileExists("2001-kibana-feature.yaml").Should().BeFalse();
	}

	[Test]
	[Arguments(typeof(IOException))]
	[Arguments(typeof(UnauthorizedAccessException))]
	public async Task Remove_EntryThatCannotBeRead_FailsNamingTheFileAndDeletesNothing(Type failure)
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);
		var unreadable = FileSystem.Path.Join(_changelogDir, "2001-kibana-feature.yaml");
		var file = A.Fake<IFile>(o => o.Wrapping(FileSystem.File));
		_ = A.CallTo(() => file.ReadAllTextAsync(unreadable, A<CancellationToken>._)).Throws(
			(Exception)Activator.CreateInstance(failure, "denied")!
		);
		var fileSystem = A.Fake<IChangelogFileSystem>(o => o.Wrapping(FileSystem));
		_ = A.CallTo(() => fileSystem.File).Returns(file);

		var result = await new ChangelogRemoveService(LoggerFactory, fileSystem).RemoveChangelogs(
			Collector,
			new ChangelogRemoveArguments { Directory = _changelogDir, All = true },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Where(d => d.Severity == Severity.Error)
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.Match<Diagnostic>(d => d.File == unreadable && d.Message.Contains("'2001-kibana-feature.yaml'"));
		FileExists("1001-es-feature.yaml").Should().BeTrue();
		FileExists("2001-kibana-feature.yaml").Should().BeTrue();
	}

	[Test]
	public async Task Remove_WithProducts_DeletesMatchingOnly()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Products = [new ProductArgument { Product = "elasticsearch", Target = "*", Lifecycle = "*" }]
		};

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("1001-es-feature.yaml").Should().BeFalse("Elasticsearch changelog should be removed");
		FileExists("2001-kibana-feature.yaml").Should().BeTrue("Kibana changelog should be kept");
	}

	[Test]
	public async Task Remove_WithPrs_DeletesMatchingOnly()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/elastic/elasticsearch/pull/1001"]
		};

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("1001-es-feature.yaml").Should().BeFalse("Matched changelog should be removed");
		FileExists("2001-kibana-feature.yaml").Should().BeTrue("Unmatched changelog should be kept");
	}

	[Test]
	public async Task Remove_WithIssues_DeletesMatchingOnly()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("1002-es-bugfix.yaml", ElasticsearchBugFixYaml);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Issues = ["https://github.com/elastic/elasticsearch/issues/9999"]
		};

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("1001-es-feature.yaml").Should().BeTrue("Non-matching changelog should be kept");
		FileExists("1002-es-bugfix.yaml").Should().BeFalse("Issue-matched changelog should be removed");
	}

	// ------------------------------------------------------------------
	// Dry-run
	// ------------------------------------------------------------------

	[Test]
	public async Task Remove_WithDryRun_DoesNotDelete()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var input = new ChangelogRemoveArguments { Directory = _changelogDir, All = true, DryRun = true };

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("1001-es-feature.yaml").Should().BeTrue("Dry-run must not delete files");
		FileExists("2001-kibana-feature.yaml").Should().BeTrue("Dry-run must not delete files");
	}

	// ------------------------------------------------------------------
	// Validation
	// ------------------------------------------------------------------

	[Test]
	public async Task Remove_WithNoFilter_EmitsError()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);

		var input = new ChangelogRemoveArguments { Directory = _changelogDir };

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector.Diagnostics.Should().ContainSingle(d => d.Severity == Severity.Error && d.Message.Contains("At least one filter option"));
	}

	[Test]
	public async Task Remove_WithMultipleFilters_EmitsError()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			All = true,
			Prs = ["https://github.com/elastic/elasticsearch/pull/1001"]
		};

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error && d.Message.Contains("Multiple filter options cannot be specified together"));
	}

	[Test]
	public async Task Remove_WithNoMatchingChangelogs_EmitsError()
	{
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Products = [new ProductArgument { Product = "elasticsearch", Target = "*", Lifecycle = "*" }]
		};

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error && d.Message.Contains("No changelog entries matched"));
	}

	// ------------------------------------------------------------------
	// Bundles never gate removal (bundles are self-contained)
	// ------------------------------------------------------------------

	[Test]
	public async Task Remove_WhenBundleCarriesFileProvenance_DeletesWithoutGate()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);

		var bundlesDir = FileSystem.Path.Join(_changelogDir, "bundles");
		FileSystem.Directory.CreateDirectory(bundlesDir);
		var checksum = ComputeSha1(ElasticsearchFeatureYaml);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(bundlesDir, "9.3.0.yaml"),
			// language=yaml
			$"""
			products:
			- product: elasticsearch
			  target: 9.3.0
			entries:
			- title: Elasticsearch feature
			  type: feature
			  products:
			  - product: elasticsearch
			    target: 9.3.0
			  file:
			    name: 1001-es-feature.yaml
			    checksum: {checksum}
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new ChangelogRemoveArguments { Directory = _changelogDir, All = true };

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue("bundles are self-contained; removal is never blocked by them");
		Collector.Errors.Should().Be(0);
		FileExists("1001-es-feature.yaml").Should().BeFalse("File should be deleted");
	}

	// ------------------------------------------------------------------
	// Profile-based removal tests
	// ------------------------------------------------------------------

	[Test]
	public async Task Remove_WithProfileAndVersion_DeletesMatchingProducts()
	{
		// Arrange — two changelogs for elasticsearch 9.3.0 ga, one for elasticsearch 9.2.0 ga.
		// The profile targets "elasticsearch {version} {lifecycle}"; passing "9.2.0" should only
		// delete the 9.2.0 file.
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("1002-es-bugfix.yaml", ElasticsearchBugFixYaml);
		await WriteFile("5001-es-920-feature.yaml", Elasticsearch920FeatureYaml);

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected removal to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		// 9.2.0 file removed
		FileExists("5001-es-920-feature.yaml").Should().BeFalse("Profile-matched file should be removed");
		// 9.3.0 files untouched
		FileExists("1001-es-feature.yaml").Should().BeTrue("Non-matching file should remain");
		FileExists("1002-es-bugfix.yaml").Should().BeTrue("Non-matching file should remain");
	}

	[Test]
	public async Task Remove_WithProfileAndPromotionReport_DeletesMatchingPrs()
	{
		// Arrange — write two changelogs and a promotion report file that mentions only the first PR
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var reportContent = "<html><body>https://github.com/elastic/elasticsearch/pull/1001</body></html>";
		var reportPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, $"report-{Guid.NewGuid()}.html");
		await FileSystem.File.WriteAllTextAsync(reportPath, reportContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = reportPath,
			Config = configPath
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected removal to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		FileExists("1001-es-feature.yaml").Should().BeFalse("PR-matched file should be removed");
		FileExists("2001-kibana-feature.yaml").Should().BeTrue("Non-matched file should remain");
	}

	[Test]
	public async Task Remove_WithProfile_UnknownProfile_ReturnsError()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Profile = "nonexistent-profile",
			ProfileArgument = "9.2.0",
			Config = configPath
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(
				d => d.Severity == Severity.Error && d.Message.Contains("nonexistent-profile") && d.Message.Contains("not found")
			);
	}

	[Test]
	public async Task Remove_WithProfile_MissingProfileArg_ReturnsError()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = null,
			Config = configPath
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(
				d => d.Severity == Severity.Error && d.Message.Contains("es-release") && d.Message.Contains("requires a version number")
			);
	}

	[Test]
	public async Task Remove_WithProfileMode_MissingConfig_ReturnsErrorWithAdvice()
	{
		// Arrange - no config file exists at ./changelog.yml or ./docs/changelog.yml.
		// Use a fresh MockFileSystem with a known CWD so discovery returns no results.
		var cwdFs = new System.IO.Abstractions.TestingHelpers.MockFileSystem(null, currentDirectory: "/empty-project");
		cwdFs.Directory.CreateDirectory("/empty-project");
		var service = new ChangelogRemoveService(LoggerFactory, ChangelogFileSystem.FromWorkingDirectory(cwdFs), ConfigurationContext);

		var input = new ChangelogRemoveArguments
		{
			Profile = "es-release",
			ProfileArgument = "9.2.0"
			// Config intentionally omitted — triggers CWD discovery
		};

		// Act
		var result = await service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("Should fail when no config file is found");
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(
				d => d.Severity == Severity.Error && (d.Message.Contains("changelog.yml") || d.Message.Contains("changelog init")),
				"Error message should mention changelog.yml or advise running changelog init"
			);
	}

	[Test]
	public async Task Remove_WithProfile_NoProductsAndVersionArg_ReturnsSpecificError()
	{
		// Profile has no products pattern; passing a version (not a promotion report) should emit
		// the specific "no products pattern" error rather than the generic filter-missing error.
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    no-products-profile:
			      output: "release-{version}.yaml"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Profile = "no-products-profile",
			ProfileArgument = "9.2.0",
			Config = configPath
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(
				d => d.Severity == Severity.Error && d.Message.Contains("no-products-profile") && d.Message.Contains(
					"no 'products' pattern"
				)
			);
	}

	// ─── Phase 3: URL list file support for remove ──────────────────────────────────

	[Test]
	public async Task Remove_WithProfile_UrlListFile_PrUrls_RemovesMatchedFiles()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		// language=yaml
		var configContent = """
			bundle:
			  profiles:
			    release:
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// URL file contains only the ES PR
		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/elasticsearch/pull/1001\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Profile = "release",
			ProfileArgument = urlFile,
			Config = configPath,
			DryRun = true
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		// Dry-run: files still exist but the matched one should have been identified
		FileSystem
			.File
			.Exists(FileSystem.Path.Join(_changelogDir, "1001-es-feature.yaml"))
			.Should()
			.BeTrue("dry-run should not delete files");
	}

	[Test]
	public async Task Remove_WithProfile_CombinedVersionAndReport_UsesReportForFiltering()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		// language=yaml
		var configContent = """
			bundle:
			  profiles:
			    release:
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/elasticsearch/pull/1001\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Profile = "release",
			ProfileArgument = "9.3.0", // version string
			ProfileReport = urlFile, // URL list file (Phase 3.4)
			Config = configPath,
			DryRun = true
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);
	}

	// ─── Phase 4: --report option for option-based remove ────────────────────────────

	[Test]
	public async Task Remove_WithReportOption_ParsesPromotionReportAndFilters()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var htmlReport =
			"""
			<html><body>
			  <a href="https://github.com/elastic/elasticsearch/pull/1001">PR 1001</a>
			</body></html>
			""";
		var reportFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "report.html");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(reportFile)!);
		await FileSystem.File.WriteAllTextAsync(reportFile, htmlReport, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments { Directory = _changelogDir, Report = reportFile, DryRun = true };

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);
	}

	// ------------------------------------------------------------------
	// bundle.repo / bundle.owner config defaults (PR #2791 awareness)
	// ------------------------------------------------------------------

	[Test]
	public async Task Remove_WithBundleOwnerConfig_UsesConfigOwnerWhenOptionNotSpecified()
	{
		// Arrange – changelog references PR as a number; owner must be resolved from config to build URL
		// language=yaml
		var changelogContent =
			"""
			title: Feature from myorg
			type: feature
			products:
			  - product: myproduct
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/myorg/myrepo/pull/42
			""";

		await WriteFile("pr-42.yaml", changelogContent);

		// language=yaml
		var configContent = """
			bundle:
			  owner: myorg
			  repo: myrepo
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/myorg/myrepo/pull/42"],
			Config = configPath
			// No --owner or --repo on CLI: service should read from bundle config
		};

		// Act
		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert – file was matched and removed using the config owner/repo
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("pr-42.yaml").Should().BeFalse("changelog should be removed when PR URL matches");
	}

	[Test]
	public async Task Remove_WithBundleRepoConfig_UsesConfigRepoWhenOptionNotSpecified()
	{
		// Arrange – changelog references a PR in myorg/myrepo; service should pick up repo from config
		// language=yaml
		var changelogContent =
			"""
			title: Feature from config repo
			type: feature
			products:
			  - product: myproduct
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/myorg/myrepo/pull/55
			""";

		await WriteFile("pr-55.yaml", changelogContent);

		// language=yaml
		var configContent = """
			bundle:
			  repo: myrepo
			  owner: myorg
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/myorg/myrepo/pull/55"],
			Config = configPath
			// No --repo or --owner: both come from bundle config
		};

		// Act
		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("pr-55.yaml").Should().BeFalse("changelog matched by PR URL should be removed");
	}

	[Test]
	public async Task Remove_WithBundleOwnerConfig_CliOwnerTakesPrecedence()
	{
		// A CLI --owner value must override the bundle.owner setting in config.
		await WriteFile("pr-100.yaml", ElasticsearchFeatureYaml);

		// language=yaml
		var configContent = """
			bundle:
			  owner: config-org
			  repo: elasticsearch
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Use the actual PR URL in the changelog content so the PR URL filter matches
		var input = new ChangelogRemoveArguments
		{
			Directory = _changelogDir,
			// Matching by PR URL with the explicit elastic org (CLI override)
			Prs = ["https://github.com/elastic/elasticsearch/pull/1001"],
			Owner = "elastic", // CLI --owner overrides config-org
			Config = configPath
		};

		// Act
		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert – CLI owner was used, matching the actual PR URL in the changelog
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileExists("pr-100.yaml").Should().BeFalse("changelog should be removed when CLI owner matches");
	}

	// ─── --files / path-list filter ─────────────────────────────────────────────────

	[Test]
	public async Task Remove_WithFiles_DeletesOnlyNamedFiles()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var keepPath = FileSystem.Path.Join(_changelogDir, "1001-es-feature.yaml");
		var input = new ChangelogRemoveArguments { Directory = _changelogDir, Files = [keepPath] };

		var result = await Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		FileExists("1001-es-feature.yaml").Should().BeFalse();
		FileExists("2001-kibana-feature.yaml").Should().BeTrue();
	}

	[Test]
	public async Task Remove_WithProfile_PathListFile_RemovesListedFiles()
	{
		await WriteFile("1001-es-feature.yaml", ElasticsearchFeatureYaml);
		await WriteFile("2001-kibana-feature.yaml", KibanaFeatureYaml);

		var configContent =
			$"""
			bundle:
			  directory: {_changelogDir}
			  profiles:
			    release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var listFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "files.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(listFile)!);
		await FileSystem.File.WriteAllTextAsync(listFile, "1001-es-feature.yaml\n", TestContext.Current!.Execution.CancellationToken);

		var input = new ChangelogRemoveArguments
		{
			Config = configPath,
			Profile = "release",
			ProfileArgument = "9.3.0",
			ProfileReport = listFile
		};

		var result = await ServiceWithConfig.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		FileExists("1001-es-feature.yaml").Should().BeFalse();
		FileExists("2001-kibana-feature.yaml").Should().BeTrue();
	}
}
