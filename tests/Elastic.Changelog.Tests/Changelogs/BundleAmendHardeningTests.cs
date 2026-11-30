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

/// <summary>
/// <c>changelog bundle-amend</c> against published amends: every product tree the amend is uploaded to, the amends that are
/// published but not on disk, and the ways a registry or a download can fail.
/// </summary>
public class BundleAmendHardeningTests : ChangelogTestBase
{
	// language=yaml
	private const string LateEntry =
		"""
		title: Late addition
		type: enhancement
		products:
		  - product: elasticsearch
		""";

	// language=yaml
	private const string ExistingEntry =
		"""
		title: Existing
		type: feature
		products:
		  - product: elasticsearch
		""";

	private static CancellationToken Ct => TestContext.Current!.Execution.CancellationToken;

	// ── every product tree ────────────────────────────────────────────────────────────────────

	[Test]
	public async Task Amend_AmendPublishedInAnotherProductTree_NextNumberSkipsIt()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("kibana", "9.3.0.amend-1.yaml", AmendYaml("other.yaml", "def456", "elasticsearch", "kibana"));

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-2.yaml");
		handler
			.RequestedPaths
			.Should()
			.Equal("/bundle/elasticsearch/registry.json", "/bundle/kibana/registry.json", "/bundle/kibana/9.3.0.amend-1.yaml");
	}

	[Test]
	public async Task Amend_AddedEntryAlreadyInAnotherProductTreesAmend_Fails()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile(
				"kibana",
				"9.3.0.amend-1.yaml",
				AmendYaml("late.yaml", ChangelogBundlingService.ComputeSha1(LateEntry), "elasticsearch", "kibana")
			);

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
	public async Task Amend_SameNamedAmendsThatDifferBetweenTrees_Fails()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-1.yaml", AmendYaml("one.yaml", "aaa111", "elasticsearch", "kibana"))
			.WithFile("kibana", "9.3.0.amend-1.yaml", AmendYaml("two.yaml", "bbb222", "elasticsearch", "kibana"));

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml The published amend '9.3.0.amend-1.yaml' differs between the elasticsearch and kibana trees. Upload would overwrite one of them; resolve the difference before amending this bundle."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_OneProductTreeUnreadable_Fails()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml").WithProductRegistryStatus(
			"kibana",
			HttpStatusCode.InternalServerError
		);

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml Cannot read the published amends of '9.3.0.yaml' in every product tree it is uploaded to: kibana: Could not fetch the changelog registry from https://d10xozp44eyz7q.cloudfront.net/bundle/kibana/registry.json: Response status code does not indicate success: 500 (Internal Server Error)."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_ParentNotPublishedInOneProductTree_WarnsAndWrites()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml").WithProductRegistry("kibana", "9.2.0.yaml");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning {repo}/Guid_1/9.3.0.yaml '9.3.0.yaml' is not listed in the published bundle registry for kibana. The amend is uploaded to those products without a published parent."
			);
		AmendFiles(bundlePath).Should().HaveCount(1);
	}

	// ── downloads and registries that fail ────────────────────────────────────────────────────

	[Test]
	public async Task Amend_PublishedAmendDownloadTimesOut_FailsWithAMessage()
	{
		var bundlePath = await WriteParentAsync("elasticsearch");
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml").WithTimeout(
			"elasticsearch",
			"9.3.0.amend-1.yaml"
		);

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml Cannot read the published amend '9.3.0.amend-1.yaml' of '9.3.0.yaml' in the elasticsearch tree: Could not fetch changelog bundle '9.3.0.amend-1.yaml' for 'elasticsearch' from https://d10xozp44eyz7q.cloudfront.net/bundle/elasticsearch/9.3.0.amend-1.yaml: The request was canceled due to the configured HttpClient.Timeout."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_RegistryWithoutBundleList_IsUnreadableNotUnpublished()
	{
		var bundlePath = await WriteParentAsync("elasticsearch");
		var service = Service(StubBundleRegistryHandler.WithRegistryBody("""{ "schema_version": 1 }"""));

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml Cannot confirm that '9.3.0.yaml' was released: The changelog registry at https://d10xozp44eyz7q.cloudfront.net/bundle/elasticsearch/registry.json has a missing or invalid bundle list."
			);
	}

	// ── a local amend next to a published one ─────────────────────────────────────────────────

	[Test]
	public async Task Amend_LocalAmendDiffersFromPublishedAmendOfTheSameName_Fails()
	{
		var bundlePath = await WriteParentAsync("elasticsearch");
		await WriteSiblingAsync(bundlePath, "9.3.0.amend-1.yaml", AmendYaml("local.yaml", "aaa111", "elasticsearch"));
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml").WithFile(
			"elasticsearch",
			"9.3.0.amend-1.yaml",
			AmendYaml("published.yaml", "bbb222", "elasticsearch")
		);

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.amend-1.yaml The local amend '9.3.0.amend-1.yaml' differs from the published amend of the same name. Restore the published copy or move the local file away, then run the command again."
			);
	}

	[Test]
	public async Task Amend_LocalAmendMatchesPublishedAmendExceptScrubbedReferences_Passes()
	{
		// The scrubber drops private references from the published copy: the same amend, so no conflict
		var bundlePath = await WriteParentAsync("elasticsearch");
		await WriteSiblingAsync(
			bundlePath,
			"9.3.0.amend-1.yaml",
			AmendYaml("same.yaml", "aaa111", "elasticsearch", prs: "      - \"https://github.com/elastic/private/pull/1\"")
		);
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml").WithFile(
			"elasticsearch",
			"9.3.0.amend-1.yaml",
			AmendYaml("same.yaml", "aaa111", "elasticsearch")
		);

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
	}

	// ── removing entries ──────────────────────────────────────────────────────────────────────

	[Test]
	public async Task Amend_RemoveEntryThatOnlyTheNotesSidecarHas_Fails()
	{
		var bundlePath = await WriteParentAsync("elasticsearch");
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
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml", "9.3.0.amend-notes.yaml").WithFile(
			"elasticsearch",
			"9.3.0.amend-notes.yaml",
			AmendYaml("note-known-issue.yml", ChangelogBundlingService.ComputeSha1(note), "elasticsearch")
		);

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(note, "note-known-issue.yml")],
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/note-known-issue.yml Changelog 'note-known-issue.yml' exists only in the .amend-notes sidecar, which the changelog scrubber owns. A numbered amend cannot remove it: the renderer applies the sidecar after the numbered amends, so the entry would stay. No changelog command removes it."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_RenameAnEntry_RemovesTheOldNameAndAddsTheNewOne()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", checksum: ChangelogBundlingService.ComputeSha1(ExistingEntry));
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml");

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
				AddFiles = [await WriteChangelogAsync(ExistingEntry, "renamed.yaml")],
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		var amend = await FileSystem.File.ReadAllTextAsync(AmendFiles(bundlePath).Single(), Ct);
		amend.Should().Contain("exclude-entries").And.Contain("name: existing.yaml").And.Contain("name: renamed.yaml");
	}

	[Test]
	public async Task Amend_AddACopyOfAnEntryThatStays_StillFails()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", checksum: ChangelogBundlingService.ComputeSha1(ExistingEntry));
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml");

		var result = await Service(handler).AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(ExistingEntry, "renamed.yaml")),
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/renamed.yaml 'renamed.yaml' has identical content to 'existing.yaml', which is already in the bundle."
			);
	}

	// ── notes added through an amend ──────────────────────────────────────────────────────────

	[Test]
	public async Task Amend_AddedNoteWithOnlyAWildcardVersion_Fails()
	{
		var bundlePath = await WriteParentAsync("elasticsearch");
		// language=yaml
		const string note =
			"""
			title: Known issue
			type: known-issue
			products:
			  - product: elasticsearch
			    versions:
			      - "*"
			""";

		var result = await ServiceWithConfig("9.3.0.yaml").AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(note, "note-known-issue.yml")),
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/note-known-issue.yml products[0].versions lists no concrete release version: a wildcard does not say which release the note applies to"
			);
	}

	// ── helpers ───────────────────────────────────────────────────────────────────────────────

	// language=yaml
	private const string ValidationConfig =
		"""
		pivot:
		  types:
		    feature:
		    bug-fix:
		    breaking-change:
		    enhancement:
		    known-issue:
		""";

	private ChangelogBundleAmendService Service(StubBundleRegistryHandler handler) =>
		new(LoggerFactory, FileSystem, bundleFetcher: new CdnChangelogFetcher(LoggerFactory, FileSystem, handler));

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

	private static AmendBundleArguments ArgumentsFor(string bundlePath, string addFile) =>
		new() { BundlePath = bundlePath, AddFiles = [addFile], ForceLocal = true };

	private IReadOnlyList<string> AmendFiles(string bundlePath) => ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);

	private static string AmendYaml(string entryFile, string checksum, string product, string? secondProduct = null, string? prs = null)
	{
		var products = string.Join(
			'\n',
			new[] { product, secondProduct }.OfType<string>().Select(p => $"  - product: {p}\n    target: 9.3.0")
		);
		var prsBlock = prs is null ? string.Empty : $"    prs:\n{prs}\n";
		return $"products:\n{products}\nentries:\n  - file:\n      name: {entryFile}\n      checksum: {checksum}\n    type: enhancement\n    title: Published entry\n    products:\n      - product: {product}\n        target: 9.3.0\n{prsBlock}";
	}

	private async Task<string> WriteParentAsync(string product, string? secondProduct = null, string checksum = "abc123")
	{
		var dir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir);
		var path = FileSystem.Path.Join(dir, "9.3.0.yaml");
		var products = string.Join(
			'\n',
			new[] { product, secondProduct }.OfType<string>().Select(p => $"  - product: {p}\n    target: 9.3.0")
		);
		var yaml =
			$"products:\n{products}\nentries:\n  - file:\n      name: existing.yaml\n      checksum: {checksum}\n    type: feature\n    title: Existing\n    products:\n      - product: {product}\n        target: 9.3.0\n";
		await FileSystem.File.WriteAllTextAsync(path, yaml, Ct);
		return path;
	}

	private async Task WriteSiblingAsync(string bundlePath, string fileName, string content) =>
		await FileSystem.File.WriteAllTextAsync(FileSystem.Path.Join(FileSystem.Path.GetDirectoryName(bundlePath)!, fileName), content, Ct);

	private async Task<string> WriteChangelogAsync(string content, string fileName = "late.yaml")
	{
		var dir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir);
		var path = FileSystem.Path.Join(dir, fileName);
		await FileSystem.File.WriteAllTextAsync(path, content, Ct);
		return path;
	}
}
