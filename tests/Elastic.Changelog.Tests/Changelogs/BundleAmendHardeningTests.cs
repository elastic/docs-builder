// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.IO.Abstractions;
using System.Net;
using System.Text;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Testing;
using FakeItEasy;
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
			.MatchInlineSnapshot("error {repo}/Guid_1/late.yaml 'late.yaml' is already part of 9.3.0, so there is nothing to add.");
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
				"error {repo}/Guid_1/9.3.0.yaml '9.3.0.amend-1.yaml' is published with different contents for elasticsearch and kibana, so this release can't be amended safely. Ask the docs team to bring them in line."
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
				"error {repo}/Guid_1/9.3.0.yaml Couldn't check the existing amends of 9.3.0 (kibana: the release notes service didn't respond). Try again in a few minutes. If it keeps happening, tell the docs team."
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
				"warning {repo}/Guid_1/9.3.0.yaml Not released yet: 9.3.0 for kibana. The amend only takes effect there once it is."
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
				"error {repo}/Guid_1/9.3.0.yaml Couldn't check the existing amends of 9.3.0 (elasticsearch: the release notes service didn't respond). Try again in a few minutes. If it keeps happening, tell the docs team."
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
				"error {repo}/Guid_1/9.3.0.yaml Couldn't check whether 9.3.0 is released because the release notes service returned unexpected data. Try again in a few minutes. If it keeps happening, tell the docs team."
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
				"error {repo}/Guid_1/9.3.0.amend-1.yaml Your copy of '9.3.0.amend-1.yaml' doesn't match the published one. Delete it or move it out of the folder, then run the command again. To get the published copy back, check it out from your main branch."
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
				"error {repo}/Guid_1/note-known-issue.yml 'note-known-issue.yml' was added to 9.3.0 automatically and can't be removed with an amend. Ask the docs team to remove it."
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
				"error {repo}/Guid_1/renamed.yaml 'renamed.yaml' is already part of 9.3.0 (as 'existing.yaml'), so there is nothing to add."
			);
	}

	// ── notes added through an amend ──────────────────────────────────────────────────────────

	[Test]
	public async Task Amend_AddedNoteWithBlankVersionForOneOfTwoProducts_NamesThatProduct()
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
			  - product: kibana
			    versions:
			      - " "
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
				"error {repo}/Guid_1/note-known-issue.yml This note doesn't name a release for kibana: a version of '*' or blank doesn't count. Replace it with real versions, for example versions: [9.3.0]."
			);
	}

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
				"error {repo}/Guid_1/note-known-issue.yml This note doesn't name a release for its product: a version of '*' or blank doesn't count. Replace it with real versions, for example versions: [9.3.0]."
			);
	}

	// ── a history for each product tree ───────────────────────────────────────────────────────

	private static string ExclusionAmend(string fileName, string checksum, params string[] products)
	{
		var list = string.Join("\n", products.Select(p => $"  - product: {p}\n    target: 9.3.0\n    repo: {p}\n    owner: elastic"));
		return $"products:\n{list}\nexclude-entries:\n  - file:\n      name: {fileName}\n      checksum: {checksum}\n";
	}

	[Test]
	public async Task Amend_NotesSidecarsThatDifferBetweenTrees_AreNotAConflict()
	{
		// The scrubber builds .amend-notes for each tree from the late notes of that product, so the trees can differ
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-notes.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-notes.yaml", AmendYaml("note-a.yml", "aaa111", "elasticsearch", "kibana"))
			.WithFile("kibana", "9.3.0.amend-notes.yaml", AmendYaml("note-b.yml", "bbb222", "elasticsearch", "kibana"));

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-1.yaml");
	}

	[Test]
	public async Task Amend_AmendInATreeWithoutTheParent_ReservesItsNumber()
	{
		// Only elasticsearch lists the parent; kibana lists amend-1 without it. The upload still writes to kibana.
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml").WithProductRegistry("kibana", "9.3.0.amend-1.yaml");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-2.yaml");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning {repo}/Guid_1/9.3.0.yaml Not released yet: 9.3.0 for kibana. The amend only takes effect there once it is."
			);
	}

	private StubBundleRegistryHandler OneTreeRemovedTheEntry() =>
		// elasticsearch's amend-1 removed existing.yaml; kibana has no amend, so it still has the entry
		StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("elasticsearch", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile(
				"elasticsearch",
				"9.3.0.amend-1.yaml",
				ExclusionAmend("existing.yaml", ChangelogBundlingService.ComputeSha1(ExistingEntry), "elasticsearch", "kibana")
			);

	[Test]
	public async Task Amend_EntryThatOneTreeRemovedButAnotherKept_IsADuplicateInTheOther()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: ChangelogBundlingService.ComputeSha1(ExistingEntry));

		var result = await Service(OneTreeRemovedTheEntry()).AmendBundle(
			Collector,
			ArgumentsFor(bundlePath, await WriteChangelogAsync(ExistingEntry, "copy.yaml")),
			Ct
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/copy.yaml 'copy.yaml' is already part of 9.3.0 (as 'existing.yaml'), so there is nothing to add."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_RemoveEntryThatOneTreeAlreadyRemoved_StillRemovesItFromTheOther()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: ChangelogBundlingService.ComputeSha1(ExistingEntry));

		var result = await Service(OneTreeRemovedTheEntry()).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		var amend = await FileSystem.File.ReadAllTextAsync(AmendFiles(bundlePath).Single(), Ct);
		amend.Should().Contain("exclude-entries").And.Contain("name: existing.yaml");
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-2.yaml");
	}

	[Test]
	public async Task Amend_RemoveEntryThatEveryTreeAlreadyRemoved_IsSkippedWithAWarning()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: ChangelogBundlingService.ComputeSha1(ExistingEntry));
		var excluding = ExclusionAmend("existing.yaml", ChangelogBundlingService.ComputeSha1(ExistingEntry), "elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-1.yaml", excluding)
			.WithFile("kibana", "9.3.0.amend-1.yaml", excluding);

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
				AddFiles = [await WriteChangelogAsync(LateEntry)],
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning {repo}/Guid_1/existing.yaml 'existing.yaml' is already removed by an earlier amend, so it is skipped."
			);
	}

	[Test]
	public async Task Amend_CdnParentOfAMultiProductBundle_ReadsItsOwnRegistryOnceAndCountsTheOtherTree()
	{
		var localParent = await WriteParentAsync("elasticsearch", "kibana");
		var parentYaml = await FileSystem.File.ReadAllTextAsync(localParent, Ct);
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("elasticsearch", "9.3.0.yaml", parentYaml)
			.WithFile("kibana", "9.3.0.amend-1.yaml", AmendYaml("other.yaml", "def456", "elasticsearch", "kibana"));
		var outputDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(outputDir);

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = "/bundle/elasticsearch/9.3.0.yaml",
				AddFiles = [await WriteChangelogAsync(LateEntry)],
				ForceLocal = true,
				Output = outputDir
			},
			Ct
		);

		result.Should().BeTrue($"Errors: {string.Join("; ", Collector.Diagnostics.Select(d => d.Message))}");
		FileSystem.Directory.GetFiles(outputDir).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-2.yaml");
		handler.RequestedPaths.Count(p => p == "/bundle/elasticsearch/registry.json").Should().Be(1);
		handler.RequestedPaths.Should().Contain("/bundle/kibana/registry.json");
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

	[Test]
	public async Task Amend_ParentThatCannotBeRead_IsNotReportedAsInvalidYaml()
	{
		var bundlePath = await WriteParentAsync("elasticsearch");
		var file = A.Fake<IFile>(o => o.Wrapping(FileSystem.File));
		A.CallTo(() => file.ReadAllTextAsync(bundlePath, A<CancellationToken>._)).Throws(new UnauthorizedAccessException("denied"));
		var fileSystem = A.Fake<IChangelogFileSystem>(o => o.Wrapping(FileSystem));
		A.CallTo(() => fileSystem.File).Returns(file);
		var service = new ChangelogBundleAmendService(
			LoggerFactory,
			fileSystem,
			bundleFetcher: new CdnChangelogFetcher(LoggerFactory, FileSystem, StubBundleRegistryHandler.Listing("9.3.0.yaml"))
		);

		var result = await service.AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.yaml Couldn't read '9.3.0.yaml'. Check that the file exists and that you can open it, then run the command again."
			);
		Logged.Should().Contain(m => m.Contains("Could not read") && m.Contains("UnauthorizedAccessException"));
	}

	[Test]
	public async Task Amend_LocalAmendOfOneProduct_DoesNotApplyToTheOtherProductsHistory()
	{
		// amend-1 removes existing.yaml for elasticsearch only; kibana still has the entry, so a removal is still needed there
		var checksum = ChangelogBundlingService.ComputeSha1(ExistingEntry);
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: checksum);
		var onlyElasticsearch = ExclusionAmend("existing.yaml", checksum, "elasticsearch");
		await WriteSiblingAsync(bundlePath, "9.3.0.amend-1.yaml", onlyElasticsearch);
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("elasticsearch", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-1.yaml", onlyElasticsearch);

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-1.yaml", "9.3.0.amend-2.yaml");
	}

	[Test]
	public async Task Amend_EntryOnlyOneTreesNotesHaveButAnotherTreesAmendHas_CannotBeRemoved()
	{
		// elasticsearch has the note through .amend-notes alone, so a removal cannot take it out there even though kibana's amend-1 has it
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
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
		var checksum = ChangelogBundlingService.ComputeSha1(note);
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-notes.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-notes.yaml", AmendYaml("note-known-issue.yml", checksum, "elasticsearch", "kibana"))
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("kibana", "9.3.0.amend-1.yaml", AmendYaml("note-known-issue.yml", checksum, "elasticsearch", "kibana"));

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
				"error {repo}/Guid_1/note-known-issue.yml 'note-known-issue.yml' was added to 9.3.0 automatically and can't be removed with an amend. Ask the docs team to remove it."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_AmendWithTheHighestPossibleNumber_FailsWithoutWriting()
	{
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml").WithProductRegistry("kibana", "9.3.0.amend-2147483647.yaml");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning {repo}/Guid_1/9.3.0.yaml Not released yet: 9.3.0 for kibana. The amend only takes effect there once it is.
			error  9.3.0 already has an amend with the highest possible number, so a new amend can't be numbered. Ask the docs team to look at its amends.
			"""
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_LocalAmendOfAProductWithoutThePublishedParent_StillTakesItsNumber()
	{
		// Only elasticsearch lists the parent; amend-1 on disk declares kibana alone, and the upload would overwrite it
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		await WriteSiblingAsync(bundlePath, "9.3.0.amend-1.yaml", AmendYaml("other.yaml", "def456", "kibana"));
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml").WithProductRegistry("kibana");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-1.yaml", "9.3.0.amend-2.yaml");
	}

	[Test]
	public async Task Amend_RemoveEntryThatTheNotesSidecarRecordsWithADirectory_Fails()
	{
		// The scrubber can record the file as main/note-known-issue.yml; the removal names note-known-issue.yml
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
			AmendYaml("main/note-known-issue.yml", ChangelogBundlingService.ComputeSha1(note), "elasticsearch")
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
				"error {repo}/Guid_1/note-known-issue.yml 'note-known-issue.yml' was added to 9.3.0 automatically and can't be removed with an amend. Ask the docs team to remove it."
			);
	}

	[Test]
	public async Task Amend_RemoveEntryThatALaterAmendAddedBack_RemovesIt()
	{
		// amend-1 removes existing.yaml and amend-2 adds the same file and checksum back, so the bundle has it again
		var checksum = ChangelogBundlingService.ComputeSha1(ExistingEntry);
		var bundlePath = await WriteParentAsync("elasticsearch", checksum: checksum);
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml", "9.3.0.amend-2.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-1.yaml", ExclusionAmend("existing.yaml", checksum, "elasticsearch"))
			.WithFile("elasticsearch", "9.3.0.amend-2.yaml", AmendYaml("existing.yaml", checksum, "elasticsearch"));

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		AmendFiles(bundlePath).Select(FileSystem.Path.GetFileName).Should().Equal("9.3.0.amend-3.yaml");
	}

	[Test]
	public async Task Amend_LocalNotesCopyForATreeThatListsNoSidecar_IsNotUsedForThatTree()
	{
		// The sidecar is built for each tree: a copy next to the parent says nothing about kibana, which lists none
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		await WriteSiblingAsync(
			bundlePath,
			"9.3.0.amend-notes.yaml",
			AmendYaml("late.yaml", ChangelogBundlingService.ComputeSha1(LateEntry), "elasticsearch", "kibana")
		);
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml").WithProductRegistry("kibana", "9.3.0.yaml");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task Amend_ForceRemoveByNameOfAFileThatTreesHoldInDifferentVersions_ExcludesEachVersion()
	{
		// elasticsearch still has existing.yaml (checksum abc123); kibana replaced it with another version (def456)
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		const string replaced = "products:\n  - product: elasticsearch\n    target: 9.3.0\n  - product: kibana\n    target: 9.3.0\n"
			+ "exclude-entries:\n  - file:\n      name: existing.yaml\n      checksum: abc123\n"
			+ "entries:\n  - file:\n      name: existing.yaml\n      checksum: def456\n    type: feature\n    title: Existing\n    products:\n      - product: kibana\n        target: 9.3.0\n";
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("kibana", "9.3.0.amend-1.yaml", replaced);

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments { BundlePath = bundlePath, RemoveFiles = ["existing.yaml"], Force = true, ForceLocal = true },
			Ct
		);

		result.Should().BeTrue();
		var amend = await FileSystem.File.ReadAllTextAsync(AmendFiles(bundlePath).Single(), Ct);
		amend.Should().Contain("checksum: abc123").And.Contain("checksum: def456");
	}

	[Test]
	public async Task Amend_LocalAmendOfOneProductThatDiffersFromAnotherProductsPublishedAmendOfTheSameName_Fails()
	{
		// kibana-only amend-1 on disk; elasticsearch published a different amend-1, so publishing this one would make the trees disagree
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana");
		await WriteSiblingAsync(bundlePath, "9.3.0.amend-1.yaml", AmendYaml("local.yaml", "aaa111", "kibana"));
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-1.yaml", AmendYaml("published.yaml", "bbb222", "elasticsearch"))
			.WithProductRegistry("kibana", "9.3.0.yaml");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/9.3.0.amend-1.yaml Your copy of '9.3.0.amend-1.yaml' doesn't match the published one. Delete it or move it out of the folder, then run the command again. To get the published copy back, check it out from your main branch."
			);
	}

	[Test]
	public async Task Amend_StaleLocalNotesCopyThatIsNotValidYaml_DoesNotStopTheCommand()
	{
		// The registry lists the sidecar of each tree, so the copy on disk is not read
		var bundlePath = await WriteParentAsync("elasticsearch");
		await WriteSiblingAsync(bundlePath, "9.3.0.amend-notes.yaml", "entries: [unclosed");
		var handler = StubBundleRegistryHandler.Listing("9.3.0.yaml");

		var result = await Service(handler).AmendBundle(Collector, ArgumentsFor(bundlePath, await WriteChangelogAsync(LateEntry)), Ct);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	private static readonly CompositeFormat ReplacedInKibana = CompositeFormat.Parse(
		"products:\n  - product: elasticsearch\n    target: 9.3.0\n  - product: kibana\n    target: 9.3.0\n" +
			"exclude-entries:\n  - file:\n      name: existing.yaml\n      checksum: {0}\n" +
			"entries:\n  - file:\n      name: existing.yaml\n      checksum: def456\n    type: feature\n    title: Existing\n    products:\n      - product: kibana\n        target: 9.3.0\n"
	);

	[Test]
	public async Task Amend_RemoveEntryWhoseGivenVersionIsInOneTreeOnly_AsksToUseForce()
	{
		// elasticsearch has the given version of existing.yaml; kibana replaced it with another version
		var checksum = ChangelogBundlingService.ComputeSha1(ExistingEntry);
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: checksum);
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("kibana", "9.3.0.amend-1.yaml", string.Format(CultureInfo.InvariantCulture, ReplacedInKibana, checksum));

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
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
				"error {repo}/Guid_1/existing.yaml 'existing.yaml' is in the 9.3.0 release notes in more than one version, and the file you gave is only one of them. Use --force to remove every version."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_ForceRemoveEntryWhoseGivenVersionIsInOneTreeOnly_ExcludesEveryVersion()
	{
		var checksum = ChangelogBundlingService.ComputeSha1(ExistingEntry);
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: checksum);
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml")
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("kibana", "9.3.0.amend-1.yaml", string.Format(CultureInfo.InvariantCulture, ReplacedInKibana, checksum));

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
				Force = true,
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeTrue();
		var amend = await FileSystem.File.ReadAllTextAsync(AmendFiles(bundlePath).Single(), Ct);
		amend.Should().Contain($"checksum: {checksum}").And.Contain("checksum: def456");
	}

	[Test]
	public async Task Amend_RemoveEntryWhoseGivenVersionOneTreeRemovedAndAnotherTreeReplaced_IsNotSkippedAsRemoved()
	{
		// elasticsearch removed the given version; kibana replaced it with another version, which is still in its release notes
		var checksum = ChangelogBundlingService.ComputeSha1(ExistingEntry);
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: checksum);
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile("elasticsearch", "9.3.0.amend-1.yaml", ExclusionAmend("existing.yaml", checksum, "elasticsearch"))
			.WithProductRegistry("kibana", "9.3.0.yaml", "9.3.0.amend-2.yaml")
			.WithFile("kibana", "9.3.0.amend-2.yaml", string.Format(CultureInfo.InvariantCulture, ReplacedInKibana, checksum));

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(ExistingEntry, "existing.yaml")],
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
				"error {repo}/Guid_1/existing.yaml 'existing.yaml' is in the 9.3.0 release notes, but its content has changed since. Use --force to remove it by file name anyway."
			);
	}

	[Test]
	public async Task Amend_RemoveEntryOfOneProductThatItsOwnTreeReplaced_StillFindsTheOldCopyInTheOtherTree()
	{
		// elasticsearch replaced existing.yaml; kibana's tree still holds the old copy, and the renderer shows every copy a tree holds
		var checksum = ChangelogBundlingService.ComputeSha1(ExistingEntry);
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: checksum);
		const string givenVersion = "title: Existing replaced\ntype: feature\nproducts:\n  - product: elasticsearch\n";
		var givenChecksum = ChangelogBundlingService.ComputeSha1(givenVersion);
		const string replacedInElasticsearch = "products:\n  - product: elasticsearch\n    target: 9.3.0\n"
			+ "exclude-entries:\n  - file:\n      name: existing.yaml\n      checksum: {0}\n"
			+ "entries:\n  - file:\n      name: existing.yaml\n      checksum: {1}\n    type: feature\n    title: Existing\n    products:\n      - product: elasticsearch\n        target: 9.3.0\n";
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile(
				"elasticsearch",
				"9.3.0.amend-1.yaml",
				string.Format(CultureInfo.InvariantCulture, replacedInElasticsearch, checksum, givenChecksum)
			)
			.WithProductRegistry("kibana", "9.3.0.yaml");

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(givenVersion, "existing.yaml")],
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
				"error {repo}/Guid_1/existing.yaml 'existing.yaml' is in the 9.3.0 release notes in more than one version, and the file you gave is only one of them. Use --force to remove every version."
			);
		AmendFiles(bundlePath).Should().BeEmpty();
	}

	[Test]
	public async Task Amend_ForceRemoveEntryOfOneProductThatItsOwnTreeReplaced_ExcludesTheOldCopyToo()
	{
		var checksum = ChangelogBundlingService.ComputeSha1(ExistingEntry);
		var bundlePath = await WriteParentAsync("elasticsearch", "kibana", checksum: checksum);
		const string givenVersion = "title: Existing replaced\ntype: feature\nproducts:\n  - product: elasticsearch\n";
		var givenChecksum = ChangelogBundlingService.ComputeSha1(givenVersion);
		const string replacedInElasticsearch = "products:\n  - product: elasticsearch\n    target: 9.3.0\n"
			+ "exclude-entries:\n  - file:\n      name: existing.yaml\n      checksum: {0}\n"
			+ "entries:\n  - file:\n      name: existing.yaml\n      checksum: {1}\n    type: feature\n    title: Existing\n    products:\n      - product: elasticsearch\n        target: 9.3.0\n";
		var handler = StubBundleRegistryHandler
			.Listing("9.3.0.yaml", "9.3.0.amend-1.yaml")
			.WithFile(
				"elasticsearch",
				"9.3.0.amend-1.yaml",
				string.Format(CultureInfo.InvariantCulture, replacedInElasticsearch, checksum, givenChecksum)
			)
			.WithProductRegistry("kibana", "9.3.0.yaml");

		var result = await Service(handler).AmendBundle(
			Collector,
			new AmendBundleArguments
			{
				BundlePath = bundlePath,
				RemoveFiles = [await WriteChangelogAsync(givenVersion, "existing.yaml")],
				Force = true,
				ForceLocal = true
			},
			Ct
		);

		result.Should().BeTrue();
		var amend = await FileSystem.File.ReadAllTextAsync(AmendFiles(bundlePath).Single(), Ct);
		amend.Should().Contain($"checksum: {checksum}").And.Contain($"checksum: {givenChecksum}");
	}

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
