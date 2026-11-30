// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

public class BundleAmendValidationTests : ChangelogTestBase
{
	// language=yaml
	private const string LateEntry =
		"""
		title: Late addition
		type: enhancement
		products:
		  - product: elasticsearch
		    target: 9.3.0
		""";

	[Test]
	public async Task Amend_ParentNotInRegistry_FailsWithoutWriting()
	{
		var bundlePath = await WriteParentAsync();
		var service = Service(StubBundleRegistryHandler.Listing("9.2.0.yaml"));

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml '9.3.0.yaml' has not been released: it is not listed in the published bundle registry for elasticsearch. A bundle can only be amended after its release is published. To change an unreleased version, add or edit its changelog files; the release bundle picks them up."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_ProductHasNoRegistry_IsNotReleased()
	{
		var bundlePath = await WriteParentAsync();
		var service = Service(new StubBundleRegistryHandler(HttpStatusCode.NotFound));

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml '9.3.0.yaml' has not been released: it is not listed in the published bundle registry for elasticsearch. A bundle can only be amended after its release is published. To change an unreleased version, add or edit its changelog files; the release bundle picks them up."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_RegistryUnavailable_FailsInsteadOfAssumingReleased()
	{
		var bundlePath = await WriteParentAsync();
		var service = Service(new StubBundleRegistryHandler(HttpStatusCode.InternalServerError));

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml Cannot confirm that '9.3.0.yaml' was released: Could not fetch the changelog registry from https://d10xozp44eyz7q.cloudfront.net/bundle/elasticsearch/registry.json: Response status code does not indicate success: 500 (Internal Server Error)."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_DryRun_StillRequiresRelease()
	{
		var bundlePath = await WriteParentAsync();
		var service = Service(StubBundleRegistryHandler.Listing("9.2.0.yaml"));

		var result = await service.AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)) with { DryRun = true },
			Ct
		);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	[Test]
	public async Task Amend_AddedEntryForOtherProduct_Fails()
	{
		var bundlePath = await WriteParentAsync();
		var service = Service(StubBundleRegistryHandler.Listing("9.3.0.yaml"));
		// language=yaml
		const string kibanaEntry =
			"""
			title: Kibana change
			type: enhancement
			products:
			  - product: kibana
			    target: 9.3.0
			""";

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(kibanaEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/late.yaml The changelog lists products [kibana] but the bundle is for [elasticsearch]."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_AddedEntryAlreadyInBundle_Fails()
	{
		// language=yaml
		const string existingEntry =
			"""
			title: Existing
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			""";
		var checksum = ChangelogBundlingService.ComputeSha1(existingEntry);
		var bundlePath = await WriteParentAsync(checksum);
		var service = Service(StubBundleRegistryHandler.Listing("9.3.0.yaml"));

		var result = await service.AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(existingEntry, "existing.yaml")),
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/existing.yaml 'existing.yaml' is already in the bundle with identical content.");
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_ReleasedParent_WritesAmend()
	{
		var bundlePath = await WriteParentAsync();
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml");
		var service = Service(handler);

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
		AmendFiles(bundlePath).Should().HaveCount(1);
		handler.RequestedPaths.Should().Equal("/bundle/elasticsearch/registry.json");
	}

	private static CancellationToken Ct => TestContext.Current!.Execution.CancellationToken;

	private ChangelogBundleAmendService Service(StubBundleRegistryHandler handler) =>
		new(LoggerFactory, FileSystem, bundleFetcher: new CdnChangelogFetcher(LoggerFactory, FileSystem, handler));

	private static AmendBundleArguments ArgumentsFor(string bundlePath, string addFile) =>
		new() { BundlePath = bundlePath, AddFiles = [addFile], ForceLocal = true };

	private IReadOnlyList<string> AmendFiles(string bundlePath) => ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);

	private async Task<string> WriteParentAsync(string checksum = "abc123")
	{
		var dir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir);
		var path = FileSystem.Path.Join(dir, "9.3.0.yaml");
		// language=yaml
		var yaml =
			$"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			entries:
			  - file:
			      name: existing.yaml
			      checksum: {checksum}
			    type: feature
			    title: Existing
			    products:
			      - product: elasticsearch
			        target: 9.3.0
			""";
		await FileSystem.File.WriteAllTextAsync(path, yaml, Ct);
		return path;
	}

	private async Task<string> WriteChangelogAsync(string content, string fileName = "late.yaml")
	{
		var dir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir);
		var path = FileSystem.Path.Join(dir, fileName);
		await FileSystem.File.WriteAllTextAsync(path, content, Ct);
		return path;
	}
}
