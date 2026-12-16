// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AwesomeAssertions;
using Elastic.Changelog.Reconciliation;
using Elastic.Documentation;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Changelog.Tests.Reconciliation;

/// <summary>
/// Tests for <see cref="NoteAmendReconciler"/>. Each scenario exercises a discrete path through
/// <c>ProcessVersionBundleAsync</c>: late note, already shipped, already in human amend, missing
/// file annotations, note removed (delete path), idempotent redelivery, no published bundle.
/// </summary>
public class NoteAmendReconcilerTests
{
	private const string PublicBucket = "public-bucket";
	private const string Org = "elastic";
	private const string Repo = "elasticsearch";
	private const string Product = "elasticsearch";
	private const string Version = "9.3.0";

	// Pool key prefix: changelog/elastic/elasticsearch/
	private static string NoteKey(string branch, string file) => $"changelog/{Org}/{Repo}/{branch}/{file}";

	private static string AmendNotesKey(string parentFile) =>
		$"bundle/{Product}/{Path.GetFileNameWithoutExtension(parentFile)}.amend-notes{Path.GetExtension(parentFile)}";

	private static string RegistryKey() => $"bundle/{Product}/registry.json";

	private static string BundleKey(string file) => $"bundle/{Product}/{file}";

	// language=yaml
	private const string NoteYaml = "title: CVE security fix\n"
		+ "type: security\n"
		+ "products:\n"
		+ "  - product: elasticsearch\n"
		+ "    versions: [9.3.0]\n"
		+ "    lifecycle: ga\n";

	private readonly FakeS3 _s3 = new(PublicBucket);
	private readonly NotesIndexReconciler _notesReconciler;
	private readonly NoteAmendReconciler _reconciler;

	public NoteAmendReconcilerTests()
	{
		_notesReconciler = new NotesIndexReconciler(NullLoggerFactory.Instance, _s3.Client, PublicBucket, retryBaseDelay: TimeSpan.Zero);
		_reconciler = new NoteAmendReconciler(
			NullLoggerFactory.Instance,
			_s3.Client,
			PublicBucket,
			_notesReconciler,
			retryBaseDelay: TimeSpan.Zero
		);
	}

	private static ChangelogScope NotesScope()
	{
		_ = ChangelogScope.TryCreateNotes(Org, Repo, out var scope);
		return scope!;
	}

	/// <summary>Builds a minimal parent bundle YAML with one PR entry that carries a file identity.</summary>
	private static string ParentBundleYaml(params string[] entryFileNames)
	{
		var bundle = new Bundle
		{
			Products = [new BundledProduct(Product, target: Version, lifecycle: Lifecycle.Ga)],
			Entries =
			[
				.. entryFileNames.Select(
					n => new BundledEntry
					{
						File = new BundledFile { Name = n, Checksum = "abc123" },
						Title = $"Entry for {n}",
						Type = ChangelogEntryType.BugFix
					}
				)
			]
		};
		return ReleaseNotesSerialization.SerializeBundle(bundle);
	}

