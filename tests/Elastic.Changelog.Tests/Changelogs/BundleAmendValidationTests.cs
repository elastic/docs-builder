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
		handler.RequestedPaths.Should().Equal("/bundle/elasticsearch/registry.json", "/bundle/elasticsearch/registry.json");
	}

	[Test]
	public async Task Amend_MalformedRegistry_FailsAsUnavailable()
	{
		var bundlePath = await WriteParentAsync();
		var service = Service(StubBundleRegistryHandler.WithRegistryBody("""{ "schema_version": 1, "bundles": [ null ] }"""));

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml Cannot confirm that '9.3.0.yaml' was released: The changelog registry at https://d10xozp44eyz7q.cloudfront.net/bundle/elasticsearch/registry.json has a missing or invalid bundle list."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_AddedEntryAlreadyInPublishedAmend_Fails()
	{
		// The checkout holds only the parent: the published amend is not on disk
		var bundlePath = await WriteParentAsync();
		var handler = PublishedAmendHandler(ChangelogBundlingService.ComputeSha1(LateEntry), "late.yaml");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/late.yaml 'late.yaml' is already in the bundle with identical content.");
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_PublishedAmendNotOnDisk_NextNumberSkipsIt()
	{
		var bundlePath = await WriteParentAsync();
		var handler = PublishedAmendHandler(ChangelogBundlingService.ComputeSha1(LateEntry), "late.yaml");
		// language=yaml
		const string anotherEntry =
			"""
			title: Another addition
			type: enhancement
			products:
			  - product: elasticsearch
			    target: 9.3.0
			""";

		var result = await Service(handler).AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(anotherEntry, "another.yaml")),
			Ct
		);

		result.Should().BeTrue();
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-2.yaml");
	}

	[Test]
	public async Task Amend_AddedEntryCopiedUnderAnotherName_Fails()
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
		var bundlePath = await WriteParentAsync(ChangelogBundlingService.ComputeSha1(existingEntry));
		var service = Service(StubBundleRegistryHandler.Listing("9.3.0.yaml"));

		var result = await service.AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(existingEntry, "copy.yaml")),
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/copy.yaml 'copy.yaml' has identical content to 'existing.yaml', which is already in the bundle."
			);
	}

	// ── entry checks that need changelog.yml ──────────────────────────────────────────────────

	// language=yaml
	private const string ValidationConfig =
		"""
		pivot:
		  types:
		    feature:
		    bug-fix:
		    breaking-change:
		    enhancement:
		  areas:
		    search: "area:search"
		""";

	[Test]
	public async Task Amend_AddedEntryWithUnknownArea_FailsWhenConfigured()
	{
		var bundlePath = await WriteParentAsync();
		// language=yaml
		const string entry =
			"""
			title: Late addition
			type: enhancement
			products:
			  - product: elasticsearch
			areas:
			  - not-an-area
			""";

		var result = await ServiceWithConfig("9.3.0.yaml").AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(entry)),
			Ct
		);

		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/Guid_1/late.yaml area 'not-an-area' is not valid; expected one of: search");
		result.Should().BeFalse();
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_AddedEntryWithLongTitle_WarnsButIsAdded()
	{
		var bundlePath = await WriteParentAsync();
		var entry = $"title: {new string('x', 81)}\ntype: enhancement\nproducts:\n  - product: elasticsearch\n";

		var result = await ServiceWithConfig("9.3.0.yaml").AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(entry)),
			Ct
		);

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("warning {repo}/Guid_1/late.yaml title exceeds 80 characters (current: 81)");
		AmendFiles(bundlePath).Should().HaveCount(1);
	}

	[Test]
	public async Task Amend_AddedEntryWhoseFileNameAndPrDisagree_Fails()
	{
		var bundlePath = await WriteParentAsync();
		var entry = LateEntry + "\npr: \"123\"\n";

		var result = await ServiceWithConfig("9.3.0.yaml").AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(entry, "124.yaml")),
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning {repo}/Guid_1/124.yaml products[].target is obsolete; use products[].versions in a note file
			error {repo}/Guid_1/124.yaml pr: 123 does not match the PR number in the filename (124)
			"""
			);
	}

	[Test]
	public async Task Amend_AddedEntryWithMisspelledSecondProduct_Fails()
	{
		var bundlePath = await WriteParentAsync();
		// language=yaml
		const string entry =
			"""
			title: Late addition
			type: enhancement
			products:
			  - product: elasticsearch
			  - product: kibanna
			""";

		var result = await ServiceWithConfig("9.3.0.yaml").AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(entry)),
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/late.yaml product 'kibanna' is not in the list of available products from config/products.yml. Available products: cloud-hosted, cloud-serverless, elasticsearch, kibana, security"
			);
	}

	[Test]
	public async Task Amend_AddedNoteWithVersions_IsCheckedAsANote()
	{
		var bundlePath = await WriteParentAsync();
		// language=yaml
		const string note =
			"""
			title: Known issue
			type: known-issue
			products:
			  - product: elasticsearch
			    versions:
			      - 9.3.0
			""";

		var result = await ServiceWithConfig("9.3.0.yaml").AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(note, "note-known-issue.yml")),
			Ct
		);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
	}

	private static CancellationToken Ct => TestContext.Current!.Execution.CancellationToken;

	private StubBundleRegistryHandler PublishedAmendHandler(string checksum, string entryFileName)
	{
		// language=yaml
		var amend =
			$"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			entries:
			  - file:
			      name: {entryFileName}
			      checksum: {checksum}
			    type: enhancement
			    title: Late addition
			    products:
			      - product: elasticsearch
			        target: 9.3.0
			""";
		return StubBundleRegistryHandler.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml").WithFile("elasticsearch", "9.3.0.amend-1.yaml", amend);
	}

	private ChangelogBundleAmendService ServiceWithConfig(params string[] listedFiles)
	{
		var directory = FileSystem.Path.Join(FileSystem.Directory.GetCurrentDirectory(), "docs");
		FileSystem.Directory.CreateDirectory(directory);
		FileSystem.File.WriteAllText(FileSystem.Path.Join(directory, "changelog.yml"), ValidationConfig);
		return new ChangelogBundleAmendService(
			LoggerFactory,
			FileSystem,
			ConfigurationContext,
			bundleFetcher: new CdnChangelogFetcher(LoggerFactory, FileSystem, StubBundleRegistryHandler.Listing(listedFiles))
		);
	}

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
