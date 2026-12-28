// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Testing;
using FakeItEasy;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// Tests for the <c>changelog bundle</c> command sourcing its individual changelog entries from the
/// public CDN (the default when no <c>--directory</c> is passed and bundle.use_local_changelogs is false).
/// Probe-based: one GET per PR number keyed as <c>{pr}.yaml</c>; no pool registry consulted.
/// </summary>
public class BundleCdnSourcingTests() : ChangelogTestBase()
{
	// language=yaml
	private const string EntryAlpha =
		"""
		title: Alpha
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/100
		""";

	// language=yaml
	private const string EntryBravo =
		"""
		title: Bravo
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/999
		""";

	// language=yaml
	private static string MarkerFor(int parentPr) => $"link: \"{parentPr}\"\n";

	private const string RegistryJson =
		/*lang=json,strict*/
		"""{ "schema_version": 1, "product": "elasticsearch", "bundles": [ { "file": "1-alpha.yaml" }, { "file": "2-bravo.yaml" } ] }""";

	private static StubHandler ProbeHandler() =>
		new(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/100.yaml", StringComparison.Ordinal))
				return Yaml(EntryAlpha);
			if (path.EndsWith("/999.yaml", StringComparison.Ordinal))
				return Yaml(EntryBravo);
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});

	// No-op sleeper so any entry retry stays instant in tests.
	private static CdnChangelogEntryFetcher Fetcher(StubHandler handler) =>
		new(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);

	private CdnChangelogEntryFetcher Fetcher() => Fetcher(ProbeHandler());

	private string OutputPath() => FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");

	[Test]
	public async Task OptionMode_RepoResolvable_ProbesEntriesByPrNumber()
	{
		// Probe-based: each PR URL is probed as {pr}.yaml directly; no registry.json is read.
		var handler = ProbeHandler();
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, Fetcher(handler));
		var output = OutputPath();

		var input = new BundleChangelogsArguments
		{
			Prs = ["https://github.com/elastic/elasticsearch/pull/100", "https://github.com/elastic/elasticsearch/pull/999"],
			Output = output,
			Repo = "elasticsearch"
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		// Entries are probed by PR number from the authoring pool.
		handler.RequestedPaths.Should().Contain(p => p.EndsWith("/100.yaml", StringComparison.Ordinal));
		handler.RequestedPaths.Should().Contain(p => p.EndsWith("/999.yaml", StringComparison.Ordinal));
		handler.RequestedPaths.Should().NotContain(p => p.Contains("registry.json", StringComparison.Ordinal));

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
			      name: 100.yaml
			      checksum: {sha1}
			    type: feature
			    title: Alpha
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			  - file:
			      name: 999.yaml
			      checksum: {sha1}
			    type: feature
			    title: Bravo
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/999"
			"""
		);
	}

	[Test]
	public async Task OptionMode_OwnerAndBranchOverride_ProbesFromThatPool()
	{
		var handler = ProbeHandler();
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, Fetcher(handler));
		var output = OutputPath();

		var input = new BundleChangelogsArguments
		{
			Prs = ["https://github.com/elastic/elasticsearch/pull/100"],
			Output = output,
			Owner = "acme-corp",
			Repo = "elasticsearch",
			Branch = "8.x"
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		handler
			.RequestedPaths
			.Should()
			.Contain(
				p => p.Contains("/acme-corp/elasticsearch/8.x/", StringComparison.Ordinal) && p.EndsWith(
					"/100.yaml",
					StringComparison.Ordinal
				)
			);
	}

	[Test]
	public async Task OptionMode_OwnerFromCombinedRepo_ProbesFromThatPool()
	{
		var handler = ProbeHandler();
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, Fetcher(handler));
		var output = OutputPath();

		var input = new BundleChangelogsArguments
		{
			Prs = ["https://github.com/elastic/widget/pull/100"],
			Output = output,
			Repo = "acme-corp/widget"
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		handler.RequestedPaths.Should().Contain(p => p.Contains("/acme-corp/widget/main/", StringComparison.Ordinal));
	}

	[Test]
	public async Task OptionMode_NoResolvableRepo_FallsBackToLocal()
	{
		var localDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog");
		FileSystem.Directory.CreateDirectory(localDir);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(localDir, "1-local.yaml"),
			EntryAlpha,
			TestContext.Current!.Execution.CancellationToken
		);

		var configContent =
			$"""
			bundle:
			  directory: {localDir}
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var handler = ProbeHandler();
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext, Fetcher(handler));
		var output = OutputPath();

		var input = new BundleChangelogsArguments { Config = configPath, Output = output, All = true };

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		handler.RequestedPaths.Should().BeEmpty("local fallback must not reach the CDN");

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
			      name: 1-local.yaml
			      checksum: {sha1}
			    type: feature
			    title: Alpha
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task OptionMode_UseLocalChangelogs_ForcesLocalEvenWithResolvableRepo()
	{
		var localDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog");
		FileSystem.Directory.CreateDirectory(localDir);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(localDir, "1-local.yaml"),
			EntryAlpha,
			TestContext.Current!.Execution.CancellationToken
		);

		var configContent =
			$"""
			bundle:
			  directory: {localDir}
			  repo: elasticsearch
			  use_local_changelogs: true
			""";
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var handler = ProbeHandler();
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext, Fetcher(handler));
		var output = OutputPath();

		var input = new BundleChangelogsArguments
		{
			Config = configPath,
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "*", Lifecycle = "*" }],
			Output = output
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		handler.RequestedPaths.Should().BeEmpty("use_local_changelogs must not reach the CDN");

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
			    title: Alpha
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task CdnAll_ReturnsError()
	{
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, Fetcher());

		var input = new BundleChangelogsArguments { All = true, Output = OutputPath(), Repo = "elasticsearch" };

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  --all is not supported when sourcing changelog entries from the CDN, because entries are fetched by key (one per PR) and there is no pool enumeration. Pass --force-local or --directory to bundle from a local checkout instead."
			);
	}

	[Test]
	public async Task CdnInputProducts_ReturnsError()
	{
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, Fetcher());

		var input = new BundleChangelogsArguments
		{
			InputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }],
			Output = OutputPath(),
			Repo = "elasticsearch"
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  --input-products is not supported when sourcing changelog entries from the CDN, because entries are fetched by key (one per PR) and there is no pool enumeration. Pass --force-local or --directory to bundle from a local checkout instead."
			);
	}

	[Test]
	public async Task CdnIssues_ReturnsError()
	{
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, Fetcher());

		var input = new BundleChangelogsArguments
		{
			Issues = ["https://github.com/elastic/elasticsearch/issues/42"],
			Output = OutputPath(),
			Repo = "elasticsearch"
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  --issues is not supported when sourcing changelog entries from the CDN, because entries are fetched by key (one per PR) and there is no pool enumeration. Pass --force-local or --directory to bundle from a local checkout instead."
			);
	}

	[Test]
	public async Task ProbeMiss_WarnsAndSkips()
	{
		// A 404 probe for a PR with no changelog entry warns and skips; the other entry is still included.
		// One request per PR (no retries on 404).
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/100.yaml", StringComparison.Ordinal))
				return Yaml(EntryAlpha);
			return new HttpResponseMessage(HttpStatusCode.NotFound); // 999 has no entry
		});
		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);
		var output = OutputPath();

		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Prs = ["https://github.com/elastic/elasticsearch/pull/100", "https://github.com/elastic/elasticsearch/pull/999"],
				Output = output,
				Repo = "elasticsearch"
			},
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue("probe miss is a warn, not a fatal error");
		Collector.Errors.Should().Be(0);
		// 404 is authoritative on the probe path — not retried.
		handler
			.RequestedPaths
			.Count(p => p.EndsWith("/999.yaml", StringComparison.Ordinal))
			.Should()
			.Be(1, "404 must not be retried on the probe path");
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
			      name: 100.yaml
			      checksum: {sha1}
			    type: feature
			    title: Alpha
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task ProbedEntry_5xxTransient_Retried()
	{
		// A transient 5xx on the probe path uses the retry budget; the final content is returned.
		var callCount = 0;
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.Contains("/100.yaml", StringComparison.Ordinal))
			{
				callCount++;
				if (callCount < 3)
					return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
				return Yaml(EntryAlpha);
			}
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});
		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, maxAttempts: 4, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);

		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Prs = ["https://github.com/elastic/elasticsearch/pull/100"],
				Output = OutputPath(),
				Repo = "elasticsearch"
			},
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		callCount.Should().BeGreaterThan(1, "5xx must be retried");
	}

	[Test]
	public async Task MarkerEntry_ResolvesDepthOne()
	{
		// PR 200 is a marker pointing to PR 100 (the primary). Bundling PR 200 should resolve to the Alpha entry.
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/100.yaml", StringComparison.Ordinal))
				return Yaml(EntryAlpha);
			if (path.EndsWith("/200.yaml", StringComparison.Ordinal))
				return Yaml(MarkerFor(100));
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});
		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);

		var output = OutputPath();
		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Prs = ["https://github.com/elastic/elasticsearch/pull/200"],
				Output = output,
				Repo = "elasticsearch"
			},
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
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
			      name: 100.yaml
			      checksum: {sha1}
			    type: feature
			    title: Alpha
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	[Arguments("pull/100")]
	[Arguments("pull/200")]
	public async Task IgnoredEntry_CountsAsAbsent_AndIsNotBundled(string requestedPr)
	{
		// 100 is ignored itself, or 200 is a marker whose parent 100 is ignored: either way the PR has no usable file.
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/100.yaml", StringComparison.Ordinal))
				return Yaml("ignore: true\n" + EntryAlpha);
			if (path.EndsWith("/200.yaml", StringComparison.Ordinal))
				return Yaml(MarkerFor(100));
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});
		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);

		var output = OutputPath();
		_ = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Prs = [$"https://github.com/elastic/elasticsearch/{requestedPr}"],
				Output = output,
				Repo = "elasticsearch"
			},
			TestContext.Current!.Execution.CancellationToken
		);

		FileSystem.File.Exists(output).Should().BeFalse("an ignored file is not bundled");
		Collector.Diagnostics.Should().NotContain(d => d.Message.Contains("Alpha", StringComparison.Ordinal));
	}

	[Test]
	public async Task MarkerEntry_DuplicateMarkersToSameParent_OneEntryInBundle()
	{
		// PRs 200 and 201 are both markers for PR 100. Bundling both should yield one Alpha entry.
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/100.yaml", StringComparison.Ordinal))
				return Yaml(EntryAlpha);
			if (path.EndsWith("/200.yaml", StringComparison.Ordinal) || path.EndsWith("/201.yaml", StringComparison.Ordinal))
				return Yaml(MarkerFor(100));
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});
		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);

		var output = OutputPath();
		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Prs = ["https://github.com/elastic/elasticsearch/pull/200", "https://github.com/elastic/elasticsearch/pull/201"],
				Output = output,
				Repo = "elasticsearch"
			},
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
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
			      name: 100.yaml
			      checksum: {sha1}
			    type: feature
			    title: Alpha
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			    prs:
			      - "https://github.com/elastic/elasticsearch/pull/100"
			"""
		);
	}

	[Test]
	public async Task MarkerEntry_Chain_FailsBundle()
	{
		// Marker chains (marker → marker) are hard errors.
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/200.yaml", StringComparison.Ordinal))
				return Yaml(MarkerFor(100));
			if (path.EndsWith("/100.yaml", StringComparison.Ordinal))
				return Yaml(MarkerFor(99)); // 100 is also a marker
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});
		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);

		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Prs = ["https://github.com/elastic/elasticsearch/pull/200"],
				Output = OutputPath(),
				Repo = "elasticsearch"
			},
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error  Marker chain detected: '200.yaml' → '100.yaml' is also a marker. Marker chains are not allowed.");
	}

	[Test]
	public async Task MarkerEntry_ParentMissing_FailsBundle()
	{
		// A marker whose parent doesn't exist is a hard error (the pipeline promises the parent exists).
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/200.yaml", StringComparison.Ordinal))
				return Yaml(MarkerFor(100));
			return new HttpResponseMessage(HttpStatusCode.NotFound); // 100.yaml missing
		});
		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);

		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Prs = ["https://github.com/elastic/elasticsearch/pull/200"],
				Output = OutputPath(),
				Repo = "elasticsearch"
			},
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Changelog entry '200.yaml' is a marker pointing to PR 100, but that entry does not exist in elastic/elasticsearch/main."
			);
	}

	[Test]
	public async Task ProfileSourceGithubRelease_EmitsDeprecationWarning()
	{
		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		// language=yaml
		var configContent = """
			bundle:
			  output_directory: PLACEHOLDER
			  profiles:
			    es-release:
			      source: github_release
			      product: elasticsearch
			""".Replace(
			"PLACEHOLDER",
			outputDir
		);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var config = (await configLoader.LoadChangelogConfigurationRequired(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning {repo}/Guid_1/changelog.yml bundle.profiles.es-release.source is deprecated. Use bundle.releases.github to map release tags to profiles instead."
			);
	}

	// language=yaml
	private const string NoteKnownIssueMain =
		"""
		title: Known issue on main
		type: known-issue
		products:
		  - product: elasticsearch
		    versions:
		      - 9.3.0
		    lifecycle: ga
		""";

	// language=yaml
	private const string NoteKnownIssue94 =
		"""
		title: Known issue on 9.4 branch (backport)
		type: known-issue
		products:
		  - product: elasticsearch
		    versions:
		      - 9.3.0
		    lifecycle: ga
		""";

	// language=yaml
	private const string NoteKnownIssueFeature =
		"""
		title: Known issue on feature branch
		type: known-issue
		products:
		  - product: elasticsearch
		    versions:
		      - 9.3.0
		    lifecycle: ga
		""";

	[Test]
	public async Task BackportCollision_MainBranchWins_WarnAndKeepMain()
	{
		// notes-9.3.0.json lists both main/note-known-issue.yml and 9.4/note-known-issue.yml.
		// The fetcher requests note-known-issue.yml twice (same leaf URL), returning main content first
		// and 9.4-branch content second. The backport rule must keep the main copy and warn about the 9.4 copy.
		var callCount = new Dictionary<string, int>(StringComparer.Ordinal);
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/registry.json", StringComparison.Ordinal))
				return Json(RegistryJson);
			if (path.EndsWith("notes-9.3.0.json", StringComparison.Ordinal))
				return Json(/*lang=json,strict*/
					"""{"schema_version":1,"notes":[{"path":"main/note-known-issue.yml","bundle_seq":0},{"path":"9.4/note-known-issue.yml","bundle_seq":0}]}"""
				);
			if (path.EndsWith("note-known-issue.yml", StringComparison.Ordinal))
			{
				callCount.TryGetValue(path, out var n);
				callCount[path] = n + 1;
				// First fetch → main content; second fetch → 9.4-branch content (simulates differing backport content).
				return n == 0 ? Yaml(NoteKnownIssueMain) : Yaml(NoteKnownIssue94);
			}
			if (path.EndsWith("1-alpha.yaml", StringComparison.Ordinal))
				return Yaml(EntryAlpha);
			if (path.EndsWith("2-bravo.yaml", StringComparison.Ordinal))
				return Yaml(EntryBravo);
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});

		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);
		var output = OutputPath();

		var input = new BundleChangelogsArguments
		{
			Prs = ["https://github.com/elastic/elasticsearch/pull/100"],
			Output = output,
			Repo = "elasticsearch",
			OutputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }]
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);

		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		// Only the main-branch note title should appear once.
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
			      name: main/note-known-issue.yml
			      checksum: {sha1}
			    type: known-issue
			    title: Known issue on main
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task BackportCollision_NoMainOrMaster_KeepsOrdinalFirst()
	{
		// When neither branch is main/master, the alphabetically-first path wins.
		// "9.4/note-known-issue.yml" < "feature/note-known-issue.yml" lexicographically.
		var callCount = new Dictionary<string, int>(StringComparer.Ordinal);
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/registry.json", StringComparison.Ordinal))
				return Json(RegistryJson);
			if (path.EndsWith("notes-9.3.0.json", StringComparison.Ordinal))
				return Json(/*lang=json,strict*/
					"""{"schema_version":1,"notes":[{"path":"9.4/note-known-issue.yml","bundle_seq":0},{"path":"feature/note-known-issue.yml","bundle_seq":0}]}"""
				);
			if (path.EndsWith("note-known-issue.yml", StringComparison.Ordinal))
			{
				callCount.TryGetValue(path, out var n);
				callCount[path] = n + 1;
				return n == 0 ? Yaml(NoteKnownIssue94) : Yaml(NoteKnownIssueFeature);
			}
			if (path.EndsWith("1-alpha.yaml", StringComparison.Ordinal))
				return Yaml(EntryAlpha);
			if (path.EndsWith("2-bravo.yaml", StringComparison.Ordinal))
				return Yaml(EntryBravo);
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});

		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);
		var output = OutputPath();

		var input = new BundleChangelogsArguments
		{
			Prs = ["https://github.com/elastic/elasticsearch/pull/100"],
			Output = output,
			Repo = "elasticsearch",
			OutputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }]
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);

		var bundle = await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken);
		// "9.4/note-known-issue.yml" sorts before "feature/note-known-issue.yml".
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
			      name: 9.4/note-known-issue.yml
			      checksum: {sha1}
			    type: known-issue
			    title: Known issue on 9.4 branch (backport)
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	[Test]
	public async Task BackportCollision_IdenticalContent_ChecksumDedupHandlesIt()
	{
		// Same leaf on two branches, identical content → same checksum → existing checksum dedup
		// removes the duplicate; the backport rule emits no warning since DeduplicateNotesByLeaf
		// sees two entries but the second is absorbed by seen.Add(checksum) before reaching combined.
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			if (path.EndsWith("/registry.json", StringComparison.Ordinal))
				return Json(RegistryJson);
			if (path.EndsWith("notes-9.3.0.json", StringComparison.Ordinal))
				return Json(/*lang=json,strict*/
					"""{"schema_version":1,"notes":[{"path":"main/note-known-issue.yml","bundle_seq":0},{"path":"9.4/note-known-issue.yml","bundle_seq":0}]}"""
				);
			if (path.EndsWith("note-known-issue.yml", StringComparison.Ordinal))
				return Yaml(NoteKnownIssueMain); // identical for both branch fetches
			if (path.EndsWith("1-alpha.yaml", StringComparison.Ordinal))
				return Yaml(EntryAlpha);
			if (path.EndsWith("2-bravo.yaml", StringComparison.Ordinal))
				return Yaml(EntryBravo);
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});

		var fetcher = new CdnChangelogEntryFetcher(new TestLoggerFactory(), handler, sleep: (_, _) => Task.CompletedTask);
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, null, fetcher);
		var output = OutputPath();

		var input = new BundleChangelogsArguments
		{
			Prs = ["https://github.com/elastic/elasticsearch/pull/100"],
			Output = output,
			Repo = "elasticsearch",
			OutputProducts = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }]
		};

		var result = await service.BundleChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);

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
			      name: main/note-known-issue.yml
			      checksum: {sha1}
			    type: known-issue
			    title: Known issue on main
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.3.0
			        lifecycle: ga
			"""
		);
	}

	private static HttpResponseMessage Json(string body) =>
		new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

	private static HttpResponseMessage Yaml(string body) =>
		new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "text/yaml") };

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