	/// <summary>Registry JSON listing the given bundles for the test product, all at <see cref="Version"/>.</summary>
	private static string RegistryJson(params string[] files)
	{
		var bundles = files.Select(f => new ChangelogRegistryBundle { File = f, Target = Version }).ToList();
		var registry = new ChangelogRegistry { Product = Product, Bundles = bundles };
		return JsonSerializer.Serialize(registry, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
	}

	/// <summary>Registry JSON listing the given bundles with an explicit target version (use when the bundle should NOT match <see cref="Version"/>).</summary>
	private static string RegistryJsonWithTarget(string target, params string[] files)
	{
		var bundles = files.Select(f => new ChangelogRegistryBundle { File = f, Target = target }).ToList();
		var registry = new ChangelogRegistry { Product = Product, Bundles = bundles };
		return JsonSerializer.Serialize(registry, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
	}

	private static NotesIndex ReadNotesIndex(string json) => JsonSerializer.Deserialize(json, NotesIndexJsonContext.Default.NotesIndex)!;

	private static IReadOnlyDictionary<string, IReadOnlyList<NoteIndexEntry>> NotesByVersion(string version, params string[] paths) =>
		new Dictionary<string, IReadOnlyList<NoteIndexEntry>>
		{
			[version] = [.. paths.Select(p => new NoteIndexEntry { Path = p, BundleSeq = 0 })]
		};

	// -----------------------------------------------------------------------------------------

	[Test]
	public async Task LateNote_NoBundleAmendYet_WritesAmendNotesSidecar()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		// Amend sidecar must have been written.
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeTrue("late note must produce an amend sidecar");

		// Notes index must be re-written with bundle_seq = 2.
		var indexKey = ChangelogKeys.NotesIndexKey(Org, Repo, Version);
		_s3.Exists(PublicBucket, indexKey).Should().BeTrue("notes index must be re-written with bundle_seq values");
		var index = ReadNotesIndex(_s3.ContentOf(PublicBucket, indexKey));
		index.Notes.Should().ContainSingle().Which.BundleSeq.Should().Be(2);
	}

	[Test]
	public async Task LateNote_MarkedIgnore_IsNotAddedToTheAmendNotesSidecar()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), "ignore: true\n" + NoteYaml);

		await _reconciler.ReconcileAsync(
			NotesScope(),
			NotesByVersion(Version, "main/note-cve.yml"),
			TestContext.Current!.Execution.CancellationToken
		);

		if (_s3.Exists(PublicBucket, AmendNotesKey(parent)))
			_s3.ContentOf(PublicBucket, AmendNotesKey(parent)).Should().NotContain("CVE security fix");
	}

	[Test]
	public async Task LateNote_ProductScopedIndexAlsoGetsBundleSeq()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		// Same order as the scrubber: the notes reconcile writes both indexes at bundle_seq 0.
		var notesByVersion = await _notesReconciler.ReconcileRepoAsync(NotesScope(), TestContext.Current!.Execution.CancellationToken);
		_ = await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		// The CDN fetcher reads the product-scoped index first, so it must carry the sequence too.
		var productIndex = ReadNotesIndex(_s3.ContentOf(PublicBucket, ChangelogKeys.NotesIndexKey(Org, Repo, Product, Version)));
		productIndex.Notes.Should().ContainSingle().Which.BundleSeq.Should().Be(2);
		productIndex.Product.Should().Be(Product);
	}

	[Test]
	public async Task LateNote_ReportsProductWithAmendNotes_EvenWhenRedelivered()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);
		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");

		var first = await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);
		var second = await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		first.Should().Equal(Product);
		// A redelivery writes nothing, but must still report the product: the first delivery's
		// registry refresh may have failed after the file was written.
		second.Should().Equal(Product);
	}

	[Test]
	public async Task NoteForAnotherProductOfTheSameVersion_IsNotWrittenToThisProductsAmendNotes()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		// Targets kibana only, though it shares the version with the elasticsearch bundle.
		_s3.Seed(
			PublicBucket,
			NoteKey("main", "note-kibana.yml"),
			NoteYaml.Replace("product: elasticsearch", "product: kibana", StringComparison.Ordinal)
		);
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var notesByVersion = await _notesReconciler.ReconcileRepoAsync(NotesScope(), TestContext.Current!.Execution.CancellationToken);
		_ = await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		var sidecar = _s3.ContentOf(PublicBucket, AmendNotesKey(parent));
		sidecar.Should().Contain("note-cve.yml").And.NotContain("note-kibana.yml");
	}

	[Test]
	public async Task ParentBundledFromAnotherRepo_IsSkipped()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		var bundle = ReleaseNotesSerialization.SerializeBundle(new Bundle
		{
			Products = [new BundledProduct(Product, target: Version, lifecycle: Lifecycle.Ga, repo: "other-repo")],
			Entries =
			[
				new BundledEntry
				{
					File = new BundledFile { Name = "main/pr-100.yaml", Checksum = "abc" },
					Title = "x",
					Type = ChangelogEntryType.BugFix
				}
			]
		});
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), bundle);
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var changed = await _reconciler.ReconcileAsync(
			NotesScope(),
			NotesByVersion(Version, "main/note-cve.yml"),
			TestContext.Current!.Execution.CancellationToken
		);

		changed.Should().BeEmpty();
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse("the bundle belongs to a different repository");
	}

	[Test]
	public async Task SecondBundleForTheVersionBelongsToTheRepo_ItIsChosenOverTheFirstMatch()
	{
		const string other = "elasticsearch-9.3.0-other.yaml";
		const string mine = "elasticsearch-9.3.0.yaml";

		string BundleOf(string repo) =>
			ReleaseNotesSerialization.SerializeBundle(new Bundle
			{
				Products = [new BundledProduct(Product, target: Version, lifecycle: Lifecycle.Ga, repo: repo)],
				Entries =
				[
					new BundledEntry
					{
						File = new BundledFile { Name = "main/pr-100.yaml", Checksum = "abc" },
						Title = "x",
						Type = ChangelogEntryType.BugFix
					}
				]
			});

		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(other, mine));
		_s3.Seed(PublicBucket, BundleKey(other), BundleOf("other-repo"));
		_s3.Seed(PublicBucket, BundleKey(mine), BundleOf(Repo));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		_ = await _reconciler.ReconcileAsync(
			NotesScope(),
			NotesByVersion(Version, "main/note-cve.yml"),
			TestContext.Current!.Execution.CancellationToken
		);

		_s3.Exists(PublicBucket, AmendNotesKey(mine)).Should().BeTrue();
		_s3.Exists(PublicBucket, AmendNotesKey(other)).Should().BeFalse();
	}

	[Test]
	public async Task LateNote_ListedAmendNotesUnchanged_NeedsNoRegistryRebuild()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent, "elasticsearch-9.3.0.amend-notes.yaml"));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);
		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");

		_ = await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);
		var again = await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		again.Should().BeEmpty("the registry already lists the file and it did not change");
	}

	[Test]
	public async Task Stamp_NoteAddedBetweenReadAndWrite_IsKept()
	{
		var key = ChangelogKeys.NotesIndexKey(Org, Repo, Product, Version);

		string IndexJson(params string[] paths) =>
			JsonSerializer.Serialize(
				new NotesIndex
				{
					Product = Product,
					Version = Version,
					Notes = [.. paths.Select(p => new NoteIndexEntry { Path = p, BundleSeq = 0 })]
				},
				NotesIndexJsonContext.Default.NotesIndex
			);

		_s3.Seed(PublicBucket, key, IndexJson("main/note-a.yml"));
		// Another reconcile adds note-b right after the stamp has read the index.
		_s3.AfterGet = (k, call) =>
		{
			if (k == key && call == 1)
				_s3.Seed(PublicBucket, key, IndexJson("main/note-a.yml", "main/note-b.yml"));
		};

		await _notesReconciler.StampBundleSeqAsync(
			key,
			new NotesIndexMetadata(Product, Version),
			new Dictionary<string, int> { ["main/note-a.yml"] = 2 },
			TestContext.Current!.Execution.CancellationToken
		);

		var notes = ReadNotesIndex(_s3.ContentOf(PublicBucket, key)).Notes;
		notes.Select(n => (n.Path, n.BundleSeq)).Should().Equal(("main/note-a.yml", 2), ("main/note-b.yml", 0));
	}

	[Test]
	public async Task NoteShippedInParent_NoAmendWritten_SeqIsOne()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		// Parent bundle already contains the note by leaf name.
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/note-cve.yml", "main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		// No amend sidecar should be written.
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse("note already in parent → no amend needed");

		// bundle_seq must be 1 (shipped in original bundle).
		var indexKey = ChangelogKeys.NotesIndexKey(Org, Repo, Version);
		var index = ReadNotesIndex(_s3.ContentOf(PublicBucket, indexKey));
		index.Notes.Should().ContainSingle().Which.BundleSeq.Should().Be(1);
	}

	[Test]
	public async Task NoteShippedInHumanAmend_NoAmendNotesWritten_SeqIsOne()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		const string humanAmend = "elasticsearch-9.3.0.amend-1.yaml";

		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent, humanAmend));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));

		// Human amend adds the note.
		var amendBundle = new Bundle
		{
			Products = [new BundledProduct(Product, target: Version, lifecycle: Lifecycle.Ga)],
			Entries =
			[
				new BundledEntry
				{
					File = new BundledFile { Name = "main/note-cve.yml", Checksum = "def456" },
					Title = "CVE",
					Type = ChangelogEntryType.Security
				}
			]
		};
		_s3.Seed(PublicBucket, BundleKey(humanAmend), ReleaseNotesSerialization.SerializeBundle(amendBundle));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		_s3
			.Exists(PublicBucket, AmendNotesKey(parent))
			.Should()
			.BeFalse("note already in human amend → reconciler amend-notes must not be created");

		var indexKey = ChangelogKeys.NotesIndexKey(Org, Repo, Version);
		var index = ReadNotesIndex(_s3.ContentOf(PublicBucket, indexKey));
		index.Notes.Should().ContainSingle().Which.BundleSeq.Should().Be(1);
	}

	private const string UnparsableYaml = "products: [unclosed\nentries: {";

	private void SeedParentWithHumanAmend(string parent, string humanAmend)
	{
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent, humanAmend));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);
	}

	private Task ReconcileCveNoteAsync() =>
		_reconciler.ReconcileAsync(
			NotesScope(),
			NotesByVersion(Version, "main/note-cve.yml"),
			TestContext.Current!.Execution.CancellationToken
		);

	[Test]
	public async Task HumanAmendMissing_IsSkipped_TheNoteItShippedIsClassedLate()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		SeedParentWithHumanAmend(parent, "elasticsearch-9.3.0.amend-1.yaml");

		await ReconcileCveNoteAsync();

		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeTrue();
	}

	private const string NextVersion = "9.4.0";
	private const string ParentOfNext = "elasticsearch-9.4.0.yaml";

	private static string ParentFor(string target, params string[] entryFileNames) =>
		ReleaseNotesSerialization.SerializeBundle(new Bundle
		{
			Products = [new BundledProduct(Product, target: target, lifecycle: Lifecycle.Ga)],
			Entries =
			[
				.. entryFileNames.Select(
					n => new BundledEntry
					{
						File = new BundledFile { Name = n, Checksum = "abc123" },
						Title = $"Entry for {n}",
						Type = ChangelogEntryType.BugFix
					}
				)
			]
		});

	// Two versions of one product: 9.3.0 (parent plus human amend, with the note the amend shipped) and 9.4.0 (parent, one late note).
	private void SeedTwoVersions(string parent, string humanAmend)
	{
		var registry = new ChangelogRegistry
		{
			Product = Product,
			Bundles =
			[
				new ChangelogRegistryBundle { File = parent, Target = Version },
				new ChangelogRegistryBundle { File = humanAmend, Target = Version },
				new ChangelogRegistryBundle { File = ParentOfNext, Target = NextVersion }
			]
		};
		_s3.Seed(PublicBucket, RegistryKey(), JsonSerializer.Serialize(registry, ChangelogRegistryJsonContext.Default.ChangelogRegistry));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, BundleKey(ParentOfNext), ParentFor(NextVersion, "main/pr-200.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);
		_s3.Seed(PublicBucket, NoteKey("main", "note-late.yml"), NoteYaml);
	}

	private static IReadOnlyDictionary<string, IReadOnlyList<NoteIndexEntry>> TwoVersionNotes(int cveSeq) =>
		new Dictionary<string, IReadOnlyList<NoteIndexEntry>>
		{
			[Version] = [new NoteIndexEntry { Path = "main/note-cve.yml", BundleSeq = cveSeq }],
			[NextVersion] = [new NoteIndexEntry { Path = "main/note-late.yml", BundleSeq = 0 }]
		};

	private Task<IReadOnlyCollection<string>> ReconcileTwoVersionsAsync(int cveSeq) =>
		_reconciler.ReconcileAsync(NotesScope(), TwoVersionNotes(cveSeq), TestContext.Current!.Execution.CancellationToken);

	private int SeqOf(string version, string path) =>
		ReadNotesIndex(_s3.ContentOf(PublicBucket, ChangelogKeys.NotesIndexKey(Org, Repo, version)))
			.Notes
			.Single(n => n.Path == path)
			.BundleSeq;

	private static string ShippingAmend() =>
		ReleaseNotesSerialization.SerializeBundle(new Bundle
		{
			Products = [new BundledProduct(Product, target: Version, lifecycle: Lifecycle.Ga)],
			Entries =
			[
				new BundledEntry
				{
					File = new BundledFile { Name = "main/note-cve.yml", Checksum = "def456" },
					Title = "CVE",
					Type = ChangelogEntryType.Security
				}
			]
		});

	[Test]
	public async Task HumanAmendUnreadable_IsolatesThatVersion_OtherVersionsReconcile_AndThePreviousSeqIsKept()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		const string humanAmend = "elasticsearch-9.3.0.amend-1.yaml";
		SeedTwoVersions(parent, humanAmend);
		_s3.Seed(PublicBucket, BundleKey(humanAmend), UnparsableYaml);

		var act = async () => await ReconcileTwoVersionsAsync(cveSeq: 1);

		var incomplete = (await act.Should().ThrowAsync<ReconcileIncompleteException>()).Which;
		incomplete.Unreadable.Should().ContainSingle().Which.Key.Should().Be(BundleKey(humanAmend));
		incomplete.Message.Should().Contain($"s3://{PublicBucket}/{BundleKey(humanAmend)}");
		incomplete.ChangedProducts.Should().Equal([Product], "the 9.4.0 sidecar changed, so its registry still needs a rebuild");
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse("nothing is derived from the unreadable amend");
		_s3.Exists(PublicBucket, AmendNotesKey(ParentOfNext)).Should().BeTrue("the other version still reconciles");
		SeqOf(Version, "main/note-cve.yml").Should().Be(1, "the isolated note keeps the value the index held");
		SeqOf(NextVersion, "main/note-late.yml").Should().Be(2);
	}

	[Test]
	public async Task UnreadableAmendTheRegistryDoesNotListYet_IsolatesTheVersion_InsteadOfClassingItsNotesLate()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		const string humanAmend = "elasticsearch-9.3.0.amend-1.yaml";
		SeedTwoVersions(parent, humanAmend);
		// The registry reconcile isolated the amend, so the registry does not list it.
		var registry = new ChangelogRegistry
		{
			Product = Product,
			Bundles =
			[
				new ChangelogRegistryBundle { File = parent, Target = Version },
				new ChangelogRegistryBundle { File = ParentOfNext, Target = NextVersion }
			]
		};
		_s3.Seed(PublicBucket, RegistryKey(), JsonSerializer.Serialize(registry, ChangelogRegistryJsonContext.Default.ChangelogRegistry));
		_s3.Seed(PublicBucket, BundleKey(humanAmend), UnparsableYaml);

		var act = async () => await ReconcileTwoVersionsAsync(cveSeq: 1);

		var incomplete = (await act.Should().ThrowAsync<ReconcileIncompleteException>()).Which;
		incomplete.Unreadable.Should().ContainSingle().Which.Key.Should().Be(BundleKey(humanAmend));
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse();
		SeqOf(Version, "main/note-cve.yml").Should().Be(1);
	}

	[Test]
	public async Task HumanAmendTransientlyUnreadable_TheRerunClassesTheNoteAsShipped()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		const string humanAmend = "elasticsearch-9.3.0.amend-1.yaml";
		SeedTwoVersions(parent, humanAmend);
		_s3.Seed(PublicBucket, BundleKey(humanAmend), ShippingAmend());
		_s3.GetFault = r => r.Key == BundleKey(humanAmend) ? FakeS3.ServiceUnavailable() : null;

		var failing = async () => await ReconcileTwoVersionsAsync(cveSeq: 1);
		_ = await failing.Should().ThrowAsync<ReconcileIncompleteException>();

		_s3.GetFault = null;
		_ = await ReconcileTwoVersionsAsync(cveSeq: 1);

		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse();
		SeqOf(Version, "main/note-cve.yml").Should().Be(1);
	}

	[Test]
	public async Task FixingTheUnreadableAmend_ConvergesTheIsolatedVersion()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		const string humanAmend = "elasticsearch-9.3.0.amend-1.yaml";
		SeedTwoVersions(parent, humanAmend);
		_s3.Seed(PublicBucket, BundleKey(humanAmend), UnparsableYaml);
		var failing = async () => await ReconcileTwoVersionsAsync(cveSeq: 0);
		_ = await failing.Should().ThrowAsync<ReconcileIncompleteException>();

		_s3.Seed(PublicBucket, BundleKey(humanAmend), ShippingAmend());
		_ = await ReconcileTwoVersionsAsync(cveSeq: 0);

		SeqOf(Version, "main/note-cve.yml").Should().Be(1);
	}

	[Test]
	public async Task ProductIndexHoldingJsonNull_IsolatesThatIndexOnly_AndKeepsItsValuesUntouched()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		SeedTwoVersions(parent, "elasticsearch-9.3.0.amend-1.yaml");
		var badKey = ChangelogKeys.NotesIndexKey(Org, Repo, Product, Version);
		_s3.Seed(PublicBucket, badKey, "null");

		var act = async () => await ReconcileTwoVersionsAsync(cveSeq: 1);

		var incomplete = (await act.Should().ThrowAsync<ReconcileIncompleteException>()).Which;
		incomplete.Unreadable.Should().ContainSingle().Which.Key.Should().Be(badKey);
		_s3.ContentOf(PublicBucket, badKey).Should().Be("null");
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse();
		_s3.Exists(PublicBucket, AmendNotesKey(ParentOfNext)).Should().BeTrue("another version is unaffected");
		SeqOf(Version, "main/note-cve.yml").Should().Be(1);
	}

	[Test]
	public async Task ParentBundleMissing_IsSkippedLikeNoParent_SeqRemainsZero()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var changed = await _reconciler.ReconcileAsync(
			NotesScope(),
			NotesByVersion(Version, "main/note-cve.yml"),
			TestContext.Current!.Execution.CancellationToken
		);

		changed.Should().BeEmpty();
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse();
		SeqOf(Version, "main/note-cve.yml").Should().Be(0);
	}

	[Test]
	public async Task ParentBundleUnreadable_IsolatesTheVersion_NothingWrittenAndThePreviousSeqIsKept()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), UnparsableYaml);
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var act =
			async () => await _reconciler.ReconcileAsync(
				NotesScope(),
				TwoVersionNotesOnly(seq: 2),
				TestContext.Current!.Execution.CancellationToken
			);

		var incomplete = (await act.Should().ThrowAsync<ReconcileIncompleteException>()).Which;
		incomplete.Unreadable.Should().ContainSingle().Which.Key.Should().Be(BundleKey(parent));
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse();
		SeqOf(Version, "main/note-cve.yml").Should().Be(2);
	}

	private static IReadOnlyDictionary<string, IReadOnlyList<NoteIndexEntry>> TwoVersionNotesOnly(int seq) =>
		new Dictionary<string, IReadOnlyList<NoteIndexEntry>>
		{
			[Version] = [new NoteIndexEntry { Path = "main/note-cve.yml", BundleSeq = seq }]
		};

	[Test]
	public async Task ParentBundleHasNoFileAnnotations_Skipped_SeqRemainsZero()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));

		// Parent bundle entries have no file blocks (hand-authored legacy format).
		var handAuthored = new Bundle
		{
			Products = [new BundledProduct(Product, target: Version, lifecycle: Lifecycle.Ga)],
			Entries = [new BundledEntry { Title = "Hand-authored entry, no file block", Type = ChangelogEntryType.BugFix }]
		};
		_s3.Seed(PublicBucket, BundleKey(parent), ReleaseNotesSerialization.SerializeBundle(handAuthored));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		// No amend written; shipped state is unknown.
		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse("unknown shipped state → skip, no amend");

		// Notes index is still re-written, but bundle_seq stays 0.
		var indexKey = ChangelogKeys.NotesIndexKey(Org, Repo, Version);
		var index = ReadNotesIndex(_s3.ContentOf(PublicBucket, indexKey));
		index.Notes.Should().ContainSingle().Which.BundleSeq.Should().Be(0);
	}

	[Test]
	public async Task NoteRemovedFromIndex_ExistingAmendSidecarDeleted()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));

		// Pre-existing amend-notes sidecar from a previous reconcile.
		var staleAmend = new Bundle
		{
			Products = [new BundledProduct(Product, target: Version, lifecycle: Lifecycle.Ga)],
			Entries =
			[
				new BundledEntry
				{
					File = new BundledFile { Name = "main/note-cve.yml", Checksum = "old" },
					Title = "CVE",
					Type = ChangelogEntryType.Security
				}
			]
		};
		_s3.Seed(PublicBucket, AmendNotesKey(parent), ReleaseNotesSerialization.SerializeBundle(staleAmend));

		// No notes for this version (note was deleted from the pool).
		var notesByVersion = NotesByVersion(Version);
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		_s3.Exists(PublicBucket, AmendNotesKey(parent)).Should().BeFalse("stale amend sidecar must be deleted when no notes remain");
		_s3.Deletes.Should().ContainSingle().Which.Key.Should().Be(AmendNotesKey(parent));
	}

	[Test]
	public async Task Idempotent_SameStateRedelivered_NoSecondPut()
	{
		const string parent = "elasticsearch-9.3.0.yaml";
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJson(parent));
		_s3.Seed(PublicBucket, BundleKey(parent), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");

		// First reconcile → amend sidecar written.
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);
		var putsAfterFirst = _s3.Puts.Count;
		putsAfterFirst.Should().BeGreaterThan(0, "first pass must write the amend sidecar and the notes index");

		// Second reconcile with the same state → content is identical → no additional PUTs.
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);
		var putsAfterSecond = _s3.Puts.Count;

		// The notes index re-write is idempotent too (same content, conditional PUT is a no-op).
		// At most 1 extra put for the index (if the reconciler always writes it), and 0 for the amend sidecar.
		var amendSidecarPuts = _s3.Puts.Count(p => p.Key == AmendNotesKey(parent));
		amendSidecarPuts.Should().Be(1, "amend sidecar must be written exactly once across both passes");
	}

	[Test]
	public async Task NoBundleForVersion_NoAmend_SeqRemainsZero()
	{
		// Registry exists for the product but contains no bundle that matches the version.
		_s3.Seed(PublicBucket, RegistryKey(), RegistryJsonWithTarget("8.0.0", "elasticsearch-8.0.0.yaml"));
		_s3.Seed(PublicBucket, BundleKey("elasticsearch-8.0.0.yaml"), ParentBundleYaml("main/pr-100.yaml"));
		_s3.Seed(PublicBucket, NoteKey("main", "note-cve.yml"), NoteYaml);

		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		// No amend sidecar: no matching bundle.
		_s3.Puts.Should().NotContain(p => p.Key.Contains("amend-notes"), "no matching bundle → no amend possible");

		// Notes index re-written with bundle_seq = 0.
		var indexKey = ChangelogKeys.NotesIndexKey(Org, Repo, Version);
		var index = ReadNotesIndex(_s3.ContentOf(PublicBucket, indexKey));
		index.Notes.Should().ContainSingle().Which.BundleSeq.Should().Be(0);
	}

	[Test]
	public async Task NoProductsInBundleTree_NoAmend()
	{
		// Bundle tree is empty (no products listed under bundle/).
		// No registry.json objects exist, so ListObjectsV2 returns no common prefixes.
		var notesByVersion = NotesByVersion(Version, "main/note-cve.yml");
		await _reconciler.ReconcileAsync(NotesScope(), notesByVersion, TestContext.Current!.Execution.CancellationToken);

		_s3.Puts.Should().NotContain(p => p.Key.Contains("amend-notes"));
	}
}
