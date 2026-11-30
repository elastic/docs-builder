// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Tests.Changelogs;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Testing;
using FakeItEasy;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Evaluation;

public class NoteAndAmendValidationTests() : ChangelogTestBase()
{
	private static readonly string Root = Paths.WorkingDirectoryRoot.FullName;

	// language=yaml
	private const string Config =
		"""
		bundle:
		  output_directory: docs/releases
		pivot:
		  types:
		    feature: "type:feature"
		    bug-fix:
		    breaking-change:
		    known-issue:
		""";

	// language=yaml
	private const string NoteYaml =
		"""
		title: Known issue with aggregations
		type: known-issue
		products:
		  - product: elasticsearch
		    versions:
		      - 9.3.0
		      - 9.4.0
		    lifecycle: ga
		""";

	// language=yaml
	private const string AmendYaml =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    repo: elasticsearch
		    owner: elastic
		entries:
		  - file:
		      name: late.yaml
		      checksum: abc123
		    type: feature
		    title: A late addition
		    products:
		      - product: elasticsearch
		        target: 9.3.0
		""";

	[Test]
	public async Task Note_WithVersions_PassesWithoutAPrNumberInTheFileName()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate("docs/changelog/note-known-issue-aggregations.yml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
	}

	[Test]
	public async Task Note_WithoutVersions_Fails()
	{
		await WriteFile("changelog.yml", Config);
		// language=yaml
		await WriteFile(
			"docs/changelog/note-no-versions.yml",
			"""
			title: Known issue
			type: known-issue
			products:
			  - product: elasticsearch
			"""
		);

		var result = await Validate("docs/changelog/note-no-versions.yml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/changelog/note-no-versions.yml products[0].versions is required in a note: list the release versions it applies to"
			);
	}

	[Test]
	public async Task Entry_WithVersions_StillFails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/42-not-a-note.yaml", NoteYaml.Replace("known-issue", "feature"));

		var result = await Validate("docs/changelog/42-not-a-note.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/changelog/42-not-a-note.yaml products[].versions is only valid in changelog note files (note-*.yaml)"
			);
	}

	[Test]
	public async Task Amend_ParentNotPublished_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);

		var result = await Validate(
			Fetcher(new Dictionary<string, string> { ["/bundle/elasticsearch/registry.json"] = Registry("9.2.0.yaml") }),
			"docs/releases/9.3.0.amend-1.yaml"
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.yaml' has not been released: it is not in the published bundle registry for elasticsearch. Only a released bundle can be amended. To change an unreleased version, add or edit its changelog files."
			);
	}

	[Test]
	public async Task Amend_ParentPublished_PassesAndIsSummarized()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml")
		};

		var result = await Validate(Fetcher(files), CiEnvironment(), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
		var metadata = await ReadMetadata();
		metadata
			.Amends
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.BeEquivalentTo(new AmendSummary
			{
				File = "docs/releases/9.3.0.amend-1.yaml",
				Parent = "9.3.0.yaml",
				Added = 1,
				Removed = 0,
				IntroReplaced = false
			});
	}

	[Test]
	public async Task Amend_PublishedAmendWithDifferentContent_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml"),
			["/bundle/elasticsearch/9.3.0.amend-1.yaml"] = AmendYaml.Replace("late.yaml", "other.yaml")
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' is already published in the elasticsearch tree, and this file differs from it in its products, in the entries and exclusions it names or the fields of those entries, or in whether it sets the intro. A published amend cannot change; add your changes as '9.3.0.amend-2.yaml'. (Private references and the text of descriptions are not compared, because the changelog scrubber rewrites them.)"
			);
	}

	[Test]
	public async Task Amend_PublishedAmendWithSameContent_Passes()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml"),
			["/bundle/elasticsearch/9.3.0.amend-1.yaml"] = AmendYaml
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task Amend_NotesSidecar_IsReserved()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-notes.yaml", AmendYaml);

		var result = await Validate("docs/releases/9.3.0.amend-notes.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-notes.yaml the .amend-notes sidecar is written by the changelog scrubber; do not create or edit it"
			);
	}

	[Test]
	public async Task Amend_EntryForAnotherProduct_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile(
			"docs/releases/9.3.0.amend-1.yaml",
			AmendYaml.Replace(
				"    title: A late addition\n    products:\n      - product: elasticsearch",
				"    title: A late addition\n    products:\n      - product: kibana"
			)
		);

		var result = await Validate("docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml entries[0] lists products [kibana] but the amend is for [elasticsearch]"
			);
	}

	[Test]
	public async Task YamlOutsideTheBundleDirectory_IsNotTreatedAsAnAmend()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/other/9.3.0.amend-1.yaml", "not: an amend");

		var result = await Validate("docs/other/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.Should().BeEmpty();
	}

	[Test]
	public async Task Metadata_RecordsNoteReleaseState()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);
		var fetcher = Fetcher(new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry(("9.3.0.yaml", "9.3.0"))
		});

		var result = await Validate(fetcher, CiEnvironment(), "docs/changelog/note-known-issue-aggregations.yml");

		result.Should().BeTrue();
		var metadata = await ReadMetadata();
		metadata
			.Notes
			.Should()
			.ContainSingle()
			.Which
			.Releases
			.Select(r => (r.Version, r.State))
			.Should()
			.Equal(("9.3.0", NoteReleaseState.Released), ("9.4.0", NoteReleaseState.Unreleased));
	}

	[Test]
	public async Task Notes_SeveralNotesAndVersionsOfOneProduct_ReadTheRegistryOnce()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-a.yml", NoteYaml);
		// The second note lists a version that the first does not
		await WriteFile(
			"docs/changelog/note-b.yml",
			NoteYaml.Replace("Known issue with aggregations", "Another known issue").Replace(
				"      - 9.3.0\n      - 9.4.0",
				"      - 9.5.0"
			)
		);
		var handler = new StubBundleRegistryHandler(("9.3.0.yaml", "9.3.0"));

		var result = await Validate(
			new CdnChangelogFetcher(LoggerFactory, FileSystem, handler),
			CiEnvironment(),
			"docs/changelog/note-a.yml",
			"docs/changelog/note-b.yml"
		);

		result.Should().BeTrue();
		handler.RequestedPaths.Should().Equal("/bundle/elasticsearch/registry.json");
		var notes = (await ReadMetadata()).Notes!.ToDictionary(n => n.File, n => n.Releases.Select(r => (r.Version, r.State)).ToList());
		notes["docs/changelog/note-a.yml"].Should().Equal(("9.3.0", NoteReleaseState.Released), ("9.4.0", NoteReleaseState.Unreleased));
		notes["docs/changelog/note-b.yml"].Should().Equal(("9.5.0", NoteReleaseState.Unreleased));
	}

	[Test]
	public async Task Note_OnAPrWithATypeLabel_IsNotComparedWithTheLabelType()
	{
		// The PR is labelled as a feature; a note is not tied to the PR, so its own type stands
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate(null, null, ["type:feature"], ["docs/changelog/note-known-issue-aggregations.yml"]);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
	}

	[Test]
	public async Task Entry_OnAPrWithATypeLabel_IsStillComparedWithTheLabelType()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/42-known-issue.yaml", NoteYaml.Replace("    versions:\n      - 9.3.0\n      - 9.4.0\n", ""));

		var result = await Validate(null, null, ["type:feature"], ["docs/changelog/42-known-issue.yaml"]);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error docs/changelog/42-known-issue.yaml type 'known-issue' does not match label-derived type 'feature'");
	}

	// language=yaml
	private const string TwoProductAmendYaml =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    repo: elasticsearch
		    owner: elastic
		  - product: kibana
		    target: 9.3.0
		    repo: kibana
		    owner: elastic
		entries:
		  - file:
		      name: late.yaml
		      checksum: abc123
		    type: feature
		    title: A late addition
		    products:
		      - product: elasticsearch
		        target: 9.3.0
		""";

