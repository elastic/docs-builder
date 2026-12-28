// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

public class BundleFilesFilterTests : ChangelogTestBase
{
	private ChangelogBundlingService ServiceWithConfig { get; }
	private readonly string _changelogDir;

	// language=yaml
	private const string EntryKeep =
		"""
		title: Keep me
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		""";

	// language=yaml
	private const string EntrySkip =
		"""
		title: Skip me
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		""";

	// language=yaml
	private const string EntryBugFix =
		"""
		title: Bug fix
		type: bug-fix
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		""";

	// language=json
	private const string CdnRegistryJson =
		"""{ "schema_version": 1, "product": "elasticsearch", "bundles": [ { "file": "keep.yaml" }, { "file": "skip.yaml" } ] }""";

	public BundleFilesFilterTests() : base()
	{
		ServiceWithConfig = new(LoggerFactory, FileSystem, ConfigurationContext);
		_changelogDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(_changelogDir);
	}

	[Test]
	public async Task Bundle_WithFiles_IncludesOnlyNamedEntries()
	{
		var keep = FileSystem.Path.Join(_changelogDir, "keep.yaml");
		var skip = FileSystem.Path.Join(_changelogDir, "skip.yaml");
		await FileSystem.File.WriteAllTextAsync(keep, EntryKeep, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(skip, EntrySkip, TestContext.Current!.Execution.CancellationToken);

		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, Files = [keep], Output = output, ForceLocal = true };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: keep.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task Bundle_WithFiles_MissingFile_ReturnsError()
	{
		var missing = FileSystem.Path.Join(_changelogDir, "missing.yaml");
		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Files = [missing],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/missing.yaml File does not exist. Current directory: {repo}. Tip: Repeat --files for each file, or use comma-separated values (e.g., --files \"file1.yaml,file2.yaml\"). Paths support tilde (~) expansion and can be relative or absolute."
			);
	}

	[Test]
	public async Task Bundle_WithFilesAndPrs_ReturnsMutualExclusivityError()
	{
		var keep = FileSystem.Path.Join(_changelogDir, "keep.yaml");
		await FileSystem.File.WriteAllTextAsync(keep, EntryKeep, TestContext.Current!.Execution.CancellationToken);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Files = [keep],
			Prs = ["https://github.com/elastic/elasticsearch/pull/1"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Multiple filter options cannot be specified together. You specified: --prs, --files. Please use only one filter option: --all, --input-products, --prs, --issues, or --files"
			);
	}

	[Test]
	public async Task Bundle_WithEmptyPathListFile_FailsWithTheEmptyFileError()
	{
		var listFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "files.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(listFile)!);
		await FileSystem.File.WriteAllTextAsync(listFile, "\n  \n", TestContext.Current!.Execution.CancellationToken);

		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, Files = [listFile], Output = output };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("error {repo}/Guid_1/files.txt Path list file is empty");
		FileSystem.File.Exists(output).Should().BeFalse();
	}

