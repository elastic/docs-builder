// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using CsCheck;
using Elastic.Changelog.Reconciliation;
using Elastic.Changelog.Tests.Reconciliation;
using Elastic.Changelog.Uploading;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// One in-memory release-notes store, written by the authoring services and read by a docs build: bundles are uploaded, reconciled
/// into the registry and fetched through the CDN of the same world, with no S3, no network and no process environment.
/// </summary>
public class ChangelogWorldTests() : ChangelogTestBase()
{
	private sealed class CdnEnvironment : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) =>
			name == ChangelogCdn.BaseUrlEnvironmentVariable ? "https://cdn.example.test" : null;
		public bool IsRunningOnCI => false;
	}

	private static string Bundle(string target, string title) =>
		// language=yaml
		$"""
		products:
		- product: elasticsearch
		  target: {target}
		  repo: elasticsearch
		  owner: elastic
		entries:
		- type: enhancement
		  title: {title}
		  products:
		  - product: elasticsearch
		    target: {target}
		  prs:
		  - "100"
		""";

	[Test]
	public async Task UploadedAndReconciledBundles_AreWhatADocsBuildFetchesFromTheCdn()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = new ChangelogWorld();
		var bundleDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(bundleDir);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(bundleDir, "elasticsearch-9.3.0.yaml"),
			Bundle("9.3.0", "Faster search"),
			ct
		);
		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.Join(bundleDir, "elasticsearch-9.4.0.yaml"),
			Bundle("9.4.0", "Smaller indices"),
			ct
		);

		var uploadService = new ChangelogUploadService(NullLoggerFactory.Instance, fileSystem: FileSystem, s3Client: world.Client);
		var targets = uploadService.DiscoverBundleUploadTargets(Collector, bundleDir);
		foreach (var target in targets)
			world.Publish(target.S3Key, await FileSystem.File.ReadAllTextAsync(target.LocalPath, ct));
		var outcome = await world.ReconcileBundlesAsync("elasticsearch", ct);

		var fetcher = new ReleaseNotesFetcher(NullLoggerFactory.Instance, FileSystem, new CdnEnvironment(), world);
		var fetched = await fetcher.FetchAsync(Collector, ["elasticsearch"], ctx: ct);

		outcome.Should().Be(GroupReconcileOutcome.Written);
		Collector.Errors.Should().Be(0);
		fetched
			.BundlesByProduct["elasticsearch"]
			.SelectMany(b => b.Entries)
			.Select(e => e.Title)
			.Should()
			.BeEquivalentTo(["Faster search", "Smaller indices"]);
		world.CdnRequests.Should().Contain("/bundle/elasticsearch/registry.json");
	}

	[Test]
	public async Task AProductThatWasNeverPublished_IsNotFoundOnTheCdnOfTheWorld()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = new ChangelogWorld();
		var fetcher = new ReleaseNotesFetcher(NullLoggerFactory.Instance, FileSystem, new CdnEnvironment(), world);

		var fetched = await fetcher.FetchAsync(Collector, ["kibana"], ctx: ct);

		fetched.NotFoundDeclaredProducts.Should().ContainSingle().Which.Should().Be("kibana");
		Collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task AnyNumberOfBundles_RoundTripFromUploadToTheCdn()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		await Gen.Int[1, 5].SampleAsync(
			async count =>
			{
				var world = new ChangelogWorld();
				var bundleDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
				FileSystem.Directory.CreateDirectory(bundleDir);
				var titles = Enumerable.Range(0, count).Select(i => $"Change {i}").ToArray();
				for (var i = 0; i < count; i++)
					await FileSystem.File.WriteAllTextAsync(
						FileSystem.Path.Join(bundleDir, $"elasticsearch-9.{i}.0.yaml"),
						Bundle($"9.{i}.0", titles[i]),
						ct
					);

				var uploadService = new ChangelogUploadService(NullLoggerFactory.Instance, fileSystem: FileSystem, s3Client: world.Client);
				foreach (var target in uploadService.DiscoverBundleUploadTargets(Collector, bundleDir))
					world.Publish(target.S3Key, await FileSystem.File.ReadAllTextAsync(target.LocalPath, ct));
				_ = await world.ReconcileBundlesAsync("elasticsearch", ct);
				var fetcher = new ReleaseNotesFetcher(NullLoggerFactory.Instance, FileSystem, new CdnEnvironment(), world);
				var fetched = await fetcher.FetchAsync(Collector, ["elasticsearch"], ctx: ct);

				Collector.Errors.Should().Be(0);
				fetched.BundlesByProduct["elasticsearch"].SelectMany(b => b.Entries).Select(e => e.Title).Should().BeEquivalentTo(titles);
			},
			iter: 5,
			seed: Gen.Seed.Single()
		);
	}
}