	private const string ParentPath = "/bundle/elasticsearch/9.3.0.yaml";

	// ── every product tree the amend is uploaded to ───────────────────────────────────────────

	[Test]
	public async Task Amend_ParentPublishedInOneProductOnly_WarnsForTheOther()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", TwoProductAmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/registry.json"] = Registry("9.2.0.yaml")
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning docs/releases/9.3.0.amend-1.yaml '9.3.0.yaml' is not in the published bundle registry for kibana. The amend is uploaded there without a published parent."
			);
	}

	[Test]
	public async Task Amend_SameNameAmendInASecondProductTreeThatDiffers_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", TwoProductAmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/kibana/9.3.0.amend-1.yaml"] = TwoProductAmendYaml.Replace("late.yaml", "other.yaml")
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' is already published in the kibana tree, and this file differs from it in its products, in the entries and exclusions it names or the fields of those entries, or in whether it sets the intro. A published amend cannot change; add your changes as '9.3.0.amend-2.yaml'. (Private references and the text of descriptions are not compared, because the changelog scrubber rewrites them.)"
			);
	}

	[Test]
	public async Task Amend_OneProductTreeUnreadable_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", TwoProductAmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/registry.json"] = """{ "schema_version": 1 }"""
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml cannot read the published amends of '9.3.0.yaml' in every product tree the amend is uploaded to: kibana: The changelog registry at https://d10xozp44eyz7q.cloudfront.net/bundle/kibana/registry.json has a missing or invalid bundle list."
			);
	}

	[Test]
	public async Task Amend_UnrelatedSiblingSidecarThatCannotBeRead_DoesNotBlock()
	{
		// amend-2 is published and unreadable, but the registry shows that amend-1 is unused: nothing to compare, nothing to download
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var handler = new StubBundleRegistryHandler(("9.3.0.yaml", null), ("9.3.0.amend-2.yaml", null));
		var result = await Validate(new CdnChangelogFetcher(LoggerFactory, FileSystem, handler), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		handler.RequestedPaths.Should().Equal("/bundle/elasticsearch/registry.json");
	}

	[Test]
	public async Task Amend_PublishedCopyLostPrivateReferences_IsTheSameAmend()
	{
		// The scrubber drops the private PR reference from the published copy: not a rewrite
		const string privateReference = "    title: A late addition\n    prs:\n      - \"https://github.com/elastic/private/pull/1\"";
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml.Replace("    title: A late addition", privateReference));
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/elasticsearch/9.3.0.amend-1.yaml"] = AmendYaml
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	// ── exclusions ────────────────────────────────────────────────────────────────────────────

	// language=yaml
	private const string ExclusionAmendYaml =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    repo: elasticsearch
		    owner: elastic
		exclude-entries:
		  - file:
		      name: typo.yaml
		      checksum: 000000
		  - file:
		      name: existing.yaml
		      checksum: abc123
		""";

	[Test]
	public async Task Amend_ExclusionThatNamesNoEntry_WarnsAndIsNotCountedAsARemoval()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", ExclusionAmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			[ParentPath] = AmendYaml.Replace("late.yaml", "existing.yaml")
		};

		var result = await Validate(Fetcher(files), CiEnvironment(), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning docs/releases/9.3.0.amend-1.yaml exclude-entries[0] ('typo.yaml') matches no entry in the bundle at that point, by file name or checksum, so it removes nothing"
			);
		var amend = (await ReadMetadata()).Amends.Should().ContainSingle().Which;
		(amend.Removed, amend.Unmatched, amend.RemovalsUnchecked).Should().Be((1, 1, false));
	}

	[Test]
	public async Task Amend_ParentBundleThatCannotBeRead_LeavesTheExclusionsUnchecked()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", ExclusionAmendYaml);
		var files = new Dictionary<string, string> { ["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml") };

		var result = await Validate(Fetcher(files), CiEnvironment(), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		var amend = (await ReadMetadata()).Amends.Should().ContainSingle().Which;
		(amend.Removed, amend.Unmatched, amend.RemovalsUnchecked).Should().Be((2, 0, true));
	}

	// ── which files are amends ────────────────────────────────────────────────────────────────

	[Test]
	public async Task Amend_WhenBundleAndChangelogDirectoriesAreTheSame_IsNotCheckedAsAnEntry()
	{
		// language=yaml
		await WriteFile(
			"changelog.yml",
			"""
			bundle:
			  directory: docs/changelog
			  output_directory: docs/changelog
			pivot:
			  types:
			    feature: "type:feature"
			    bug-fix:
			    breaking-change:
			"""
		);
		await WriteFile("docs/changelog/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string> { ["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml") };

		var result = await Validate(Fetcher(files), "docs/changelog/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task Amend_WithAMalformedSuffix_IsReported()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-one.yaml", AmendYaml);

		var result = await Validate("docs/releases/9.3.0.amend-one.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-one.yaml amend file name '9.3.0.amend-one.yaml' must be {parent}.amend-{N}.yaml with N of 1 or more"
			);
	}

	[Test]
	public async Task Amend_InTheRootBundleDirectory_IsValidated()
	{
		// language=yaml
		await WriteFile(
			"changelog.yml",
			"""
			bundle:
			  output_directory: .
			pivot:
			  types:
			    feature: "type:feature"
			    bug-fix:
			    breaking-change:
			"""
		);
		await WriteFile("9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string> { ["/bundle/elasticsearch/registry.json"] = Registry("9.2.0.yaml") };

		var result = await Validate(Fetcher(files), "9.3.0.amend-1.yaml");

		result.Should().BeFalse("the parent is not published, which only the amend validator can say");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error 9.3.0.amend-1.yaml '9.3.0.yaml' has not been released: it is not in the published bundle registry for elasticsearch. Only a released bundle can be amended. To change an unreleased version, add or edit its changelog files."
			);
	}

	// ── notes without versions, and stale summaries ───────────────────────────────────────────

	[Test]
	public async Task Note_WithoutVersions_DoesNotCallTheRegistry()
	{
		await WriteFile("changelog.yml", Config);
		// language=yaml
		await WriteFile(
			"docs/changelog/note-no-versions.yml",
			"""
			title: Known issue
			type: known-issue
			products:
			  - product: elasticsearch
			"""
		);
		var handler = new StubBundleRegistryHandler(("9.3.0.yaml", "9.3.0"));

		var result = await Validate(new CdnChangelogFetcher(LoggerFactory, FileSystem, handler), "docs/changelog/note-no-versions.yml");

		result.Should().BeFalse();
		handler.RequestedPaths.Should().BeEmpty();
	}

	[Test]
	public async Task Summaries_ARevisionWithoutNotesOrAmends_ReplacesTheEarlierSummaries()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string> { ["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml") };
		var fetcher = Fetcher(files);

		_ = await Validate(
			fetcher,
			CiEnvironment(),
			"docs/changelog/note-known-issue-aggregations.yml",
			"docs/releases/9.3.0.amend-1.yaml"
		);
		var first = await ReadMetadata();
		first.Notes.Should().ContainSingle();
		first.Amends.Should().ContainSingle();

		// A later revision of the PR no longer touches either file
		var second = await Validate(fetcher, CiEnvironment(), "README.md");

		second.Should().BeTrue();
		var metadata = await ReadMetadata();
		metadata.Notes.Should().NotBeNull().And.BeEmpty();
		metadata.Amends.Should().NotBeNull().And.BeEmpty();
	}

	// ── orphaned amends, preserved fields, exclusions per tree ────────────────────────────────

	[Test]
	public async Task Amend_SameNameAmendInATreeWithoutTheParent_Fails()
	{
		// kibana does not list the parent, but it holds an amend of this name that the upload would overwrite
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", TwoProductAmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/registry.json"] = Registry("9.3.0.amend-1.yaml"),
			["/bundle/kibana/9.3.0.amend-1.yaml"] = TwoProductAmendYaml.Replace("late.yaml", "other.yaml")
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' is already published in the kibana tree, and this file differs from it in its products, in the entries and exclusions it names or the fields of those entries, or in whether it sets the intro. A published amend cannot change; add your changes as '9.3.0.amend-2.yaml'. (Private references and the text of descriptions are not compared, because the changelog scrubber rewrites them.)
			warning docs/releases/9.3.0.amend-1.yaml '9.3.0.yaml' is not in the published bundle registry for kibana. The amend is uploaded there without a published parent.
			"""
			);
	}

	[Test]
	public async Task Amend_SameAmendInATreeWithoutTheParent_OnlyWarns()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", TwoProductAmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/registry.json"] = Registry("9.3.0.amend-1.yaml"),
			["/bundle/kibana/9.3.0.amend-1.yaml"] = TwoProductAmendYaml
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task Amend_PublishedCopyWithAnotherEntryType_IsNotTheSameAmend()
	{
		// The source file name and checksum are the same, but the type is a field the scrubber keeps
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/elasticsearch/9.3.0.amend-1.yaml"] = AmendYaml.Replace("type: feature", "type: bug-fix")
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	private static string ExclusionAmendFor(params string[] products)
	{
		var list = string.Join("\n", products.Select(p => $"  - product: {p}\n    target: 9.3.0\n    repo: {p}\n    owner: elastic"));
		return $"products:\n{list}\nexclude-entries:\n  - file:\n      name: existing.yaml\n      checksum: abc123\n";
	}

	[Test]
	[Arguments("elasticsearch", "kibana")]
	[Arguments("kibana", "elasticsearch")]
	public async Task Amend_ExclusionThatIsANoOpInOneTree_WarnsWhateverTheProductOrder(string first, string second)
	{
		// elasticsearch's bundle has the entry, kibana's does not
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", ExclusionAmendFor(first, second));
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml"),
			["/bundle/kibana/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "other.yaml")
		};

		var result = await Validate(Fetcher(files), CiEnvironment(), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning docs/releases/9.3.0.amend-1.yaml exclude-entries[0] ('existing.yaml') matches no entry in the kibana tree's bundle at that point, so it removes nothing there"
			);
		var amend = (await ReadMetadata()).Amends.Should().ContainSingle().Which;
		(amend.Removed, amend.Unmatched).Should().Be((1, 0));
	}

	[Test]
	public async Task Amend_ExclusionCheck_DownloadsOnlyTheParentAndTheEarlierAmends()
	{
		// amend-3 and the notes sidecar are listed but not served: a check that downloaded them would fail
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-2.yaml", ExclusionAmendFor("elasticsearch"));
		var handler = new StubBundleRegistryHandler(
			("9.3.0.yaml", null),
			("9.3.0.amend-1.yaml", null),
			("9.3.0.amend-3.yaml", null),
			("9.3.0.amend-notes.yaml", null)
		)
			.WithFile("elasticsearch", "9.3.0.yaml", AmendYaml.Replace("late.yaml", "existing.yaml"))
			.WithFile("elasticsearch", "9.3.0.amend-1.yaml", AmendYaml.Replace("late.yaml", "earlier.yaml"));

		var result = await Validate(
			new CdnChangelogFetcher(LoggerFactory, FileSystem, handler),
			CiEnvironment(),
			"docs/releases/9.3.0.amend-2.yaml"
		);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		handler
			.RequestedPaths
			.Should()
			.BeEquivalentTo(
				"/bundle/elasticsearch/registry.json",
				"/bundle/elasticsearch/9.3.0.yaml",
				"/bundle/elasticsearch/9.3.0.amend-1.yaml"
			);
		(await ReadMetadata()).Amends.Should().ContainSingle().Which.RemovalsUnchecked.Should().BeFalse();
	}

	[Test]
	public async Task Amend_ExcludingAnEntryThatALowerAmendOfTheSamePrAdds_RemovesIt()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		await WriteFile("docs/releases/9.3.0.amend-2.yaml", ExclusionAmendFor("elasticsearch").Replace("existing.yaml", "late.yaml"));
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml")
		};

		var result = await Validate(
			Fetcher(files),
			CiEnvironment(),
			"docs/releases/9.3.0.amend-1.yaml",
			"docs/releases/9.3.0.amend-2.yaml"
		);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		var amends = (await ReadMetadata()).Amends!.ToDictionary(a => a.File);
		amends["docs/releases/9.3.0.amend-2.yaml"].Removed.Should().Be(1);
	}

	[Test]
	public async Task Amend_TwoExclusionsThatNameTheSameEntry_RemoveItOnce()
	{
		await WriteFile("changelog.yml", Config);
		// language=yaml
		await WriteFile(
			"docs/releases/9.3.0.amend-1.yaml",
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    repo: elasticsearch
			    owner: elastic
			exclude-entries:
			  - file:
			      name: existing.yaml
			      checksum: abc123
			  - file:
			      name: existing.yaml
			      checksum: ""
			"""
		);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml")
		};

		var result = await Validate(Fetcher(files), CiEnvironment(), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		var amend = (await ReadMetadata()).Amends.Should().ContainSingle().Which;
		(amend.Removed, amend.Unmatched).Should().Be((1, 0));
	}

	// ── names that are entries or notes, not amends ───────────────────────────────────────────

	// language=yaml
	private const string SharedDirectoryConfig =
		"""
		bundle:
		  directory: docs/changelog
		  output_directory: docs/changelog
		pivot:
		  types:
		    feature: "type:feature"
		    bug-fix:
		    breaking-change:
		    known-issue:
		""";

	[Test]
	public async Task Entry_WhoseSlugContainsAmend_IsStillAnEntry()
	{
		await WriteFile("changelog.yml", SharedDirectoryConfig);
		// language=yaml
		await WriteFile(
			"docs/changelog/42-fix.amend-api.yaml",
			"""
			title: Fix the amend API
			type: feature
			products:
			  - product: elasticsearch
			"""
		);

		var result = await Validate("docs/changelog/42-fix.amend-api.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task Note_WhoseSlugContainsAmend_IsStillANote()
	{
		await WriteFile("changelog.yml", SharedDirectoryConfig);
		await WriteFile("docs/changelog/note-the.amend-api.yml", NoteYaml);

		var result = await Validate("docs/changelog/note-the.amend-api.yml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	// ── helpers ──────────────────────────────────────────────────────────────────────────────

	private static string Registry(params string[] files) => Registry([.. files.Select(f => (f, (string?)null))]);

	private static string Registry(params (string File, string? Target)[] bundles) =>
		JsonSerializer.Serialize(new { schema_version = 1, bundles = bundles.Select(b => new { file = b.File, target = b.Target }) });

	private CdnChangelogFetcher Fetcher(Dictionary<string, string> files) => new(LoggerFactory, FileSystem, new MapHandler(files));

	private static IEnvironmentVariables CiEnvironment()
	{
		var env = A.Fake<IEnvironmentVariables>();
		A.CallTo(() => env.IsRunningOnCI).Returns(true);
		return env;
	}

	private async Task WriteFile(string relPath, string content)
	{
		var fullPath = FileSystem.Path.Join(Root, relPath);
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(fullPath)!);
		await FileSystem.File.WriteAllTextAsync(fullPath, content);
	}

	private Task<bool> Validate(params string[] files) => Validate(null, null, files);

	private Task<bool> Validate(CdnChangelogFetcher? fetcher, params string[] files) => Validate(fetcher, null, files);

	private Task<bool> Validate(CdnChangelogFetcher? fetcher, IEnvironmentVariables? env, params string[] files) =>
		Validate(fetcher, env, [], files);

	private Task<bool> Validate(CdnChangelogFetcher? fetcher, IEnvironmentVariables? env, string[] prLabels, string[] files)
	{
		var service = new ChangelogEntryValidationService(
			LoggerFactory,
			ConfigurationContext,
			A.Fake<IGitHubPrService>(),
			RunnerTempFileSystem,
			env,
			fetcher
		);
		var args = new ValidateEntriesArguments
		{
			ConfigFile = Path.Join(Root, "changelog.yml"),
			Owner = "elastic",
			Repo = "elasticsearch",
			PrNumber = 42,
			PrLabels = prLabels,
			Files = files
		};
		return service.ValidateEntries(Collector, args, CancellationToken.None);
	}

	private async Task<GithubDecisionMetadata> ReadMetadata()
	{
		var path = RunnerTempFileSystem.Path.Combine(
			RunnerTempFileSystem.Path.GetFullPath(".artifacts/changelog-decision"),
			"metadata.json"
		);
		var json = await RunnerTempFileSystem.File.ReadAllTextAsync(path);
		return JsonSerializer.Deserialize(json, GithubDecisionMetadataJsonContext.Default.GithubDecisionMetadata)!;
	}

	private sealed class MapHandler(Dictionary<string, string> files) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(
				files.TryGetValue(request.RequestUri!.AbsolutePath, out var content)
					? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) }
					: new HttpResponseMessage(HttpStatusCode.NotFound)
			);
	}
}
