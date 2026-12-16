// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Catalog;
using System.Collections.Frozen;
using System.IO.Abstractions;
using System.Text;
using AwesomeAssertions;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.Utilities;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using FakeItEasy;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Changelog.Tests.Changelogs;

public class BundleChangelogsTests : ChangelogTestBase
{
	private ChangelogBundlingService Service { get; }
	private ChangelogBundlingService ServiceWithConfig { get; }
	private readonly string _changelogDir;

	public BundleChangelogsTests() : base()
	{
		Service = new(LoggerFactory, FileSystem);
		ServiceWithConfig = new(LoggerFactory, FileSystem, ConfigurationContext);
		_changelogDir = CreateChangelogDir();
	}

	private string CreateChangelogDir()
	{
		var changelogDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(changelogDir);
		return changelogDir;
	}

	[Test]
	public async Task BundleChangelogs_WithAnIgnoredEntry_LeavesItOutOfTheBundle()
	{
		// language=yaml
		const string kept =
			"""
			title: Kept
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		const string dropped =
			"""
			ignore: true
			title: Dropped
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(_changelogDir, "100.yaml"),
			kept,
			TestContext.Current!.Execution.CancellationToken
		);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(_changelogDir, "200.yaml"),
			dropped,
			TestContext.Current!.Execution.CancellationToken
		);
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		var bundle = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().Contain("title: Kept").And.NotContain("Dropped");
	}

	[Test]
	[Arguments(typeof(IOException))]
	[Arguments(typeof(UnauthorizedAccessException))]
	public async Task BundleChangelogs_EntryThatCannotBeRead_FailsNamingTheFileAndWritesNoBundle(Type failure)
	{
		// language=yaml
		const string entry =
			"""
			title: An entry
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			""";
		foreach (var name in new[] { "100.yaml", "200.yaml", "300.yaml" })
			await FileSystem.File.WriteAllTextAsync(
				FileSystem.Path.Join(_changelogDir, name),
				entry,
				TestContext.Current!.Execution.CancellationToken
			);
		var unreadable = FileSystem.Path.Join(_changelogDir, "200.yaml");
		var file = A.Fake<IFile>(o => o.Wrapping(FileSystem.File));
		_ = A.CallTo(() => file.ReadAllTextAsync(unreadable, A<CancellationToken>._)).Throws(
			(Exception)Activator.CreateInstance(failure, "denied")!
		);
		var fileSystem = A.Fake<IChangelogFileSystem>(o => o.Wrapping(FileSystem));
		_ = A.CallTo(() => fileSystem.File).Returns(file);
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await new ChangelogBundlingService(LoggerFactory, fileSystem).BundleChangelogs(
			Collector,
			input,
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
			.Match<Diagnostic>(d => d.File == unreadable && d.Message.Contains("'200.yaml'") && d.Message.Contains("denied"));
		FileSystem.File.Exists(input.Output).Should().BeFalse();
	}

	[Test]
	public async Task BundleChangelogs_PrWhoseOnlyFileIsIgnored_CountsAsHavingNoFile()
	{
		// language=yaml
		const string ignored =
			"""
			ignore: true
			title: Dropped
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(_changelogDir, "200.yaml"),
			ignored,
			TestContext.Current!.Execution.CancellationToken
		);
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/elastic/elasticsearch/pull/200"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		_ = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning  No changelog file found for PR: https://github.com/elastic/elasticsearch/pull/200
			error  No changelog entries matched the filter criteria
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_WithAllOption_CreatesValidBundle()
	{
		// language=yaml
		var changelog1 =
			"""
			title: First changelog
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Second changelog
			type: enhancement
			products:
			  - product: kibana
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-first-changelog.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-second-changelog.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			  - product: kibana
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-first-changelog.yaml
			      checksum: {sha1}
			    type: feature
			    title: First changelog
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-second-changelog.yaml
			      checksum: {sha1}
			    type: enhancement
			    title: Second changelog
			    products:
			      - product: kibana
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/kibana/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProductsFilter_FiltersCorrectly()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Kibana feature
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch-feature.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-kibana-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPrsFilter_FiltersCorrectly()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: First PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Second PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";
		// language=yaml
		var changelog3 =
			"""
			title: Third PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/300
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-first-pr.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-second-pr.yaml");
		var file3 = FileSystem.Path.Join(_changelogDir, "1755268150-third-pr.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, changelog3, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/elastic/elasticsearch/pull/100", "https://github.com/elastic/elasticsearch/pull/200"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-first-pr.yaml
			      checksum: {sha1}
			    type: feature
			    title: First PR
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-second-pr.yaml
			      checksum: {sha1}
			    type: feature
			    title: Second PR
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPrsFilter_MatchesFilenameDigitsWhenYamlPrsEmpty()
	{
		var changelog =
			"""
			title: Filename identity
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			""";

		var file = FileSystem.Path.Join(_changelogDir, "12345.yaml");
		await FileSystem.File.WriteAllTextAsync(file, changelog, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/elastic/elasticsearch/pull/12345"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 12345.yaml
			      checksum: {sha1}
			    type: feature
			    title: Filename identity
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPrsFilter_MatchesTimestampFileViaYamlPrs()
	{
		var changelog =
			"""
			title: Timestamp identity
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/12345
			""";

		var file = FileSystem.Path.Join(_changelogDir, "1735-foo.yaml");
		await FileSystem.File.WriteAllTextAsync(file, changelog, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/elastic/elasticsearch/pull/12345"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1735-foo.yaml
			      checksum: {sha1}
			    type: feature
			    title: Timestamp identity
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/12345"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithIssuesFilter_FiltersCorrectly()
	{
		// Arrange
		// language=yaml
		var changelog1 =
			"""
			title: First issue
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			issues:
			  - https://github.com/elastic/elasticsearch/issues/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Second issue
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			issues:
			  - https://github.com/elastic/elasticsearch/issues/200
			""";
		// language=yaml
		var changelog3 =
			"""
			title: Third issue
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			issues:
			  - https://github.com/elastic/elasticsearch/issues/300
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-first-issue.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-second-issue.yaml");
		var file3 = FileSystem.Path.Join(_changelogDir, "1755268150-third-issue.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, changelog3, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Issues = ["https://github.com/elastic/elasticsearch/issues/100", "https://github.com/elastic/elasticsearch/issues/200"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-first-issue.yaml
			      checksum: {sha1}
			    type: feature
			    title: First issue
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    issues:
			      - "https://github.com/elastic/elasticsearch/issues/100"
			  - file:
			      name: 1755268140-second-issue.yaml
			      checksum: {sha1}
			    type: feature
			    title: Second issue
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    issues:
			      - "https://github.com/elastic/elasticsearch/issues/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithOldPrFormat_StillMatchesWhenFilteringByPrs()
	{
		// Backward compat: changelog with legacy pr: (single string) should still match --prs filter
		// language=yaml
		var changelogWithOldFormat =
			"""
			title: Legacy PR changelog
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			pr: https://github.com/elastic/elasticsearch/pull/999
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-legacy-pr.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelogWithOldFormat, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/elastic/elasticsearch/pull/999"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-legacy-pr.yaml
			      checksum: {sha1}
			    type: feature
			    title: Legacy PR changelog
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/999"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPrsFilterAndUnmatchedPrs_EmitsWarnings()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: First PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-first-pr.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs =
			[
				"https://github.com/elastic/elasticsearch/pull/100",
				"https://github.com/elastic/elasticsearch/pull/200",
				"https://github.com/elastic/elasticsearch/pull/300"
			],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector.Warnings.Should().Be(2); // Two unmatched PRs
		Collector
			.Diagnostics
			.Should()
			.Contain(
				d => d.Severity == Severity.Warning && d.Message.Contains(
					"No changelog file found for PR: https://github.com/elastic/elasticsearch/pull/200"
				)
			);
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning  No changelog file found for PR: https://github.com/elastic/elasticsearch/pull/200
			warning  No changelog file found for PR: https://github.com/elastic/elasticsearch/pull/300
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_WithPrsFileFilter_FiltersCorrectly()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: First PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Second PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-first-pr.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-second-pr.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		// Create PRs file
		var prsFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(prsFile)!);
		// language=yaml
		var prsContent =
			"""
			https://github.com/elastic/elasticsearch/pull/100
			https://github.com/elastic/elasticsearch/pull/200
			""";
		await FileSystem.File.WriteAllTextAsync(prsFile, prsContent, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = [prsFile],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-first-pr.yaml
			      checksum: {sha1}
			    type: feature
			    title: First PR
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-second-pr.yaml
			      checksum: {sha1}
			    type: feature
			    title: Second PR
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPrNumberAndOwnerRepo_FiltersCorrectly()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: PR with number
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-pr-number.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["100"],
			Owner = "elastic",
			Repo = "elasticsearch",
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    repo: elasticsearch
			    owner: elastic
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-pr-number.yaml
			      checksum: {sha1}
			    type: feature
			    title: PR with number
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithShortPrFormat_FiltersCorrectly()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: PR with short format
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/133609
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-short-format.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["elastic/elasticsearch#133609"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-short-format.yaml
			      checksum: {sha1}
			    type: feature
			    title: PR with short format
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/133609"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithNoMatchingFiles_ReturnsError()
	{
		// Arrange

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("error {repo}/Guid_1 No YAML files found in directory");
	}

	[Test]
	public async Task BundleChangelogs_WithInvalidDirectory_ReturnsError()
	{
		// Arrange
		var invalidDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "nonexistent");

		var input = new BundleChangelogsArguments
		{
			Directory = invalidDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("error {repo}/Guid_1/nonexistent Directory does not exist");
	}

	[Test]
	public async Task BundleChangelogs_WithNoFilterOption_ReturnsError()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: First changelog
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Second changelog
			type: enhancement
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-first-changelog.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-second-changelog.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  At least one filter option must be specified: --all, --input-products, --prs, --issues, or --files"
			);
	}

	[Test]
	public async Task BundleChangelogs_WithMultipleFilterOptions_ReturnsError()
	{
		// Arrange

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Multiple filter options cannot be specified together. You specified: --all, --input-products. Please use only one filter option: --all, --input-products, --prs, --issues, or --files"
			);
	}

	[Test]
	public async Task BundleChangelogs_WithMultipleProducts_CreatesValidBundle()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Cloud serverless feature 1
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2025-12-02
			prs:
			  - https://github.com/elastic/cloud-serverless/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Cloud serverless feature 2
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2025-12-06
			prs:
			  - https://github.com/elastic/cloud-serverless/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-cloud-feature1.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-cloud-feature2.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts =
			[
				new ProductArgument { Product = "cloud-serverless", Target = "2025-12-02", Lifecycle = "*" },
				new ProductArgument { Product = "cloud-serverless", Target = "2025-12-06", Lifecycle = "*" }
			],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-12-02
			  - product: cloud-serverless
			    target: 2025-12-06
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-cloud-feature1.yaml
			      checksum: {sha1}
			    type: feature
			    title: Cloud serverless feature 1
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2025-12-02
			    prs:
			      - "https://github.com/elastic/cloud-serverless/pull/100"
			  - file:
			      name: 1755268140-cloud-feature2.yaml
			      checksum: {sha1}
			    type: feature
			    title: Cloud serverless feature 2
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2025-12-06
			    prs:
			      - "https://github.com/elastic/cloud-serverless/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithWildcardProductFilter_MatchesAllProducts()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Kibana feature
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch-feature.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-kibana-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts = [new ProductArgument { Product = "*", Target = "9.2.0", Lifecycle = "ga" }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-kibana-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Kibana feature
			    products:
			      - product: kibana
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/kibana/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithWildcardAllParts_EquivalentToAll()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Kibana feature
			type: feature
			products:
			  - product: kibana
			    target: 9.3.0
			    lifecycle: beta
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch-feature.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-kibana-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts = [new ProductArgument { Product = "*", Target = "*", Lifecycle = "*" }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			  - product: kibana
			    target: 9.3.0
			    lifecycle: beta
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-kibana-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Kibana feature
			    products:
			      - product: kibana
			        versions:
			          - 9.3.0
			        lifecycle: beta
			    prs:
			      - "https://github.com/elastic/kibana/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPrefixWildcardTarget_MatchesCorrectly()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch 9.3.0 feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Elasticsearch 9.3.1 feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.1
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";
		// language=yaml
		var changelog3 =
			"""
			title: Elasticsearch 9.2.0 feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/300
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-es-9.3.0.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-es-9.3.1.yaml");
		var file3 = FileSystem.Path.Join(_changelogDir, "1755268150-es-9.2.0.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, changelog3, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.3.*", Lifecycle = "*" }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			  - product: elasticsearch
			    target: 9.3.1
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-es-9.3.0.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch 9.3.0 feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-es-9.3.1.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch 9.3.1 feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.1
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithNonExistentFileAsPrs_ReturnsError()
	{
		// Arrange

		// Provide a non-existent file path - should return error since there are no other PRs
		var nonexistentFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "nonexistent.txt");
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = [nonexistentFile],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		// File doesn't exist and there are no other PRs, so should return error
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/nonexistent.txt File does not exist: {repo}/Guid_1/nonexistent.txt");
	}

	[Test]
	public async Task BundleChangelogs_WithUrlAsPrs_TreatsAsPrIdentifier()
	{
		// Arrange

		// language=yaml
		var changelog =
			"""
			title: Test PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/123
			""";
		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-test-pr.yaml");
		await FileSystem.File.WriteAllTextAsync(changelogFile, changelog, TestContext.Current!.Execution.CancellationToken);

		// Provide a URL - should be treated as a PR identifier, not a file path
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = ["https://github.com/elastic/elasticsearch/pull/123"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		// URL should be treated as PR identifier and match the changelog
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector.Warnings.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-test-pr.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test PR
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/123"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithNonExistentFileAndOtherPrs_EmitsWarning()
	{
		// Arrange

		// language=yaml
		var changelog =
			"""
			title: Test PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/123
			""";
		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-test-pr.yaml");
		await FileSystem.File.WriteAllTextAsync(changelogFile, changelog, TestContext.Current!.Execution.CancellationToken);

		// Provide a non-existent file path along with a valid PR - should emit warning for file but continue with PR
		var nonexistentFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "nonexistent.txt");
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = [nonexistentFile, "https://github.com/elastic/elasticsearch/pull/123"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		// Should succeed because we have a valid PR, but should emit warning for the non-existent file
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector.Warnings.Should().BeGreaterThan(0);
		// Check that we have a warning about the file not existing
		var fileWarning = Collector.Diagnostics.FirstOrDefault(d => d.Message.Contains("File does not exist, skipping"));
		fileWarning.Should().NotBeNull("Expected a warning about the non-existent file being skipped");

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-test-pr.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test PR
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/123"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithOutputProducts_OverridesChangelogProducts()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Kibana feature
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch-feature.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-kibana-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			OutputProducts =
			[
				new ProductArgument { Product = "cloud-serverless", Target = "2025-12-02", Lifecycle = "ga" },
				new ProductArgument { Product = "cloud-serverless", Target = "2025-12-06", Lifecycle = "beta" }
			],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Output products should override changelog products at the bundle level
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-12-02
			    lifecycle: ga
			  - product: cloud-serverless
			    target: 2025-12-06
			    lifecycle: beta
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-kibana-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Kibana feature
			    products:
			      - product: kibana
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/kibana/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithMultipleProducts_IncludesAllProducts()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Kibana feature
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";
		// language=yaml
		var changelog3 =
			"""
			title: Multi-product feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			  - product: kibana
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/300
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-kibana.yaml");
		var file3 = FileSystem.Path.Join(_changelogDir, "1755268150-multi-product.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, changelog3, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchSnapshot();
	}

	[Test]
	public async Task BundleChangelogs_WithInputProducts_IncludesLifecycleInProductsArray()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch GA feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Elasticsearch Beta feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: beta
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch-ga.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-elasticsearch-beta.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts =
			[
				new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" },
				new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "beta" }
			],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify lifecycle is included in products array (extracted from changelog entries, not filter)
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: beta
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-ga.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch GA feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-elasticsearch-beta.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch Beta feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: beta
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithOutputProducts_IncludesLifecycleInProductsArray()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			OutputProducts =
			[
				new ProductArgument { Product = "cloud-serverless", Target = "2025-12-02", Lifecycle = "ga" },
				new ProductArgument { Product = "cloud-serverless", Target = "2025-12-06", Lifecycle = "beta" }
			],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify lifecycle is included in products array from --output-products
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-12-02
			    lifecycle: ga
			  - product: cloud-serverless
			    target: 2025-12-06
			    lifecycle: beta
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_ExtractsLifecycleFromChangelogEntries()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch GA feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Elasticsearch Beta feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: beta
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch-ga.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-elasticsearch-beta.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify lifecycle is included in products array extracted from changelog entries
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: beta
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-ga.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch GA feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 1755268140-elasticsearch-beta.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch Beta feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: beta
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithInputProductsWildcardLifecycle_ExtractsActualLifecycleFromChangelogs()
	{
		// Arrange - Test the scenario where --input-products uses "*" for lifecycle,
		// but the actual lifecycle value should be extracted from the changelog entries

		// language=yaml
		var changelog1 =
			"""
			title: A new feature was added
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "*" }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify that the actual lifecycle value "ga" from the changelog is included in products array,
		// not the wildcard "*" from the filter
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: A new feature was added
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithMultipleTargets_WarningIncludesLifecycle()
	{
		// Arrange - Test that warning message includes lifecycle when multiple products
		// have the same target but different lifecycles

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch GA feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Elasticsearch Beta feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: beta
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";
		// language=yaml
		var changelog3 =
			"""
			title: Elasticsearch feature without lifecycle
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/300
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-elasticsearch-ga.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-elasticsearch-beta.yaml");
		var file3 = FileSystem.Path.Join(_changelogDir, "1755268150-elasticsearch-no-lifecycle.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, changelog3, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		// Verify warning message includes lifecycle values
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("warning  Product 'elasticsearch' has multiple targets in bundle: 9.2.0, 9.2.0 beta, 9.2.0 ga");
	}

	[Test]
	public async Task BundleChangelogs_CopiesChangelogContents()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Test feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			areas:
			  - Search
			description: This is a test feature
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-test-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-test-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    description: This is a test feature
			    areas:
			      - Search
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_PreservesSpecialCharactersInUtf8()
	{
		// Arrange - Create changelog with special characters that could be corrupted
		// These characters were reported as being corrupted to "&o0" and "*o0" in the original issue

		// language=yaml
		var changelog1 =
			"""
			title: Feature with special characters & symbols
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			description: |
			  This feature includes special characters:
			  - Ampersand: & symbol
			  - Asterisk: * symbol
			  - Other special chars: < > " ' / \
			  - Unicode: © ® ™ € £ ¥
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-special-chars.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, Encoding.UTF8, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, All = true, Output = outputPath };

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		// Read the bundle file with explicit UTF-8 encoding
		var bundleContent = await FileSystem.File.ReadAllTextAsync(
			input.Output,
			Encoding.UTF8,
			TestContext.Current!.Execution.CancellationToken
		);

		// Verify special characters are preserved correctly (not corrupted)
		// The original issue reported "&o0" and "*o0" corruption, so we verify the characters are correct
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-special-chars.yaml
			      checksum: {sha1}
			    type: feature
			    title: "Feature with special characters & symbols"
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    description: |-
			      This feature includes special characters:
			      - Ampersand: & symbol
			      - Asterisk: * symbol
			      - Other special chars: < > " ' / \
			      - Unicode: © ® ™ € £ ¥
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithDirectoryOutputPath_CreatesDefaultFilename()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Test feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-test-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		// Use a directory path with default filename (simulating command layer processing)
		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var outputPath = FileSystem.Path.Join(outputDir, "changelog-bundle.yaml");

		var input = new BundleChangelogsArguments { Directory = _changelogDir, All = true, Output = outputPath };

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileSystem.File.Exists(outputPath).Should().BeTrue("Output file should be created");

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-test-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithResolveAndMissingTitle_ReturnsError()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-test-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/1755268130-test-feature.yaml Changelog file is missing required field: title");
	}

	[Test]
	public async Task BundleChangelogs_WithResolveAndMissingType_ReturnsError()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Test feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-test-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/1755268130-test-feature.yaml Changelog file is missing required field: type");
	}

	[Test]
	public async Task BundleChangelogs_WithResolveAndMissingProducts_ReturnsError()
	{
		// Arrange

		// language=yaml
		var changelog1 = """
			title: Test feature
			type: feature
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-test-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/1755268130-test-feature.yaml Changelog file is missing required field: products");
	}

	[Test]
	public async Task BundleChangelogs_WithMultipleInvalidEntries_ReportsAllInOnePass()
	{
		// Arrange: one entry missing its title, another missing its products.
		// language=yaml
		var changelog1 =
			"""
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			""";

		// language=yaml
		var changelog2 = """
			title: Second feature
			type: feature
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-missing-title.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-missing-products.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert: both problems are reported in a single run instead of aborting on the first.
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error {repo}/Guid_1/1755268130-missing-title.yaml Changelog file is missing required field: title
			error {repo}/Guid_1/1755268140-missing-products.yaml Changelog file is missing required field: products
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_WithResolveAndInvalidProduct_ReturnsError()
	{
		// Arrange

		// language=yaml
		var changelog1 =
			"""
			title: Test feature
			type: feature
			products:
			  - target: 9.2.0
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-test-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/1755268130-test-feature.yaml Changelog file has product entry missing required field: product"
			);
	}

	[Test]
	public async Task BundleChangelogs_WithHideFeaturesOption_IncludesHideFeaturesInBundle()
	{
		// Arrange - Test that --hide-features option writes feature IDs to the bundle output

		// language=yaml
		var changelog1 =
			"""
			title: Feature with hidden flag
			type: feature
			feature-id: feature:hidden-api
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			HideFeatures = ["feature:hidden-api", "feature:another-hidden"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify that hide-features field is included in the bundle output
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			hide-features:
			  - "feature:hidden-api"
			  - "feature:another-hidden"
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Feature with hidden flag
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    feature-id: "feature:hidden-api"
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithoutHideFeaturesOption_OmitsHideFeaturesFieldInOutput()
	{
		// Arrange - Test that without --hide-features option, no hide-features field is written

		// language=yaml
		var changelog1 =
			"""
			title: Regular feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			// No HideFeatures
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify that hide-features field is NOT written when not specified
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Regular feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithHideFeaturesFromFile_IncludesHideFeaturesInBundle()
	{
		// Arrange - Test that --hide-features can read feature IDs from a file

		// language=yaml
		var changelog1 =
			"""
			title: Feature with hidden flag
			type: feature
			feature-id: feature:from-file
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		// Create feature IDs file
		var featureIdsFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "feature-ids.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(featureIdsFile)!);
		await FileSystem.File.WriteAllTextAsync(
			featureIdsFile,
			"feature:from-file\nfeature:another",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			HideFeatures = [featureIdsFile],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify that hide-features field contains feature IDs from the file
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			hide-features:
			  - "feature:from-file"
			  - "feature:another"
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Feature with hidden flag
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    feature-id: "feature:from-file"
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithRepoOption_IncludesRepoInBundleProducts()
	{
		// Arrange - Test that --repo option sets the repo field in the bundle output

		// language=yaml
		var changelog1 =
			"""
			title: Serverless feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2025-12-02
			prs:
			  - https://github.com/elastic/cloud/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-serverless-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Repo = "cloud", // Set repo to "cloud" - different from product ID "cloud-serverless"
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify that repo field is included in the bundle output
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-12-02
			    repo: cloud
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-serverless-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2025-12-02
			    prs:
			      - "https://github.com/elastic/cloud/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithoutRepoOption_UsesResolvedAuthoringRepoInOutput()
	{
		// Arrange - Test that without --repo option, the resolved authoring repo is written to the bundle
		var env = GithubRepositoryEnvironment("elastic/docs-builder");
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, env: env);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-es-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			// No --repo option
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify that the resolved authoring repo is written when not explicitly specified
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    repo: docs-builder
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-es-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithBundleLevelRepoConfig_UsesConfigRepoWhenOptionNotSpecified()
	{
		// Arrange - bundle.repo in config is used when --repo is not provided on the CLI

		// language=yaml
		var configContent = """
			bundle:
			  repo: cloud
			  owner: elastic
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Serverless feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2025-06-01
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/cloud/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-serverless-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath
			// No --repo or --owner: should be picked up from bundle config
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-06-01
			    lifecycle: ga
			    repo: cloud
			    owner: elastic
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-serverless-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2025-06-01
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/cloud/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithRepoOptionAndBundleLevelConfig_CliOptionTakesPrecedence()
	{
		// Arrange - explicit --repo overrides bundle.repo in config

		// language=yaml
		var configContent = """
			bundle:
			  repo: wrong-repo
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Serverless feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2025-06-01
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/cloud/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-serverless-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath,
			Repo = "cloud" // explicit CLI --repo should win over bundle.repo: wrong-repo
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-06-01
			    lifecycle: ga
			    repo: cloud
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-serverless-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2025-06-01
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/cloud/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithOutputProductsAndRepo_IncludesRepoInAllProducts()
	{
		// Arrange - Test that --repo option works with --output-products

		// language=yaml
		var changelog1 =
			"""
			title: Feature for serverless
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - https://github.com/elastic/cloud/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Repo = "cloud",
			OutputProducts =
			[
				new ProductArgument { Product = "cloud-serverless", Target = "2025-12-02", Lifecycle = "ga" },
				new ProductArgument { Product = "elasticsearch-serverless", Target = "2025-12-02", Lifecycle = "ga" }
			],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		// Verify that repo field is included for all products
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-12-02
			    lifecycle: ga
			    repo: cloud
			  - product: elasticsearch-serverless
			    target: 2025-12-02
			    lifecycle: ga
			    repo: cloud
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Feature for serverless
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			    prs:
			      - "https://github.com/elastic/cloud/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithConfigOutputDirectory_WhenOutputNotSpecified_UsesConfigOutputDirectory()
	{
		// Arrange - When --output is not specified, use bundle.output_directory from config if set

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		// language=yaml
		var configContent =
			$"""
			bundle:
			  directory: "{_changelogDir.Replace("\\", "/")}"
			  output_directory: "{outputDir.Replace("\\", "/")}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "config-output-dir", "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Test feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments { Directory = _changelogDir, Config = configPath, Output = null, All = true };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed. Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var expectedOutputPath = FileSystem.Path.Join(outputDir, "changelog-bundle.yaml");
		FileSystem.File.Exists(expectedOutputPath).Should().BeTrue("Bundle should be created in config output_directory");

		var bundleContent = await FileSystem.File.ReadAllTextAsync(expectedOutputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithConfigDirectory_WhenDirectoryNotSpecified_UsesConfigDirectory()
	{
		// Arrange - When --directory is not specified (null), use bundle.directory from config if set

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		// language=yaml
		var configContent =
			$"""
			bundle:
			  directory: "{_changelogDir.Replace("\\", "/")}"
			  output_directory: "{outputDir.Replace("\\", "/")}"
			  use_local_changelogs: true
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "config-dir", "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Test feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments { Directory = null, Config = configPath, Output = null, All = true };

		// Act - Directory not specified, so ApplyConfigDefaults uses config.Bundle.Directory
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed. Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var expectedOutputPath = FileSystem.Path.Join(outputDir, "changelog-bundle.yaml");
		FileSystem.File.Exists(expectedOutputPath).Should().BeTrue("Bundle should use config directory and output_directory");

		var bundleContent = await FileSystem.File.ReadAllTextAsync(expectedOutputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithExplicitDirectory_OverridesConfigDirectory()
	{
		// Arrange - config has directory pointing elsewhere, but CLI passes --directory explicitly.
		// The explicit CLI value must win (e.g. --directory . when cwd has changelogs).

		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(configDir);
		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		// language=yaml
		var configContent =
			$"""
			bundle:
			  directory: "{configDir.Replace("\\", "/")}"
			  output_directory: "{outputDir.Replace("\\", "/")}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "config-dir-override", "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Test feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Config = configPath,
			Output = FileSystem.Path.Join(outputDir, "bundle.yaml"),
			All = true
		};

		// Act - Explicit Directory overrides config.Bundle.Directory
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - used _changelogDir (CLI), not configDir (config)
		result.Should().BeTrue(
			$"Expected bundling to succeed. Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfileHideFeatures_IncludesHideFeaturesInBundle()
	{
		// Arrange - Test that hide_features in a profile config are written to the bundle output

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      hide_features:
			        - feature:profile-hidden
			        - feature:another-profile-hidden
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			feature-id: feature:profile-hidden
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		// Find the output file
		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty("Expected an output file to be created");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		// Verify that hide-features from the profile are written to the bundle
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			hide-features:
			  - "feature:profile-hidden"
			  - "feature:another-profile-hidden"
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    feature-id: "feature:profile-hidden"
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_OnlyProfileHideFeaturesAreUsed()
	{
		// Arrange - In profile mode, only hide_features from the profile config are written to the bundle.
		// Any HideFeatures passed directly to the service are ignored (the CLI now rejects --hide-features
		// in profile mode, so this combination is not reachable from the command layer).

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      hide_features:
			        - feature:from-profile
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "config2", "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		// Find the output file
		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty("Expected an output file to be created");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		// Verify that only the profile hide-features are present
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			hide-features:
			  - "feature:from-profile"
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfileMultipleHideFeatures_AllProfileFeaturesArePresent()
	{
		// Arrange - All hide_features from the profile are written to the bundle

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      hide_features:
			        - feature:profile-one
			        - feature:profile-two
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, "config3", "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty("Expected an output file to be created");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			hide-features:
			  - "feature:profile-one"
			  - "feature:profile-two"
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithComments_ProducesNormalizedChecksum()
	{
		// Arrange - File with comment headers should produce a normalized checksum
		// (i.e. comments are stripped before hashing)

		// language=yaml
		var changelogWithComments =
			"""
			# This is a comment header generated by changelog add
			# PR: https://github.com/elastic/elasticsearch/pull/100
			title: Feature with comments
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		// language=yaml
		var changelogWithoutComments =
			"""
			title: Feature with comments
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-with-comments.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelogWithComments, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(input.Output, TestContext.Current!.Execution.CancellationToken);

		// The checksum in the bundle should be the normalized hash (comments stripped)
		var expectedChecksum = ComputeSha1(changelogWithComments);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-with-comments.yaml
			      checksum: {sha1}
			    type: feature
			    title: Feature with comments
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);

		// Both versions of the content should produce the same checksum (comments are normalized away)
		var checksumFromCommented = ComputeSha1(changelogWithComments);
		var checksumFromUncommented = ComputeSha1(changelogWithoutComments);
		checksumFromCommented.Should().Be(checksumFromUncommented, "checksums should be identical regardless of comments");
	}

	[Test]
	public async Task BundleChangelogs_WithAndWithoutComments_ProduceSameChecksum()
	{
		// Arrange - Two separate bundles, one with and one without comments,
		// should store the same checksum for semantically identical content

		// language=yaml
		var changelogWithComments =
			"""
			# Auto-generated by changelog add
			# Do not edit this comment block
			title: Shared feature
			type: enhancement
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/500
			""";

		// language=yaml
		var changelogWithoutComments =
			"""
			title: Shared feature
			type: enhancement
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/500
			""";

		// Bundle with comments
		var dir1 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir1);
		var file1 = FileSystem.Path.Join(dir1, "1755268130-shared.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelogWithComments, TestContext.Current!.Execution.CancellationToken);

		var output1 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle1.yaml");
		var result1 = await Service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments { Directory = dir1, All = true, Output = output1 },
			TestContext.Current!.Execution.CancellationToken
		);

		// Bundle without comments
		var dir2 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir2);
		var file2 = FileSystem.Path.Join(dir2, "1755268130-shared.yaml");
		await FileSystem.File.WriteAllTextAsync(file2, changelogWithoutComments, TestContext.Current!.Execution.CancellationToken);

		var output2 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle2.yaml");
		var result2 = await Service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments { Directory = dir2, All = true, Output = output2 },
			TestContext.Current!.Execution.CancellationToken
		);

		// Assert
		result1.Should().BeTrue();
		result2.Should().BeTrue();

		var bundle1 = await FileSystem.File.ReadAllTextAsync(output1, TestContext.Current!.Execution.CancellationToken);
		var bundle2 = await FileSystem.File.ReadAllTextAsync(output2, TestContext.Current!.Execution.CancellationToken);

		// Extract checksum values from both bundles
		var checksum1 = ExtractChecksum(bundle1);
		var checksum2 = ExtractChecksum(bundle2);

		checksum1.Should().Be(checksum2, "bundles from files with and without comments should have the same normalized checksum");
	}

	[Test]
	public async Task BundleChangelogs_WithDifferentData_ProducesDifferentChecksum()
	{
		// Arrange - Files with actually different data should produce different checksums

		// language=yaml
		var changelog1 =
			"""
			title: Feature A
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		// language=yaml
		var changelog2 =
			"""
			title: Feature B
			type: enhancement
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";

		// Bundle first file
		var dir1 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir1);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(dir1, "1755268130-a.yaml"),
			changelog1,
			TestContext.Current!.Execution.CancellationToken
		);

		var output1 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle1.yaml");
		await Service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments { Directory = dir1, All = true, Output = output1 },
			TestContext.Current!.Execution.CancellationToken
		);

		// Bundle second file
		var dir2 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir2);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(dir2, "1755268130-b.yaml"),
			changelog2,
			TestContext.Current!.Execution.CancellationToken
		);

		var output2 = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle2.yaml");
		await Service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments { Directory = dir2, All = true, Output = output2 },
			TestContext.Current!.Execution.CancellationToken
		);

		// Assert
		var bundle1 = await FileSystem.File.ReadAllTextAsync(output1, TestContext.Current!.Execution.CancellationToken);
		var bundle2 = await FileSystem.File.ReadAllTextAsync(output2, TestContext.Current!.Execution.CancellationToken);

		var checksum1 = ExtractChecksum(bundle1);
		var checksum2 = ExtractChecksum(bundle2);

		checksum1.Should().NotBe(checksum2, "files with different data should produce different checksums");
	}

	[Test]
	public async Task AmendBundle_WithComments_ProducesNormalizedChecksum()
	{
		// Arrange - Amend service should also use normalized checksums

		// Create a base bundle file
		var bundleDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(bundleDir);

		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		// language=yaml
		var bundleContent =
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			entries: []
			""";
		await FileSystem.File.WriteAllTextAsync(bundleFile, bundleContent, TestContext.Current!.Execution.CancellationToken);

		// Create a changelog file with comments
		var changelogDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(changelogDir);

		// language=yaml
		var changelogWithComments =
			"""
			# Auto-generated comment
			title: Resolved amend feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";

		var changelogFile = FileSystem.Path.Join(changelogDir, "1755268140-resolved-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(changelogFile, changelogWithComments, TestContext.Current!.Execution.CancellationToken);

		var amendService = new ChangelogBundleAmendService(
			LoggerFactory,
			FileSystem,
			bundleFetcher: new Elastic.Documentation.Configuration.ReleaseNotes.CdnChangelogFetcher(
				LoggerFactory,
				FileSystem,
				StubBundleRegistryHandler.Listing("bundle.yaml", "elasticsearch-9.3.0.yaml", "9.3.0.yaml")
			)
		);

		var amendInput = new AmendBundleArguments { BundlePath = bundleFile, AddFiles = [changelogFile] };

		// Act
		var result = await amendService.AmendBundle(Collector, amendInput, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		// Read the amend file
		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundleFile);
		amendFiles.Should().HaveCount(1);

		var amendContent = await FileSystem.File.ReadAllTextAsync(amendFiles[0], TestContext.Current!.Execution.CancellationToken);

		// The checksum should be the normalized hash
		var expectedChecksum = ComputeSha1(changelogWithComments);
		amendContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			entries:
			  - file:
			      name: 1755268140-resolved-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Resolved amend feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_OutputProducts_OverridesProductsArray()
	{
		// Arrange - output_products overrides the products array written to the bundle.
		// The profile uses a wildcard lifecycle to match any changelog for the given version,
		// while output_products pins the lifecycle advertised in the bundle output to "ga".

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} *"
			      output_products: "elasticsearch {version} ga"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: preview
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty("Expected an output file to be created");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		// output_products overrides: the products array in the bundle output should have lifecycle: ga
		// even though the matched changelog has lifecycle: preview
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: preview
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_MalformedOutputProducts_EmitsError()
	{
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} *"
			      output_products: "elasticsearch {version} ga extra-token"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.WithoutAmbient()
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error  Profile 'es-release': bundle.output_products could not be parsed: Each product entry must have at most three space-separated fields (product, target, lifecycle). Too many values in segment: 'elasticsearch 9.2.0 ga extra-token'.
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_MalformedProductsPattern_EmitsError()
	{
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} ga extra bad"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Profile 'es-release': Each product entry must have at most three space-separated fields (product, target, lifecycle). Too many values in segment: 'elasticsearch 9.2.0 ga extra bad'."
			);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_DateVersionAndLifecyclePlaceholder_WritesGaLifecycle()
	{
		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    serverless-release:
			      output_products: "cloud-serverless {version} {lifecycle}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Serverless feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2026-07-21
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-serverless-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var prListPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(prListPath)!);
		await FileSystem.File.WriteAllTextAsync(
			prListPath,
			"https://github.com/elastic/kibana/pull/100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "serverless-release",
			ProfileArgument = "2026-07-21",
			ProfileReport = prListPath,
			Config = configPath,
			OutputDirectory = outputDir
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty("Expected an output file to be created");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2026-07-21
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-serverless-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2026-07-21
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/kibana/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_RepoAndOwner_WritesValuesToProductEntries()
	{
		// Arrange - repo and owner in the profile are written to each product entry in the bundle.
		// Note: date-based versions like "2025-06-01" contain dashes that InferLifecycle treats as
		// a semver prerelease, so we use a wildcard lifecycle in the products pattern to match any
		// lifecycle value present in the changelog files.

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    serverless-release:
			      products: "cloud-serverless {version} *"
			      repo: cloud
			      owner: elastic
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Serverless feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2025-06-01
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/cloud/pull/200
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-serverless-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "serverless-release",
			ProfileArgument = "2025-06-01",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty("Expected an output file to be created");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2025-06-01
			    lifecycle: ga
			    repo: cloud
			    owner: elastic
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-serverless-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2025-06-01
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/cloud/pull/200"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_BundleLevelRepo_AppliesWhenProfileOmitsRepo()
	{
		// Arrange - repo is set at bundle level, not in the profile; profile should inherit it

		// language=yaml
		var configContent =
			"""
			bundle:
			  repo: elasticsearch
			  owner: elastic
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty();
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			    repo: elasticsearch
			    owner: elastic
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_ServerlessProfile_WritesAuthoringRepoNotCatalogRepository()
	{
		// products.yml maps cloud-serverless → repository: cloud (docs catalog). The bundle must
		// still stamp the authoring checkout (elasticsearch) for PR/issue defaults.
		var versions = ConfigurationContext.Catalog.VersioningSystems;
		var cloudServerless = new Product
		{
			Id = "cloud-serverless",
			DisplayName = "Elastic Cloud Serverless",
			VersioningSystem = versions.GetVersioningSystem(VersioningSystemId.Stack),
			Repository = "cloud"
		};
		var productsConfiguration = new ProductCatalog
		{
			Products = new Dictionary<string, Product> { ["cloud-serverless"] = cloudServerless }.ToFrozenDictionary()
		};
		var catalogContext = new ConfigurationContext
		{
			Endpoints = ConfigurationContext.Endpoints,
			ConfigurationFileProvider = ConfigurationContext.ConfigurationFileProvider,
			Catalog = new GlobalCatalog(versions, productsConfiguration, ConfigurationContext.Catalog.LegacyUrlMappings),
			SearchTuning = ConfigurationContext.SearchTuning,
		};
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, catalogContext);

		// language=yaml
		var configContent =
			"""
			bundle:
			  repo: elasticsearch
			  owner: elastic
			  profiles:
			    serverless-release:
			      products: "cloud-serverless {version} *"
			      output_products: "cloud-serverless {version}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Serverless feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2026-09-08
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/158340
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "158340.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "serverless-release",
			ProfileArgument = "2026-09-08",
			Config = configPath,
			OutputDirectory = outputDir
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty();
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2026-09-08
			    repo: elasticsearch
			    owner: elastic
			release-date: {today}
			entries:
			  - file:
			      name: 158340.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2026-09-08
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/158340"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_ProfileRepoOverridesBundleRepo()
	{
		// Arrange - both bundle-level and profile-level repo are set; profile-level wins

		// language=yaml
		var configContent =
			"""
			bundle:
			  repo: wrong-repo
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      repo: elasticsearch
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty();
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			    repo: elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_NoRepoOwner_UsesResolvedAuthoringRepoFallback()
	{
		// Arrange - when profile has no repo/owner, the bundle still resolves the authoring repo
		// while leaving owner unset.
		var env = GithubRepositoryEnvironment("elastic/docs-builder");
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext, env: env);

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

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		// Act
		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert — succeeds without error; resolved authoring repo is written to products
		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty("Expected an output file to be created");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			    repo: docs-builder
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_OmittedRepoOwner_DescriptionUsesResolvedCheckout()
	{
		var env = GithubRepositoryEnvironment("elastic/elasticsearch");
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext, env: env);

		// language=yaml
		var configContent =
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      description: "Release from {owner}/{repo}"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268131-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty();
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);

		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			    repo: elasticsearch
			description: Release from elastic/elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: 1755268131-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfileMode_MissingConfig_ReturnsErrorWithAdvice()
	{
		// Arrange - no config file exists at ./changelog.yml or ./docs/changelog.yml.
		// Use a fresh MockFileSystem with a known CWD so discovery returns no results.
		var cwdFs = new System.IO.Abstractions.TestingHelpers.MockFileSystem(null, currentDirectory: "/empty-project");
		cwdFs.Directory.CreateDirectory("/empty-project");
		var service = new ChangelogBundlingService(LoggerFactory, ChangelogFileSystem.FromWorkingDirectory(cwdFs), ConfigurationContext);

		var input = new BundleChangelogsArguments
		{
			Profile = "es-release",
			ProfileArgument = "9.2.0"
			// Config intentionally omitted — triggers CWD discovery
		};

		// Act
		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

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
	public async Task BundleChangelogs_WithProfileMode_ConfigAtCurrentDir_LoadsSuccessfully()
	{
		// Arrange - changelog.yml is at ./changelog.yml (in the current working directory)
		var root = Paths.WorkingDirectoryRoot.FullName;
		var cwdFs = new System.IO.Abstractions.TestingHelpers.MockFileSystem(null, currentDirectory: root);
		cwdFs.Directory.CreateDirectory(root);
		cwdFs.Directory.CreateDirectory(Path.Join(root, "changelogs"));
		cwdFs.Directory.CreateDirectory(Path.Join(root, "output"));

		// language=yaml
		var configContent =
			$$"""
			bundle:
			  directory: {{Path.Join(root, "changelogs")}}
			  use_local_changelogs: true
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			""";
		await cwdFs.File.WriteAllTextAsync(
			Path.Join(root, "changelog.yml"),
			configContent,
			TestContext.Current!.Execution.CancellationToken
		);

		// language=yaml
		var changelogContent =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		await cwdFs.File.WriteAllTextAsync(
			Path.Join(root, "changelogs/1755268130-feature.yaml"),
			changelogContent,
			TestContext.Current!.Execution.CancellationToken
		);

		var service = new ChangelogBundlingService(LoggerFactory, ChangelogFileSystem.FromWorkingDirectory(cwdFs), ConfigurationContext);

		var input = new BundleChangelogsArguments
		{
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			OutputDirectory = Path.Join(root, "output")
			// Config intentionally omitted — should discover changelog.yml in CWD
		};

		// Act
		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed. Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		cwdFs
			.Directory
			.GetFiles(Path.Join(root, "output"), "*.yaml", System.IO.SearchOption.AllDirectories)
			.Should()
			.NotBeEmpty("Expected output file to be created");
	}

	[Test]
	public async Task BundleChangelogs_WithProfileMode_ConfigAtDocsSubdir_LoadsSuccessfully()
	{
		// Arrange - changelog.yml is at ./docs/changelog.yml (the second discovery candidate)
		var root = Paths.WorkingDirectoryRoot.FullName;
		var cwdFs = new System.IO.Abstractions.TestingHelpers.MockFileSystem(null, currentDirectory: root);
		cwdFs.Directory.CreateDirectory(root);
		cwdFs.Directory.CreateDirectory(Path.Join(root, "docs"));
		cwdFs.Directory.CreateDirectory(Path.Join(root, "changelogs"));
		cwdFs.Directory.CreateDirectory(Path.Join(root, "output"));

		// language=yaml
		var configContent =
			$$"""
			bundle:
			  directory: {{Path.Join(root, "changelogs")}}
			  use_local_changelogs: true
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			""";
		// Config is in docs/ subdir, not in CWD directly
		await cwdFs.File.WriteAllTextAsync(
			Path.Join(root, "docs/changelog.yml"),
			configContent,
			TestContext.Current!.Execution.CancellationToken
		);

		// language=yaml
		var changelogContent =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		await cwdFs.File.WriteAllTextAsync(
			Path.Join(root, "changelogs/1755268130-feature.yaml"),
			changelogContent,
			TestContext.Current!.Execution.CancellationToken
		);

		var service = new ChangelogBundlingService(LoggerFactory, ChangelogFileSystem.FromWorkingDirectory(cwdFs), ConfigurationContext);

		var input = new BundleChangelogsArguments
		{
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			OutputDirectory = Path.Join(root, "output")
			// Config intentionally omitted — should discover docs/changelog.yml in CWD
		};

		// Act
		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue(
			$"Expected bundling to succeed. Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		cwdFs
			.Directory
			.GetFiles(Path.Join(root, "output"), "*.yaml", System.IO.SearchOption.AllDirectories)
			.Should()
			.NotBeEmpty("Expected output file to be created");
	}

	// ─── Phase 3: URL list file and combined version+report ─────────────────────────────

	[Test]
	public async Task BundleChangelogs_WithProfile_UrlListFile_PrUrls_FiltersCorrectly()
	{
		// Arrange - profile argument is a text file containing fully-qualified PR URLs
		var configContent =
			$"""
			bundle:
			  directory: {_changelogDir}
			  use_local_changelogs: true
			  profiles:
			    release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Matched PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Unmatched PR
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/999
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-matched.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-unmatched.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/elasticsearch/pull/100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		// URL-list invocations have no version, so the default changelog-bundle.yaml naming applies
		// in bundle.directory (the fallback for output_directory).
		var expectedOutputPath = FileSystem.Path.Join(_changelogDir, "changelog-bundle.yaml");

		var input = new BundleChangelogsArguments { Config = configPath, Profile = "release", ProfileArgument = urlFile };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(expectedOutputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-matched.yaml
			      checksum: {sha1}
			    type: feature
			    title: Matched PR
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_UrlListFile_IssueUrls_FiltersCorrectly()
	{
		// Arrange - profile argument is a text file containing fully-qualified issue URLs
		var configContent =
			$"""
			bundle:
			  directory: {_changelogDir}
			  use_local_changelogs: true
			  profiles:
			    release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Matched Issue
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			issues:
			  - https://github.com/elastic/elasticsearch/issues/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Unmatched Issue
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			issues:
			  - https://github.com/elastic/elasticsearch/issues/999
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-matched.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-unmatched.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "issues.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/elasticsearch/issues/100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		// URL-list invocations have no version, so the default changelog-bundle.yaml naming applies
		// in bundle.directory (the fallback for output_directory).
		var expectedOutputPath = FileSystem.Path.Join(_changelogDir, "changelog-bundle.yaml");

		var input = new BundleChangelogsArguments { Config = configPath, Profile = "release", ProfileArgument = urlFile };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(expectedOutputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-matched.yaml
			      checksum: {sha1}
			    type: feature
			    title: Matched Issue
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    issues:
			      - "https://github.com/elastic/elasticsearch/issues/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_UrlListFile_Numbers_ReturnsError()
	{
		// Arrange - file contains bare PR numbers (not fully-qualified URLs)
		var configContent = """
			bundle:
			  profiles:
			    release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(
			changelogFile,
			"""
			title: Feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(urlFile, "100\n200\n", TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Config = configPath,
			Profile = "release",
			ProfileArgument = urlFile
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("Should fail when file contains bare numbers");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/prs.txt File must contain fully-qualified GitHub URLs (e.g. https://github.com/owner/repo/pull/123) or changelog YAML paths (.yaml/.yml). Numbers and short forms are not allowed. Found: 100"
			);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_UrlListFile_MixedPrsAndIssues_ReturnsError()
	{
		// Arrange - file contains both PR and issue URLs
		var configContent = """
			bundle:
			  profiles:
			    release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(
			changelogFile,
			"""
			title: Feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "mixed.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/elasticsearch/pull/100\nhttps://github.com/elastic/elasticsearch/issues/200\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Config = configPath,
			Profile = "release",
			ProfileArgument = urlFile
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("Should fail when file mixes PR and issue URLs");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/mixed.txt File must contain only pull request URLs or only issue URLs, not a mix.");
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_CombinedVersionAndReport_SubstitutesVersionCorrectly()
	{
		// Arrange - version + report: version used for {version} substitution; report used for PR filter
		var configContent =
			"""
			bundle:
			  profiles:
			    serverless-release:
			      output_products: "cloud-serverless {version}"
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Serverless Feb feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2026-02-01
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/cloud/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Unmatched PR
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2026-02-02
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/cloud/pull/999
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-feb.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-other.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/cloud/pull/100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Config = configPath,
			Profile = "serverless-release",
			ProfileArgument = "2026-02", // version string
			ProfileReport = urlFile, // URL list file (Phase 3.4)
			OutputDirectory = outputDir
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty();

		// Output file name should use the version (not "unknown")
		outputFiles[0].Should().Contain("2026-02", "Output file path should contain the version string");

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);
		// Only the matched PR should be bundled
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2026-02
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feb.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless Feb feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2026-02-01
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/cloud/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_CombinedVersion_ReportArgLooksLikeVersion_ReturnsError()
	{
		// If the first profile arg looks like a report but a second arg is also provided, error
		var configContent = """
			bundle:
			  profiles:
			    serverless-release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// A "fake" HTML file to act as the profile arg (simulating user accidentally reversing the order)
		var reportFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "report.html");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(reportFile)!);
		await FileSystem.File.WriteAllTextAsync(reportFile, "<html></html>", TestContext.Current!.Execution.CancellationToken);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/cloud/pull/100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		// Act: profileArg is a file (should be version), profileReport is a URL file — report arg and version arg are swapped
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Config = configPath,
			Profile = "serverless-release",
			ProfileArgument = reportFile, // wrong — this looks like a file, should be a version
			ProfileReport = urlFile
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("Should fail when first arg looks like a report");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  When two arguments are provided, the first must be a version string and the second must be a promotion report or URL list file. '{repo}/Guid_1/report.html' looks like a report path or URL. Did you mean: serverless-release <version> {repo}/Guid_1/report.html?"
			);
	}

	[Test]
	public async Task BundleChangelogs_WithProfile_CombinedVersion_ProfileHasProducts_ReturnsError()
	{
		// A profile with a products pattern cannot also use a report/URL-file filter
		var configContent =
			"""
			bundle:
			  profiles:
			    release:
			      products: "elasticsearch 9.2.0 ga"
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var urlFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(urlFile)!);
		await FileSystem.File.WriteAllTextAsync(
			urlFile,
			"https://github.com/elastic/elasticsearch/pull/100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Config = configPath,
			Profile = "release",
			ProfileArgument = "9.2.0",
			ProfileReport = urlFile
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse("Should fail when profile has products pattern and a report is also provided");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Profile 'release' has a 'products' pattern configured. A promotion report, URL list file, or path list file cannot be combined with a products pattern filter."
			);
	}

	// ─── Phase 4: --report option (option-based mode) ─────────────────────────────────

	[Test]
	public async Task BundleChangelogs_WithReportOption_ParsesPromotionReportAndFilters()
	{
		// Arrange - option-based mode with --report pointing to an HTML-like file
		var htmlReportContent =
			"""
			<html><body>
			  <a href="https://github.com/elastic/elasticsearch/pull/100">PR #100</a>
			  <a href="https://github.com/elastic/elasticsearch/pull/200">PR #200</a>
			</body></html>
			""";
		var reportFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "report.html");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(reportFile)!);
		await FileSystem.File.WriteAllTextAsync(reportFile, htmlReportContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var changelog1 =
			"""
			title: Matched PR 100
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var changelog2 =
			"""
			title: Unmatched PR 999
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/999
			""";

		var file1 = FileSystem.Path.Join(_changelogDir, "1755268130-matched.yaml");
		var file2 = FileSystem.Path.Join(_changelogDir, "1755268140-unmatched.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, changelog1, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, changelog2, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = _changelogDir, Report = reportFile, Output = outputPath };

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-matched.yaml
			      checksum: {sha1}
			    type: feature
			    title: Matched PR 100
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithReportOption_FileNotFound_ReturnsError()
	{
		var input = new BundleChangelogsArguments { Directory = _changelogDir, Report = "/nonexistent/path/report.html" };

		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse("Should fail when report file does not exist");
		Collector.Errors.Should().BeGreaterThan(0);
	}

	// ─── Phase 4.2: --prs and --issues file URL validation ───────────────────────────

	[Test]
	public async Task BundleChangelogs_WithPrsFile_ContainingNumbers_ReturnsError()
	{
		// Arrange - prs file contains bare numbers (not fully-qualified URLs)
		var prsFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(prsFile)!);
		await FileSystem.File.WriteAllTextAsync(prsFile, "100\n200\n", TestContext.Current!.Execution.CancellationToken);

		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(
			changelogFile,
			"""
			title: Feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Prs = [prsFile],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("Should fail when prs file contains bare numbers");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/prs.txt File must contain fully-qualified GitHub URLs (e.g. https://github.com/owner/repo/pull/123). Numbers and short forms are not allowed. Found: 100"
			);
	}

	[Test]
	public async Task BundleChangelogs_WithIssuesFile_ContainingShortForms_ReturnsError()
	{
		// Arrange - issues file contains short forms (not fully-qualified URLs)
		var issuesFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "issues.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(issuesFile)!);
		await FileSystem.File.WriteAllTextAsync(
			issuesFile,
			"elastic/elasticsearch#100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(
			changelogFile,
			"""
			title: Feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			issues:
			  - https://github.com/elastic/elasticsearch/issues/100
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Issues = [issuesFile],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("Should fail when issues file contains short forms");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/issues.txt File must contain fully-qualified GitHub URLs (e.g. https://github.com/owner/repo/issues/123). Numbers and short forms are not allowed. Found: elastic/elasticsearch#100"
			);
	}

	[Test]
	public async Task BundleChangelogs_WithPrsFile_ContainingValidUrls_FiltersCorrectly()
	{
		// Verify that a prs file with valid fully-qualified URLs still works correctly
		var prsFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "prs.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(prsFile)!);
		await FileSystem.File.WriteAllTextAsync(
			prsFile,
			"https://github.com/elastic/elasticsearch/pull/100\n",
			TestContext.Current!.Execution.CancellationToken
		);

		// language=yaml
		var changelog =
			"""
			title: Matched Feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		var file = FileSystem.Path.Join(_changelogDir, "1755268130-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file, changelog, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = _changelogDir, Prs = [prsFile], Output = outputPath };

		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task BundleChangelogs_WithRulesBundleExclude_ExcludesMatchingProducts()
	{
		// Arrange
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    exclude_products: cloud-hosted
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var elasticsearchChangelog =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var cloudChangelog =
			"""
			title: Cloud feature
			type: feature
			products:
			  - product: cloud-hosted
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/cloud-hosted/pull/200
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-elasticsearch-feature.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268140-cloud-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, elasticsearchChangelog, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, cloudChangelog, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
		// Verify warning was emitted for the excluded entry
		Logged.Should().Contain(l => l.Contains("global product filter, exclude"));
	}

	[Test]
	public async Task BundleChangelogs_WithRulesBundleInclude_IncludesOnlyMatchingProducts()
	{
		// Arrange
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    include_products: elasticsearch
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var elasticsearchChangelog =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/300
			""";
		// language=yaml
		var kibanaChangelog =
			"""
			title: Kibana feature
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/400
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-elasticsearch-feature.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268140-kibana-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, elasticsearchChangelog, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, kibanaChangelog, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/300"
			"""
		);
		Logged.Should().Contain(l => l.Contains("global product filter, include"));
	}

	[Test]
	public async Task BundleChangelogs_WithAllFilter_AppliesRulesBundle()
	{
		// Arrange - rules.bundle applies to --all primary filter too
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    exclude_products: kibana
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var elasticsearchChangelog =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/500
			""";
		// language=yaml
		var kibanaChangelog =
			"""
			title: Kibana feature
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/600
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-elasticsearch-feature.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268140-kibana-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, elasticsearchChangelog, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, kibanaChangelog, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-elasticsearch-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/500"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithGlobalExcludeProductsMatchConjunction_ExcludesOnlyWhenAllListedProductsOnEntry()
	{
		var configContent =
			"""
			rules:
			  bundle:
			    exclude_products:
			      - elasticsearch
			      - kibana
			    match_products: conjunction
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var kibanaOnly =
			"""
			title: Kibana only
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/100
			""";
		var esAndKibana =
			"""
			title: Elasticsearch and Kibana
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/200
			""";
		var changelogDir = CreateChangelogDir();
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "1755268001-kibana-only.yaml"),
			kibanaOnly,
			TestContext.Current!.Execution.CancellationToken
		);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "1755268002-es-kibana.yaml"),
			esAndKibana,
			TestContext.Current!.Execution.CancellationToken
		);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268001-kibana-only.yaml
			      checksum: {sha1}
			    type: feature
			    title: Kibana only
			    products:
			      - product: kibana
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/kibana/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithGlobalIncludeProductsMatchConjunction_RequiresAllListedProductsOnEntry()
	{
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - elasticsearch
			      - security
			    match_products: conjunction
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var esOnly =
			"""
			title: ES only
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/400
			""";
		var esSec =
			"""
			title: ES and security
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			  - product: security
			    target: 9.2.0
			prs:
			  - https://github.com/elastic/elasticsearch/pull/500
			""";

		var changelogDir = CreateChangelogDir();
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "1755268011-es-only.yaml"),
			esOnly,
			TestContext.Current!.Execution.CancellationToken
		);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "1755268012-es-sec.yaml"),
			esSec,
			TestContext.Current!.Execution.CancellationToken
		);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			  - product: security
			    target: 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268012-es-sec.yaml
			      checksum: {sha1}
			    type: feature
			    title: ES and security
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			      - product: security
			        versions:
			          - 9.2.0
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/500"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithInputProducts_AppliesBundleRules()
	{
		// Arrange - rules.bundle always applies regardless of input method
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    exclude_products: elasticsearch
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var elasticsearchChangelog =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/700
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-elasticsearch-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, elasticsearchChangelog, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		// Use InputProducts as primary filter — rules.bundle.exclude_products should still apply
		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Config = configPath,
			Output = outputPath
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - elasticsearch entry is excluded by exclude_products rule even with InputProducts
		result.Should().BeFalse("Bundle should fail because all entries are excluded by rules.bundle");
		Logged.Should().Contain(l => l.Contains("global product filter, exclude") && l.Contains("1755268130-elasticsearch-feature.yaml"));
		Collector.Errors.Should().BeGreaterThan(0, "Should have error about no entries remaining");
	}

	[Test]
	public async Task BundleChangelogs_WithRulesBundleExcludeType_ExcludesMatchingType()
	{
		// Arrange
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    exclude_types: enhancement
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var featureChangelog =
			"""
			title: Feature entry
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		// language=yaml
		var enhancementChangelog =
			"""
			title: Enhancement entry
			type: enhancement
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/200
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-feature.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268140-enhancement.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, featureChangelog, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, enhancementChangelog, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Feature entry
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
		Logged.Should().Contain(l => l.Contains("type/area filter"));
	}

	[Test]
	public async Task BundleChangelogs_WithRulesBundleIncludeArea_ExcludesNonMatchingArea()
	{
		// Arrange
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    include_areas: "Search"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var searchChangelog =
			"""
			title: Search feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			areas:
			  - Search
			prs:
			  - https://github.com/elastic/elasticsearch/pull/300
			""";
		// language=yaml
		var internalChangelog =
			"""
			title: Internal fix
			type: bug-fix
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			areas:
			  - Internal
			prs:
			  - https://github.com/elastic/elasticsearch/pull/400
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-search-feature.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268140-internal-fix.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, searchChangelog, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, internalChangelog, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268130-search-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Search feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    areas:
			      - Search
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/300"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithRulesBundlePerProductOverride_AppliesProductSpecificFilter()
	{
		// Arrange — global rule excludes "enhancement", but cloud-serverless overrides to allow all types
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    exclude_types: enhancement
			    products:
			      cloud-serverless:
			        include_areas: "Search"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var esEnhancement =
			"""
			title: ES enhancement (excluded by global rule)
			type: enhancement
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/500
			""";
		// language=yaml
		var serverlessSearch =
			"""
			title: Serverless search feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 9.2.0
			    lifecycle: ga
			areas:
			  - Search
			prs:
			  - https://github.com/elastic/cloud-serverless/pull/600
			""";
		// language=yaml
		var serverlessOther =
			"""
			title: Serverless other feature (excluded by per-product include_areas)
			type: feature
			products:
			  - product: cloud-serverless
			    target: 9.2.0
			    lifecycle: ga
			areas:
			  - Internal
			prs:
			  - https://github.com/elastic/cloud-serverless/pull/700
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-es-enhancement.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268140-serverless-search.yaml");
		var file3 = FileSystem.Path.Join(changelogDir, "1755268150-serverless-other.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, esEnhancement, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, serverlessSearch, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, serverlessOther, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments { Directory = changelogDir, All = true, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268140-serverless-search.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless search feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    areas:
			      - Search
			    prs:
			      - "https://github.com/elastic/cloud-serverless/pull/600"
			"""
		);
	}

	// ── Multi-product rule resolution: intersection + alphabetical first-match ────────────────────────

	[Test]
	public async Task BundleChangelogs_WithOutputProducts_SingleProductEntry_UsesMatchingProductRule()
	{
		// Arrange — output_products has two products; rule context = "kibana" (first alphabetically).
		// Only entries containing "kibana" product use kibana rules; others are disjoint → excluded.
		// kibana rule: exclude_types: docs
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      kibana:
			        exclude_types: docs
			      security:
			        match_areas: any
			        include_areas: "Detection rules and alerts"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// kibana-docs entry: kibana rule says exclude docs → excluded
		// language=yaml
		var kibanaDoc =
			"""
			title: Kibana docs entry
			type: docs
			products:
			  - product: kibana
			    target: 9.3.0
			prs:
			  - "100"
			""";

		// security entry with the right area → security rule passes → included
		// language=yaml
		var securityEntry =
			"""
			title: Security detection feature
			type: feature
			products:
			  - product: security
			    target: 9.3.0
			areas:
			  - Detection rules and alerts
			prs:
			  - "200"
			""";

		// security entry with wrong area → security include_areas rule fails → excluded
		// language=yaml
		var securityOtherArea =
			"""
			title: Security unrelated feature
			type: feature
			products:
			  - product: security
			    target: 9.3.0
			areas:
			  - Unrelated area
			prs:
			  - "300"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268130-kibana-doc.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268140-security-entry.yaml");
		var file3 = FileSystem.Path.Join(changelogDir, "1755268150-security-other.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, kibanaDoc, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, securityEntry, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, securityOtherArea, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath,
			OutputProducts =
			[
				new ProductArgument { Product = "kibana", Target = "9.3.0" },
				new ProductArgument { Product = "security", Target = "9.3.0" }
			]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		// Rule context = "kibana" (first alphabetically from output products)
		// All security entries are disjoint from kibana context → excluded
		// Kibana entry uses kibana rules (exclude docs) → excluded
		// Result: No entries remain → bundle should fail
		result.Should().BeFalse(
			$"Expected bundle to fail when no entries remain. Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().BeGreaterThan(0, "Should have error when no entries remain after filtering");
	}

	[Test]
	public async Task BundleChangelogs_WithOutputProducts_SharedProductEntry_UsesAlphabeticalFirstMatch()
	{
		// Arrange — entry belongs to both kibana and security (shared entry).
		// kibana rule: exclude_areas: "Detection rules and alerts" (alphabetically first → wins)
		// security rule: include_areas: "Detection rules and alerts"
		// Expected: kibana rule fires (k < s alphabetically) → shared entry excluded.
		// A second kibana entry with a different area is included so the bundle succeeds.
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      kibana:
			        match_areas: any
			        exclude_areas: "Detection rules and alerts"
			      security:
			        match_areas: any
			        include_areas: "Detection rules and alerts"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var sharedEntry =
			"""
			title: Shared detection rule entry
			type: feature
			products:
			  - product: kibana
			    target: 9.3.0
			  - product: security
			    target: 9.3.0
			areas:
			  - Detection rules and alerts
			prs:
			  - "400"
			""";

		// language=yaml
		var kibanaOtherEntry =
			"""
			title: Kibana core feature
			type: feature
			products:
			  - product: kibana
			    target: 9.3.0
			areas:
			  - Core
			prs:
			  - "401"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268160-shared.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268161-kibana-other.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, sharedEntry, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, kibanaOtherEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath,
			OutputProducts =
			[
				new ProductArgument { Product = "kibana", Target = "9.3.0" },
				new ProductArgument { Product = "security", Target = "9.3.0" }
			]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert — kibana wins alphabetically; its exclude_areas rule fires for the shared entry
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: kibana
			    target: 9.3.0
			  - product: security
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268161-kibana-other.yaml
			      checksum: {sha1}
			    type: feature
			    title: Kibana core feature
			    products:
			      - product: kibana
			        versions:
			          - 9.3.0
			    areas:
			      - Core
			    prs:
			      - "401"
			"""
		);
		Logged.Should().Contain(l => l.Contains("type/area filter"));
	}

	[Test]
	public async Task BundleChangelogs_WithoutOutputProducts_FallsBackToEntryProducts()
	{
		// Arrange — no output_products; fallback uses entry's own product list (alphabetical first-match).
		// Only kibana has a per-product rule; elasticsearch entry should use global blocker (none here).
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      kibana:
			        exclude_types: docs
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var kibanaDoc =
			"""
			title: Kibana docs entry
			type: docs
			products:
			  - product: kibana
			    target: 9.3.0
			prs:
			  - "500"
			""";

		// language=yaml
		var esDoc =
			"""
			title: Elasticsearch docs entry
			type: docs
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - "600"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268170-kibana-doc.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268180-es-doc.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, kibanaDoc, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, esDoc, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath
			// no OutputProducts set — fallback to entry products
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268180-es-doc.yaml
			      checksum: {sha1}
			    type: docs
			    title: Elasticsearch docs entry
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			    prs:
			      - "600"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithOutputProducts_EntryNotInContext_FallsBackToEntryProducts()
	{
		// Arrange — output_products is [kibana]; entry belongs to [elasticsearch] only (disjoint).
		// Intersection is empty → fall back to entry's own products; elasticsearch has no rule → global blocker (none) → included.
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      kibana:
			        exclude_types: feature
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var esFeature =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - "700"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268190-es-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, esFeature, TestContext.Current!.Execution.CancellationToken);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath,
			OutputProducts = [new ProductArgument { Product = "kibana", Target = "9.3.0" }]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert — disjoint entry excluded entirely (new single-product rule resolution behavior)
		result.Should().BeFalse($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(1, "system reports error when no entries remain after filtering");

		var errorMessages = string.Join("; ", Collector.Diagnostics.Select(d => d.Message));
		Logged.Should().Contain(
			l => l.Contains("disjoint from rule context 'kibana'"),
			"elasticsearch entry should be excluded as disjoint from kibana context"
		);
		errorMessages.Should().Contain("No changelog entries remained", "system should report empty bundle error");
	}

	[Test]
	public async Task BundleChangelogs_WithPerProductIncludeProducts_IncludesOnlyContextMatchingProducts()
	{
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - elasticsearch
			      - kibana
			    products:
			      security:
			        include_products:
			          - security
			          - kibana
			        match_products: any
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Create test entries
		var changelogDir = CreateChangelogDir();
		await CreateTestEntry(changelogDir, "kibana-feature.yaml", "Kibana feature", "kibana");
		await CreateTestEntry(changelogDir, "security-feature.yaml", "Security feature", "security");
		await CreateTestEntry(changelogDir, "elasticsearch-feature.yaml", "Elasticsearch feature", "elasticsearch");

		var outputPath = CreateTempFilePath("bundle.yaml");

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath,
			OutputProducts = [new ProductArgument { Product = "security", Target = "9.3.0" }]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - single-product rule resolution: only security changelog matches bundle context
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);

		// Only security changelog should be included (it matches the bundle context "security")
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: security
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: security-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Security feature
			    products:
			      - product: security
			        versions:
			          - 9.3.0
			    prs:
			      - "123"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPerProductExcludeProducts_ExcludesContextMatchingProducts()
	{
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      security:
			        exclude_products:
			          - kibana
			        match_products: any
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Create test entries
		var changelogDir = CreateChangelogDir();
		await CreateTestEntry(changelogDir, "kibana-feature.yaml", "Kibana feature", "kibana");
		await CreateTestEntry(changelogDir, "security-feature.yaml", "Security feature", "security");
		await CreateTestEntry(changelogDir, "elasticsearch-feature.yaml", "Elasticsearch feature", "elasticsearch");

		// Create multi-product entry that should be excluded by security context rule
		var multiProductContent =
			"""
			title: Security+Kibana feature
			type: feature
			products:
			  - product: security
			    target: 9.3.0
			  - product: kibana
			    target: 9.3.0
			prs:
			  - "123"
			""";
		var multiProductFile = FileSystem.Path.Join(changelogDir, "security-kibana-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(multiProductFile, multiProductContent, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("bundle.yaml");

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath,
			OutputProducts = [new ProductArgument { Product = "security", Target = "9.3.0" }]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - single-product rule resolution: disjoint entries are excluded entirely
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);

		// Rule context = "security" (from output products)
		// Disjoint entries (kibana, elasticsearch) are excluded entirely
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: security
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: security-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Security feature
			    products:
			      - product: security
			        versions:
			          - 9.3.0
			    prs:
			      - "123"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPerProductRules_FallsBackToGlobalWhenNoContextRule()
	{
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - elasticsearch
			    products:
			      cloud-hosted:
			        include_products:
			          - security
			          - kibana
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Create test entries
		var changelogDir = CreateChangelogDir();
		await CreateTestEntry(changelogDir, "kibana-feature.yaml", "Kibana feature", "kibana");
		await CreateTestEntry(changelogDir, "security-feature.yaml", "Security feature", "security");
		await CreateTestEntry(changelogDir, "elasticsearch-feature.yaml", "Elasticsearch feature", "elasticsearch");

		var outputPath = CreateTempFilePath("bundle.yaml");

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Config = configPath,
			Output = outputPath,
			OutputProducts = [new ProductArgument { Product = "security", Target = "9.3.0" }]
			// No per-product block for "security"; Mode 3 uses pass-through for product lists (globals not applied).
			// Global include_products intentionally omit "security" so the test fails if global product filters are wrongly applied.
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		// Rule context = "security" (from output products)
		// No per-product rule for "security" → PassThrough (not global include/exclude for products)
		// elasticsearch and kibana entries are disjoint from security context → excluded
		// Security-only entry is included (disjoint satisfied; no per-product product filter)
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: security
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: security-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Security feature
			    products:
			      - product: security
			        versions:
			          - 9.3.0
			    prs:
			      - "123"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithPerProductRules_ContextRulesTakePrecedenceOverGlobal()
	{
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - elasticsearch
			    products:
			      security:
			        include_products:
			          - security
			          - kibana
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Create test entries
		var changelogDir = CreateChangelogDir();
		await CreateTestEntry(changelogDir, "kibana-feature.yaml", "Kibana feature", "kibana");
		await CreateTestEntry(changelogDir, "security-feature.yaml", "Security feature", "security");
		await CreateTestEntry(changelogDir, "elasticsearch-feature.yaml", "Elasticsearch feature", "elasticsearch");

		var outputPath = CreateTempFilePath("bundle.yaml");

		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			InputProducts = [new ProductArgument { Product = "*" }], // Input method should not affect bundle filtering
			Config = configPath,
			Output = outputPath,
			OutputProducts = [new ProductArgument { Product = "security", Target = "9.3.0" }]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - single-product rule resolution: disjoint entries are excluded entirely
		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);

		// Rule context = "security" (from output products)
		// Disjoint entries (kibana, elasticsearch) are excluded entirely
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: security
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: security-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Security feature
			    products:
			      - product: security
			        versions:
			          - 9.3.0
			    prs:
			      - "123"
			"""
		);
	}

	private async Task CreateTestEntry(string changelogDir, string filename, string title, string product)
	{
		var content =
			$"""
			title: {title}
			type: feature
			products:
			  - product: {product}
			    target: 9.3.0
			prs:
			  - "123"
			""";
		var filePath = FileSystem.Path.Join(changelogDir, filename);
		await FileSystem.File.WriteAllTextAsync(filePath, content, TestContext.Current!.Execution.CancellationToken);
	}

	private string CreateTempFilePath(string filename)
	{
		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), filename);
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(outputPath)!);
		return outputPath;
	}

	private static string ExtractChecksum(string bundleContent)
	{
		var lines = bundleContent.Split('\n');
		var checksumLine = lines.FirstOrDefault(l => l.Contains("checksum:"));
		checksumLine.Should().NotBeNull("Bundle should contain a checksum line");
		return checksumLine.Split("checksum:")[1].Trim();
	}

	[Test]
	public async Task BundleChangelogs_WithNoProductsField_FallsBackToGlobalRules()
	{
		// Arrange — global-only rules.bundle (Mode 2): entries with no products get a warning; product filters are skipped;
		// type/area blocker still applies.
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    exclude_types:
			      - "docs"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var noProductsEntry =
			"""
			title: Entry with no products field
			type: docs
			prs:
			  - "500"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268200-no-products.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, noProductsEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("no-products-bundle.yaml");

		var input = new BundleChangelogsArguments { All = true, Directory = changelogDir, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert — docs entry excluded by global type filter; bundle fails with no entries remained
		result.Should().BeFalse("bundling should fail when all entries are filtered out");

		Collector.Errors.Should().Be(1, "no entries remained after rules.bundle filter");
		var errorMessages = string.Join("; ", Collector.Diagnostics.Select(d => d.Message));
		errorMessages.Should().Contain("No changelog entries remained after applying rules.bundle filter");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning {repo}/Guid_1/1755268200-no-products.yaml [-bundle-global] Changelog has no products declared; product filters are skipped for this entry. See documentation for rules.bundle global mode.
			error  No changelog entries remained after applying rules.bundle filter
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_GlobalMode_IncludeProductsAny_IncludesEntryMatchingAnyListedProduct()
	{
		// Mode 2 — global rules only: match_products: any with include_products lists means OR over changelog products.
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    match_products: any
			    include_products:
			      - kibana
			      - elasticsearch
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var esOnly =
			"""
			title: ES only
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/1
			""";
		// language=yaml
		var kibanaOnly =
			"""
			title: Kibana only
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/2
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268205-es.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268206-kibana.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, esOnly, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, kibanaOnly, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("global-or-bundle.yaml");
		var input = new BundleChangelogsArguments { All = true, Directory = changelogDir, Config = configPath, Output = outputPath };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268205-es.yaml
			      checksum: {sha1}
			    type: feature
			    title: ES only
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/1"
			  - file:
			      name: 1755268206-kibana.yaml
			      checksum: {sha1}
			    type: feature
			    title: Kibana only
			    products:
			      - product: kibana
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/kibana/pull/2"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_GlobalMode_EmptyProducts_WarnsThenFailsResolvedValidation()
	{
		// Mode 2 — missing/empty changelog products: the global product include/exclude lists are skipped
		// for that entry (with a warning), but since bundles always inline entry content the entry then
		// fails resolved-entry validation, which requires products.
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - elasticsearch
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var noProductsEntry = """
			title: No products
			type: feature
			prs:
			  - "901"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268207-no-products-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, noProductsEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("global-empty-products.yaml");
		var input = new BundleChangelogsArguments { All = true, Directory = changelogDir, Config = configPath, Output = outputPath };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning {repo}/Guid_1/1755268207-no-products-feature.yaml [-bundle-global] Changelog has no products declared; product filters are skipped for this entry. See documentation for rules.bundle global mode.
			error {repo}/Guid_1/1755268207-no-products-feature.yaml Changelog file is missing required field: products
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_WithEmptyProductsYamlMap_UsesGlobalRulesWhenGlobalFiltersPresent()
	{
		// rules.bundle.products: {} — no per-product rules; same as omitting products (Mode 2 when global filters exist).
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    products: {}
			    exclude_products: kibana
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var es =
			"""
			title: ES
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/1
			""";
		var kibana =
			"""
			title: Kibana
			type: feature
			products:
			  - product: kibana
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/kibana/pull/2
			""";

		var changelogDir = CreateChangelogDir();
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "1755268208-es.yaml"),
			es,
			TestContext.Current!.Execution.CancellationToken
		);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "1755268209-kibana.yaml"),
			kibana,
			TestContext.Current!.Execution.CancellationToken
		);

		var outputPath = CreateTempFilePath("empty-products-map-bundle.yaml");
		var input = new BundleChangelogsArguments { All = true, Directory = changelogDir, Config = configPath, Output = outputPath };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(0);
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: 1755268208-es.yaml
			      checksum: {sha1}
			    type: feature
			    title: ES
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/1"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithEmptyProductsList_FallsBackToGlobalRules()
	{
		// Arrange - changelog with empty products list should use global rules only
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    exclude_types:
			      - "feature"
			    products:
			      kibana:
			        include_types:
			          - "feature"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var emptyProductsEntry =
			"""
			title: Entry with empty products list
			type: feature
			products: []
			prs:
			  - "501"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268201-empty-products.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, emptyProductsEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("empty-products-bundle.yaml");

		var input = new BundleChangelogsArguments { All = true, Directory = changelogDir, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - entry excluded by global type rule (empty products list)
		// Since all entries are filtered out, the bundling should fail
		result.Should().BeFalse("bundling should fail when all entries are filtered out");

		// With single-product rule resolution: bundle has no product context (early validation) + no entries remained
		Collector.Errors.Should().Be(2, "bundle validation error + no entries remained error");
		// No warnings expected since early validation prevents processing individual entries

		var errorMessages = string.Join("; ", Collector.Diagnostics.Select(d => d.Message));
		errorMessages.Should().Contain("Bundle has no product context", "bundle validation should report lack of product context");
		errorMessages.Should().Contain(
			"No changelog entries remained after applying rules.bundle filter",
			"system should report empty bundle error"
		);
	}

	[Test]
	public async Task BundleChangelogs_WithMultipleProducts_UnifiedProductFiltering_AlphabeticalFirstMatch()
	{
		// Arrange - entry belongs to both kibana and security; test product filtering uses same resolution as type/area
		// kibana rule: exclude_products: [security] (alphabetically first → wins)
		// security rule: include_products: [security]
		// Expected: kibana rule fires (k < s alphabetically) → entry excluded by product filter
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      kibana:
			        exclude_products:
			          - "security"
			      security:
			        include_products:
			          - "security"
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var multiProductEntry =
			"""
			title: Multi-product entry for unified filtering test
			type: feature
			products:
			  - product: kibana
			    target: 9.3.0
			  - product: security
			    target: 9.3.0
			prs:
			  - "502"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268202-multi-product.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, multiProductEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("unified-product-filtering-bundle.yaml");

		var input = new BundleChangelogsArguments
		{
			All = true,
			Directory = changelogDir,
			Config = configPath,
			Output = outputPath,
			OutputProducts =
			[
				new ProductArgument { Product = "kibana", Target = "9.3.0" },
				new ProductArgument { Product = "security", Target = "9.3.0" }
			]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - entry excluded by product filter (kibana rule wins alphabetically)
		// Since all entries are filtered out, the bundling should fail
		result.Should().BeFalse("bundling should fail when all entries are filtered out");

		// When all entries are filtered out, the system reports this as an error
		Collector.Errors.Should().Be(1, "system reports error when no entries remain after filtering");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning {repo}/Guid_1/changelog.yml Configuration pattern 'match_products: any' with 'include_products' in per-product rule 'security' provides no selective filtering. Consider 'match_products: all' for strict filtering or 'exclude_products' for exclusion-based filtering. Refer to https://github.com/elastic/docs-builder/blob/main/docs/contribute/configure-changelogs-ref.md
			hint  Applied rules - kibana: 1 entries
			error  No changelog entries remained after applying rules.bundle filter
			"""
			);

		// Should be excluded by kibana product rule (alphabetical first-match)
		Logged.Should().Contain(l => l.Contains("per-product filter, context-exclude") && l.Contains("multi-product"));
	}

	[Test]
	public async Task BundleChangelogs_DisjointBundleContext_ProductFilteringFollowsSameLogicAsTypeArea()
	{
		// Arrange - bundle context [kibana]; entry products [elasticsearch] (disjoint)
		// Should use global rules, NOT elasticsearch-specific rules
		// This tests that product filtering uses same disjoint fallback as type/area
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - "elasticsearch"
			      - "kibana"
			    products:
			      kibana:
			        exclude_products:
			          - "elasticsearch"  # This should NOT apply to disjoint entry
			      elasticsearch:
			        exclude_products:
			          - "elasticsearch"  # This should NOT apply to disjoint entry (would exclude if used)
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var elasticsearchEntry =
			"""
			title: Elasticsearch entry disjoint from kibana context
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - "503"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268203-elasticsearch-disjoint.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, elasticsearchEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("disjoint-context-bundle.yaml");

		var input = new BundleChangelogsArguments
		{
			All = true,
			Directory = changelogDir,
			Config = configPath,
			Output = outputPath,
			OutputProducts = [new ProductArgument { Product = "kibana", Target = "9.3.0" }]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - disjoint entry excluded entirely (new single-product rule resolution behavior)
		// The entry has products=[elasticsearch] but bundle context is kibana, so it's disjoint and excluded
		result.Should().BeFalse($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(1, "system reports error when no entries remain after filtering");

		var errorMessages = string.Join("; ", Collector.Diagnostics.Select(d => d.Message));
		Logged.Should().Contain(
			l => l.Contains("disjoint from rule context 'kibana'"),
			"disjoint entry should be excluded with informative message"
		);
		errorMessages.Should().Contain("No changelog entries remained", "system should report empty bundle error");
	}

	[Test]
	public async Task BundleChangelogs_MultiProductDisjoint_UsesGlobalRules()
	{
		// Arrange - bundle context [security]; entry products [kibana, elasticsearch] (both disjoint)
		// Should use global rules, NOT elasticsearch-specific rules (even though elasticsearch is alphabetically first)
		// This tests the key fix: multi-product disjoint entries don't get unrelated product-specific rules
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - "security"
			      - "kibana"
			      - "elasticsearch"
			    products:
			      security:
			        exclude_products:
			          - "cloud-hosted"  # This should NOT apply (security not in entry products)
			      elasticsearch:
			        exclude_products:
			          - "kibana"
			          - "elasticsearch"  # This would exclude the entry if applied, but should NOT apply
			      kibana:
			        exclude_products:
			          - "cloud-serverless"  # This should NOT apply either
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var multiProductEntry =
			"""
			title: Multi-product entry disjoint from security context
			type: feature
			products:
			  - product: kibana
			    target: 9.3.0
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - "504"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268204-multiproduct-disjoint.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, multiProductEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("multiproduct-disjoint-bundle.yaml");

		var input = new BundleChangelogsArguments
		{
			All = true,
			Directory = changelogDir,
			Config = configPath,
			Output = outputPath,
			OutputProducts = [new ProductArgument { Product = "security", Target = "9.3.0" }]
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - multi-product disjoint entry excluded entirely (new single-product rule resolution behavior)
		// The entry has products=[kibana, elasticsearch] but bundle context is security, so it's disjoint and excluded
		result.Should().BeFalse($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		Collector.Errors.Should().Be(1, "system reports error when no entries remain after filtering");

		var errorMessages = string.Join("; ", Collector.Diagnostics.Select(d => d.Message));
		Logged.Should().Contain(
			l => l.Contains("disjoint from rule context 'security'"),
			"disjoint entry should be excluded with informative message"
		);
		errorMessages.Should().Contain("No changelog entries remained", "system should report empty bundle error");
	}

	[Test]
	public async Task BundleChangelogs_BundleAll_DisjointUsesOwnProductRules()
	{
		// Arrange - bundling ALL changelogs (no OutputProducts specified)
		// Single-product rule resolution: rule context = first alphabetically from all entry products = "elasticsearch"
		// Only entries containing "elasticsearch" use elasticsearch rules; others are disjoint → excluded
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - "security"
			      - "kibana"
			      - "elasticsearch"
			    products:
			      elasticsearch:
			        exclude_products:
			          - "elasticsearch"  # This SHOULD apply (excludes elasticsearch entries)
			      kibana:
			        exclude_products:
			          - "kibana"  # This SHOULD apply (excludes kibana entries)
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Single-product elasticsearch entry - should be excluded by elasticsearch rule
		// language=yaml
		var elasticsearchEntry =
			"""
			title: Single-product elasticsearch entry
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - "505"
			""";

		// Multi-product entry - should be excluded by elasticsearch rule (alphabetically first)
		// language=yaml
		var multiProductEntry =
			"""
			title: Multi-product entry with elasticsearch
			type: feature
			products:
			  - product: kibana
			    target: 9.3.0
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			  - "506"
			""";

		// Security entry - should be included (no security-specific exclude rule)
		// language=yaml
		var securityEntry =
			"""
			title: Security entry
			type: feature
			products:
			  - product: security
			    target: 9.3.0
			prs:
			  - "507"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268205-elasticsearch-single.yaml");
		var file2 = FileSystem.Path.Join(changelogDir, "1755268206-multiproduct-elasticsearch.yaml");
		var file3 = FileSystem.Path.Join(changelogDir, "1755268207-security-included.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, elasticsearchEntry, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file2, multiProductEntry, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(file3, securityEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("bundle-all-product-rules.yaml");

		var input = new BundleChangelogsArguments
		{
			All = true,
			Directory = changelogDir,
			Config = configPath,
			Output = outputPath
			// No OutputProducts specified - this is the key difference
		};

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - rule context = "elasticsearch" (first alphabetically from aggregated products)
		// Security entry is disjoint from elasticsearch context → excluded
		// All elasticsearch entries are excluded by elasticsearch rule → no entries remain → bundle fails
		result.Should().BeFalse(
			$"Expected bundle to fail when no entries remain. Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().BeGreaterThan(0, "Should have error when no entries remain after filtering");
	}

	[Test]
	public async Task BundleChangelogs_PartialPerProductRules_AllOrNothingReplacement()
	{
		// Arrange - kibana rule has product filters but no type/area filters
		// With all-or-nothing replacement, entry uses kibana rule entirely (global type rules ignored)
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    exclude_types:
			      - "docs"  # global type rule - will be ignored for kibana entries
			    products:
			      kibana:
			        include_products:
			          - "kibana"
			        # No type/area rules here - global type exclusions are NOT inherited
			""";

		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// language=yaml
		var docsEntry =
			"""
			title: Docs entry with partial per-product rule
			type: docs
			products:
			  - product: kibana
			    target: 9.3.0
			prs:
			  - "504"
			""";

		var changelogDir = CreateChangelogDir();
		var file1 = FileSystem.Path.Join(changelogDir, "1755268204-partial-rule.yaml");
		await FileSystem.File.WriteAllTextAsync(file1, docsEntry, TestContext.Current!.Execution.CancellationToken);

		var outputPath = CreateTempFilePath("partial-rule-bundle.yaml");

		var input = new BundleChangelogsArguments { All = true, Directory = changelogDir, Config = configPath, Output = outputPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert - entry included because kibana rule completely replaces global rules
		// Global exclude_types is ignored when per-product rule applies (all-or-nothing replacement)
		result.Should().BeTrue("bundling should succeed - kibana rule allows the entry");

		Collector.Errors.Should().Be(0, "no errors expected when entry is included");

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: kibana
			    target: 9.3.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268204-partial-rule.yaml
			      checksum: {sha1}
			    type: docs
			    title: Docs entry with partial per-product rule
			    products:
			      - product: kibana
			        versions:
			          - 9.3.0
			    prs:
			      - "504"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_OptionModeWithPlaceholdersButNoOutputProducts_ReturnsError()
	{
		// Arrange
		CreateSampleChangelogs();
		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = outputPath,
			Description = "Release includes {version} with {lifecycle} features from {owner}/{repo}"
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("bundling should fail when placeholders are used without --output-products");
		Collector.Errors.Should().Be(1, "should have exactly one validation error");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  When using placeholders in bundle description in option-based mode, --output-products must be explicitly specified to ensure predictable substitution values."
			);
	}

	[Test]
	public async Task BundleChangelogs_OptionModeWithPlaceholdersAndOutputProducts_Succeeds()
	{
		// Arrange
		CreateSampleChangelogs();
		var outputProducts = new List<ProductArgument> { new() { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" } };

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = outputPath,
			OutputProducts = outputProducts,
			Description = "Release includes {version} with {lifecycle} features from {owner}/{repo}",
			Owner = "elastic",
			Repo = "elasticsearch"
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue("bundling should succeed when placeholders have --output-products");
		Collector.Errors.Should().Be(0, "no errors expected when validation passes");

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			    repo: elasticsearch
			    owner: elastic
			description: Release includes 9.2.0 with ga features from elastic/elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: changelog1.yaml
			      checksum: {sha1}
			    type: feature
			    title: First changelog
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_OptionModeOmittedRepo_DescriptionUsesResolvedRepoNotProductId()
	{
		// Omitting --repo still stamps products[].repo from GITHUB_REPOSITORY; {repo} must
		// match that checkout name, not the output product id.
		var env = GithubRepositoryEnvironment("elastic/elasticsearch");
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, env: env);

		var changelogDir = CreateChangelogDir();
		var changelog =
			"""
			title: Serverless feature
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2026-09-08
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/158340
			""";
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "158340.yaml"),
			changelog,
			TestContext.Current!.Execution.CancellationToken
		);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Output = outputPath,
			OutputProducts = [new() { Product = "cloud-serverless", Target = "2026-09-08", Lifecycle = "ga" }],
			Description = "Release from {owner}/{repo}",
			Owner = "elastic"
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2026-09-08
			    lifecycle: ga
			    repo: elasticsearch
			    owner: elastic
			description: Release from elastic/elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: 158340.yaml
			      checksum: {sha1}
			    type: feature
			    title: Serverless feature
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2026-09-08
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/158340"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_OptionModeOmittedRepo_SanitizerUsesResolvedRepoForBarePrs()
	{
		var env = GithubRepositoryEnvironment("elastic/elasticsearch");
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, env: env);

		var changelogDir = CreateChangelogDir();
		var changelog =
			"""
			title: Feature with bare PR
			type: feature
			products:
			  - product: cloud-serverless
			    target: 2026-09-08
			    lifecycle: ga
			prs:
			  - "158340"
			""";
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(changelogDir, "158340.yaml"),
			changelog,
			TestContext.Current!.Execution.CancellationToken
		);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments
		{
			Directory = changelogDir,
			All = true,
			Output = outputPath,
			OutputProducts = [new() { Product = "cloud-serverless", Target = "2026-09-08", Lifecycle = "ga" }],
#pragma warning disable CS0618
			LinkAllowRepos = ["elastic/elasticsearch"]
#pragma warning restore CS0618
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: cloud-serverless
			    target: 2026-09-08
			    lifecycle: ga
			    repo: elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: 158340.yaml
			      checksum: {sha1}
			    type: feature
			    title: Feature with bare PR
			    products:
			      - product: cloud-serverless
			        versions:
			          - 2026-09-08
			        lifecycle: ga
			    prs:
			      - "158340"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_OptionModeWithConfigDescriptionAndPlaceholders_ReturnsError()
	{
		// Arrange - config-provided description with placeholders but no --output-products
		CreateSampleChangelogs();
		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			All = true,
			Output = outputPath,
			Description = "Version {version} includes {lifecycle} updates from {owner}/{repo}"
		};

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeFalse("bundling should fail when description has placeholders without --output-products");
		Collector.Errors.Should().Be(1, "should have exactly one validation error");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  When using placeholders in bundle description in option-based mode, --output-products must be explicitly specified to ensure predictable substitution values."
			);
	}

	[Test]
	public async Task BundleChangelogs_ProfileWithoutDescription_UsesCliDescription()
	{
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  repo: elasticsearch
			  owner: elastic
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      output_products: "elasticsearch {version} {lifecycle}"
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var changelog =
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(_changelogDir, "1755268999-feature.yaml"),
			changelog,
			TestContext.Current!.Execution.CancellationToken
		);

		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			OutputDirectory = outputDir,
			ForceLocal = true,
			Description = "CLI intro for {version}"
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Expected bundling to succeed, but got errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var outputFiles = FileSystem.Directory.GetFiles(outputDir, "*.yaml", System.IO.SearchOption.AllDirectories);
		outputFiles.Should().NotBeEmpty();
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputFiles[0], TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			    repo: elasticsearch
			    owner: elastic
			description: CLI intro for 9.2.0
			release-date: {today}
			entries:
			  - file:
			      name: 1755268999-feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Elasticsearch feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_ProfileWithDescription_RejectsCliDescription()
	{
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      description: "From profile"
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			ForceLocal = true,
			Description = "From CLI"
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.WithoutAmbient()
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error  When using a profile, --description and --description-file are not allowed if bundle.description or the profile description is set. Remove the CLI description, or remove the description from changelog.yml.
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_ProfileWithDescription_RejectsEmptyCliDescription()
	{
		// --description "" reaches the service as an empty string, not null. The collision check keys off
		// the flag being supplied at all, so an empty value must fail rather than silently take the profile intro.
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  profiles:
			    es-release:
			      products: "elasticsearch {version} {lifecycle}"
			      description: "From profile"
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Profile = "es-release",
			ProfileArgument = "9.2.0",
			Config = configPath,
			ForceLocal = true,
			Description = string.Empty
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.WithoutAmbient()
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error  When using a profile, --description and --description-file are not allowed if bundle.description or the profile description is set. Remove the CLI description, or remove the description from changelog.yml.
			"""
			);
	}

	[Test]
	public async Task BundleChangelogs_WithBundleReleaseDatesFalse_SuppressesReleaseDate()
	{
		// Arrange
		CreateSampleChangelogs();

		// Create a config with bundle.release_dates: false
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  release_dates: false
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, All = true, Output = outputPath, Config = configPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue("bundling should succeed with release_dates config");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			entries:
			  - file:
			      name: changelog1.yaml
			      checksum: {sha1}
			    type: feature
			    title: First changelog
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithBundleReleaseDatesTrue_AutoPopulatesReleaseDate()
	{
		// Arrange
		CreateSampleChangelogs();

		// Create a config with bundle.release_dates: true (explicit)
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  release_dates: true
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, All = true, Output = outputPath, Config = configPath };

		// Act
		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue("bundling should succeed with release_dates config");
		Collector.Errors.Should().Be(0);

		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: changelog1.yaml
			      checksum: {sha1}
			    type: feature
			    title: First changelog
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task BundleChangelogs_WithBomPrefixedInput_ProducesNormalizedOutput()
	{
		// Arrange - Create changelog with BOM prefix
		// language=yaml
		var changelogContent =
			"""
			title: Test changelog with BOM
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/123
			""";

		// Add UTF-8 BOM to the content
		var contentWithBom = ChangelogUtf8Normalization.Utf8BomChar + changelogContent;
		var changelogFile = FileSystem.Path.Join(_changelogDir, "changelog-with-bom.yaml");

		// Write the file with BOM using explicit encoding
		await FileSystem.File.WriteAllTextAsync(
			changelogFile,
			contentWithBom,
			Encoding.UTF8,
			TestContext.Current!.Execution.CancellationToken
		);

		// Verify the source file has BOM by reading as bytes
		var sourceBytes = await FileSystem.File.ReadAllBytesAsync(changelogFile, TestContext.Current!.Execution.CancellationToken);
		ChangelogUtf8Normalization.HasUtf8Bom(sourceBytes).Should().BeTrue("source file should contain BOM");

		var outputPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, All = true, Output = outputPath };

		// Act
		var result = await Service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue("bundling should succeed");
		Collector.Errors.Should().Be(0);

		// Verify output file does not contain BOM
		var outputBytes = await FileSystem.File.ReadAllBytesAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		ChangelogUtf8Normalization.HasUtf8Bom(outputBytes).Should().BeFalse("bundled output should not contain UTF-8 BOM");

		// Verify content refs (bundle uses file refs + checksum unless resolve inlines entries)
		var bundleContent = await FileSystem.File.ReadAllTextAsync(outputPath, TestContext.Current!.Execution.CancellationToken);
		bundleContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: changelog-with-bom.yaml
			      checksum: {sha1}
			    type: feature
			    title: Test changelog with BOM
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/123"
			"""
		);
	}

	private void CreateSampleChangelogs()
	{
		// language=yaml
		var changelog1 =
			"""
			title: First changelog
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""";

		FileSystem.File.WriteAllText(FileSystem.Path.Join(_changelogDir, "changelog1.yaml"), changelog1);
	}
}