	[Test]
	public async Task Bundle_WithPathListFile_IncludesListedEntries()
	{
		var keep = FileSystem.Path.Join(_changelogDir, "keep.yaml");
		var skip = FileSystem.Path.Join(_changelogDir, "skip.yaml");
		await FileSystem.File.WriteAllTextAsync(keep, EntryKeep, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(skip, EntrySkip, TestContext.Current!.Execution.CancellationToken);

		var listFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "files.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(listFile)!);
		await FileSystem.File.WriteAllTextAsync(listFile, $"{keep}\n", TestContext.Current!.Execution.CancellationToken);

		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, Files = [listFile], Output = output };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: keep.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task Bundle_WithProfile_PathListFile_FiltersCorrectly()
	{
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

		var keep = FileSystem.Path.Join(_changelogDir, "keep.yaml");
		var skip = FileSystem.Path.Join(_changelogDir, "skip.yaml");
		await FileSystem.File.WriteAllTextAsync(keep, EntryKeep, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(skip, EntrySkip, TestContext.Current!.Execution.CancellationToken);

		var listFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "files.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(listFile)!);
		await FileSystem.File.WriteAllTextAsync(listFile, "keep.yaml\n", TestContext.Current!.Execution.CancellationToken);

		var expectedOutput = FileSystem.Path.Join(_changelogDir, "changelog-bundle.yaml");
		var input = new BundleChangelogsArguments
		{
			Config = configPath,
			Profile = "release",
			ProfileArgument = "9.3.0",
			ProfileReport = listFile
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundle = await FileSystem.File.ReadAllTextAsync(expectedOutput, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: keep.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task Bundle_WithProfile_MixedUrlsAndPaths_ReturnsError()
	{
		var configContent = """
			bundle:
			  profiles:
			    release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var listFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "mixed.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(listFile)!);
		await FileSystem.File.WriteAllTextAsync(
			listFile,
			"https://github.com/elastic/elasticsearch/pull/100\nkeep.yaml\n",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = new BundleChangelogsArguments
		{
			Directory = _changelogDir,
			Config = configPath,
			Profile = "release",
			ProfileArgument = listFile
		};

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/mixed.txt File must contain only pull request URLs, only issue URLs, or only changelog YAML paths — not a mix."
			);
	}

	[Test]
	public async Task Bundle_WithFiles_RulesBundleStillApplies()
	{
		var feature = FileSystem.Path.Join(_changelogDir, "feature.yaml");
		var bugFix = FileSystem.Path.Join(_changelogDir, "bug-fix.yaml");
		await FileSystem.File.WriteAllTextAsync(feature, EntryKeep, TestContext.Current!.Execution.CancellationToken);
		await FileSystem.File.WriteAllTextAsync(bugFix, EntryBugFix, TestContext.Current!.Execution.CancellationToken);

		var configContent =
			$"""
			bundle:
			  directory: {_changelogDir}
			  use_local_changelogs: true
			rules:
			  bundle:
			    exclude_types: bug-fix
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Config = configPath, Files = [feature, bugFix], Output = output };

		var result = await ServiceWithConfig.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			release-date: {today}
			entries:
			  - file:
			      name: feature.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task Bundle_WithFilesAndForceLocal_SourcesLocalEvenWhenRepoResolves()
	{
		var keep = FileSystem.Path.Join(_changelogDir, "keep.yaml");
		await FileSystem.File.WriteAllTextAsync(keep, EntryKeep, TestContext.Current!.Execution.CancellationToken);

		var configContent =
			$"""
			bundle:
			  directory: {_changelogDir}
			  repo: elasticsearch
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		var fetcher = new CdnChangelogEntryFetcher(LoggerFactory, handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext, fetcher);

		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Config = configPath, Files = [keep], ForceLocal = true, Output = output };

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		handler.RequestedPaths.Should().BeEmpty("--force-local must not reach the CDN");
		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			    repo: elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: keep.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task Bundle_WithFiles_RepoResolves_MatchesCdnPoolByFileName()
	{
		// Entries exist only in the CDN pool (e.g. a private repo that uploads to S3 without keeping local
		// copies, with PR/issue references scrubbed from the public copies). The --files filter must still
		// work by matching the requested paths to pool entries by file name.
		var configPath = await WriteRepoOnlyConfigAsync();
		var handler = CdnPoolHandler();
		var service = ServiceWithCdn(handler);

		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Config = configPath, Files = ["docs/changelog/keep.yaml"], Output = output };

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		// --files uses FetchNamedAsync: direct GET per file, no registry fetch
		handler.RequestedPaths.Should().Contain("/changelog/elastic/elasticsearch/main/keep.yaml");
		handler.RequestedPaths.Should().NotContain("/changelog/elastic/elasticsearch/main/registry.json");
		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			    repo: elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: keep.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task Bundle_WithFiles_CdnPoolMissingRequestedName_FailsBundle()
	{
		var configPath = await WriteRepoOnlyConfigAsync();
		var service = ServiceWithCdn(CdnPoolHandler());

		var input = new BundleChangelogsArguments
		{
			Config = configPath,
			Files = ["never-uploaded.yaml"],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml")
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		// --files uses FetchNamedAsync: a 404 means "entry does not exist in the pool"
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Changelog entry 'never-uploaded.yaml' for 'elastic/elasticsearch/main' could not be fetched from https://d10xozp44eyz7q.cloudfront.net/changelog/elastic/elasticsearch/main/never-uploaded.yaml: 404 Not Found — entry does not exist in the pool. Ensure the entry was uploaded (changelog ci upload), or pass --force-local / --directory to bundle local files instead."
			);
	}

	[Test]
	public async Task Bundle_WithProfile_PathListFile_RepoResolves_SourcesFromCdn()
	{
		// The cloud scenario from docs-eng-team#734: profile mode with a path list file whose entries exist
		// only in S3. The list must select pool entries by file name instead of requiring local files.
		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);
		var configContent =
			$"""
			bundle:
			  output_directory: {outputDir}
			  repo: elasticsearch
			  profiles:
			    release:
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var listFile = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "files.txt");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(listFile)!);
		await FileSystem.File.WriteAllTextAsync(listFile, "keep.yaml\n", TestContext.Current!.Execution.CancellationToken);

		var handler = CdnPoolHandler();
		var service = ServiceWithCdn(handler);

		var input = new BundleChangelogsArguments
		{
			Config = configPath,
			Profile = "release",
			ProfileArgument = "9.3.0",
			ProfileReport = listFile
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		// --files (via profile report) uses FetchNamedAsync: direct GET per file, no registry fetch
		handler.RequestedPaths.Should().Contain("/changelog/elastic/elasticsearch/main/keep.yaml");
		handler.RequestedPaths.Should().NotContain("/changelog/elastic/elasticsearch/main/registry.json");
		var bundle = await FileSystem.File.ReadAllTextAsync(
			FileSystem.Path.Join(outputDir, "changelog-bundle.yaml"),
			TestContext.Current!.Execution.CancellationToken
		);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			    repo: elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: keep.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	private static StubHandler CdnPoolHandler() =>
		new(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/registry.json", StringComparison.Ordinal))
				return new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent(CdnRegistryJson, System.Text.Encoding.UTF8, "application/json")
				};
			if (path.EndsWith("keep.yaml", StringComparison.Ordinal))
				return new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent(EntryKeep, System.Text.Encoding.UTF8, "text/yaml")
				};
			if (path.EndsWith("skip.yaml", StringComparison.Ordinal))
				return new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent(EntrySkip, System.Text.Encoding.UTF8, "text/yaml")
				};
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});

	private ChangelogBundlingService ServiceWithCdn(StubHandler handler)
	{
		var fetcher = new CdnChangelogEntryFetcher(LoggerFactory, handler, sleep: (_, _) => Task.CompletedTask);
		return new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext, fetcher);
	}

	private async Task<string> WriteRepoOnlyConfigAsync()
	{
		// language=yaml
		var configContent = """
			bundle:
			  repo: elasticsearch
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);
		return configPath;
	}

	[Test]
	public async Task Bundle_WithForceLocal_SourcesLocalDespiteResolvableRepo()
	{
		var local = FileSystem.Path.Join(_changelogDir, "1-local.yaml");
		await FileSystem.File.WriteAllTextAsync(local, EntryKeep, TestContext.Current!.Execution.CancellationToken);

		var configContent =
			$"""
			bundle:
			  directory: {_changelogDir}
			  repo: elasticsearch
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		var fetcher = new CdnChangelogEntryFetcher(LoggerFactory, handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext, fetcher);

		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Config = configPath, All = true, ForceLocal = true, Output = output };

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		handler.RequestedPaths.Should().BeEmpty("--force-local must not reach the CDN");
		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		bundle.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			    repo: elasticsearch
			release-date: {today}
			entries:
			  - file:
			      name: 1-local.yaml
			      checksum: {sha1}
			    type: feature
			    title: Keep me
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
	{
		public List<string> RequestedPaths { get; } = [];

		protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			RequestedPaths.Add(request.RequestUri!.AbsolutePath);
			return responder(request);
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(Send(request, cancellationToken));
	}
}
