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
				"error docs/changelog/note-no-versions.yml This note doesn't say which releases it applies to. Add the versions under versions:, for example versions: [9.3.0]."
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
				"error docs/changelog/42-not-a-note.yaml versions is only used in notes. Remove it, or rename the file to start with note- if it is a note."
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
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.yaml' isn't a published release notes file, so 9.3.0 can't be amended. If 9.3.0 is released, use the published file name. If it isn't, add or edit its changelog files instead; they're included when it's released."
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
				Version = "9.3.0",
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
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' is already published and can't be changed. Undo your edits to it and put them in a new file named '9.3.0.amend-2.yaml'."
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
				"error docs/releases/9.3.0.amend-notes.yaml '9.3.0.amend-notes.yaml' is created automatically and can't be added by hand. Remove it from your PR. To add a note, use docs-builder release note."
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
				"error docs/releases/9.3.0.amend-1.yaml The entry `A late addition` is for kibana, but this amend changes elasticsearch. Change the entry's product, or move it to an amend of a kibana release."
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
				"warning docs/releases/9.3.0.amend-1.yaml Not released yet: 9.3.0 for kibana. The amend only takes effect there once it is."
			);
	}

	[Test]
	public async Task Amend_PublishedAmendOfTheSameNameIsNotValidYaml_SaysSoWithoutAskingToRetry()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/elasticsearch/9.3.0.amend-1.yaml"] = "entries: [unclosed"
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml Couldn't check the existing amends of 9.3.0 (elasticsearch: the published '9.3.0.amend-1.yaml' isn't valid YAML; tell the docs team)."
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
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' is already published and can't be changed. Undo your edits to it and put them in a new file named '9.3.0.amend-2.yaml'."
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
				"error docs/releases/9.3.0.amend-1.yaml Couldn't check the existing amends of 9.3.0 (kibana: the release notes service returned unexpected data). Try again in a few minutes. If it keeps happening, tell the docs team."
			);
	}

	// language=yaml
	private const string BundleYaml =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		entries: []
		""";

	[Test]
	public async Task Bundle_PublishedBundleChangedInThePr_FailsAndPointsToAmend()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.yaml", BundleYaml);
		var handler = new StubBundleRegistryHandler(("9.3.0.yaml", null));

		var result = await Validate(new CdnChangelogFetcher(LoggerFactory, FileSystem, handler), "docs/releases/9.3.0.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.yaml '9.3.0.yaml' is a published bundle of elasticsearch, and a published bundle never changes. To change a release that shipped, run `docs-builder release amend` and commit the amend file it writes instead of editing the bundle."
			);
	}

	[Test]
	public async Task Bundle_RegistryThatCannotBeRead_FailsInsteadOfLettingTheEditThrough()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.yaml", BundleYaml);
		var handler = new StubBundleRegistryHandler(System.Net.HttpStatusCode.InternalServerError);

		var result = await Validate(new CdnChangelogFetcher(LoggerFactory, FileSystem, handler), "docs/releases/9.3.0.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.yaml Couldn't check whether '9.3.0.yaml' is a published bundle of elasticsearch because the release notes service didn't respond. Try again in a few minutes."
			);
	}

	[Test]
	public async Task Bundle_BundleThatIsNotPublished_Passes()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.yaml", BundleYaml);
		var handler = new StubBundleRegistryHandler(("9.2.0.yaml", null));

		var result = await Validate(new CdnChangelogFetcher(LoggerFactory, FileSystem, handler), "docs/releases/9.3.0.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task Bundle_ChangedWithoutAReleaseNotesService_IsNotChecked()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.yaml", BundleYaml);

		var result = await Validate((CdnChangelogFetcher?)null, "docs/releases/9.3.0.yaml");

		result.Should().BeTrue();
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
				"warning docs/releases/9.3.0.amend-1.yaml 'typo.yaml' isn't in the 9.3.0 release notes (or its content changed), so removing it does nothing. Check the file name."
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
				"error docs/releases/9.3.0.amend-one.yaml '9.3.0.amend-one.yaml' isn't a valid amend name. Create amends with docs-builder release amend, which names them like 9.3.0.amend-1.yaml."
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
				"error 9.3.0.amend-1.yaml '9.3.0.yaml' isn't a published release notes file, so 9.3.0 can't be amended. If 9.3.0 is released, use the published file name. If it isn't, add or edit its changelog files instead; they're included when it's released."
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
				error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' is already published and can't be changed. Undo your edits to it and put them in a new file named '9.3.0.amend-2.yaml'.
				warning docs/releases/9.3.0.amend-1.yaml Not released yet: 9.3.0 for kibana. The amend only takes effect there once it is.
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
				"warning docs/releases/9.3.0.amend-1.yaml 'existing.yaml' isn't in the 9.3.0 release notes for kibana (or its content changed), so removing it does nothing there."
			);
		var amend = (await ReadMetadata()).Amends.Should().ContainSingle().Which;
		(amend.Removed, amend.Unmatched).Should().Be((1, 0));
	}

	[Test]
	public async Task Amend_LowerAmendOfTheSamePrDeclaringTheProductWithAnotherCase_DoesNotApplyToThatTree()
	{
		// Upload keeps the case of the product id, so an amend for 'Kibana' is not uploaded to the kibana tree
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", TwoProductAmendYaml.Replace("product: kibana", "product: Kibana"));
		await WriteFile(
			"docs/releases/9.3.0.amend-2.yaml",
			ExclusionAmendFor("elasticsearch", "kibana").Replace("existing.yaml", "late.yaml")
		);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml"),
			["/bundle/kibana/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml")
		};

		var result = await Validate(
			Fetcher(files),
			CiEnvironment(),
			"docs/releases/9.3.0.amend-1.yaml",
			"docs/releases/9.3.0.amend-2.yaml"
		);

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning docs/releases/9.3.0.amend-1.yaml Not released yet: 9.3.0 for Kibana. The amend only takes effect there once it is.
			warning docs/releases/9.3.0.amend-2.yaml 'late.yaml' isn't in the 9.3.0 release notes for kibana (or its content changed), so removing it does nothing there.
			"""
			);
	}

	[Test]
	public async Task Amend_ExclusionsOfTheSameFileThatEachMatchInADifferentTree_DoNotWarn()
	{
		// elasticsearch's bundle has existing.yaml as abc123, kibana's as def456; the amend removes each version
		await WriteFile("changelog.yml", Config);
		await WriteFile(
			"docs/releases/9.3.0.amend-1.yaml",
			"products:\n  - product: elasticsearch\n    target: 9.3.0\n    repo: elasticsearch\n    owner: elastic\n  - product: kibana\n    target: 9.3.0\n    repo: kibana\n    owner: elastic\n" +
				"exclude-entries:\n  - file:\n      name: existing.yaml\n      checksum: abc123\n  - file:\n      name: existing.yaml\n      checksum: def456\n"
		);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml"),
			["/bundle/kibana/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml").Replace("abc123", "def456")
		};

		var result = await Validate(Fetcher(files), CiEnvironment(), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
		var amend = (await ReadMetadata()).Amends.Should().ContainSingle().Which;
		(amend.Removed, amend.Unmatched).Should().Be((2, 0));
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
	public async Task Amend_WithADatePrefixInABundleDirectory_IsNotTakenForAnEntry()
	{
		// 2026-07-07 parses as the PR number 2026, but the entry convention only applies in the changelog directory
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/serverless/2026-07-07.amend-one.yaml", AmendYaml);

		var result = await Validate("docs/releases/serverless/2026-07-07.amend-one.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/serverless/2026-07-07.amend-one.yaml '2026-07-07.amend-one.yaml' isn't a valid amend name. Create amends with docs-builder release amend, which names them like 9.3.0.amend-1.yaml."
			);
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

	// ── wording: what is wrong and how to fix it ──────────────────────────────────────────────

	[Test]
	public async Task Amend_EntryWithoutTitleTypeOrProducts_SaysWhatToAdd()
	{
		await WriteFile("changelog.yml", Config);
		// language=yaml
		await WriteFile(
			"docs/releases/9.3.0.amend-1.yaml",
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			entries:
			  - file:
			      name: a.yaml
			      checksum: abc
			  - file:
			      name: b.yaml
			      checksum: def
			    title: Second entry
			exclude-entries:
			  - file:
			      checksum: "000"
			"""
		);

		var result = await Validate("docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
				error docs/releases/9.3.0.amend-1.yaml The first entry has no title. Add a title: line to it.
				error docs/releases/9.3.0.amend-1.yaml The first entry has no type. Add a type: line to it.
				error docs/releases/9.3.0.amend-1.yaml The first entry has no products. Add a products: list to it.
				error docs/releases/9.3.0.amend-1.yaml The entry `Second entry` has no type. Add a type: line to it.
				error docs/releases/9.3.0.amend-1.yaml The entry `Second entry` has no products. Add a products: list to it.
				error docs/releases/9.3.0.amend-1.yaml The first removal has no file name. Add a name: line under its file: block.
				"""
			);
	}

	[Test]
	public async Task Amend_WithoutProducts_SaysHowToCreateItAgain()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", "entries: []\n");

		var result = await Validate("docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml This amend doesn't say which products it changes. Create it again with docs-builder release amend."
			);
	}

	[Test]
	public async Task Amend_ThatDoesNothing_Warns()
	{
		await WriteFile("changelog.yml", Config);
		// language=yaml
		await WriteFile(
			"docs/releases/9.3.0.amend-1.yaml",
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			"""
		);

		var result = await Validate("docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning docs/releases/9.3.0.amend-1.yaml This amend doesn't add or remove any entries or change the intro, so it does nothing."
			);
	}

	[Test]
	public async Task Amend_UnreadableYaml_SaysSoAndKeepsTheDetailInTheLog()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", "products: [unclosed\n");

		var result = await Validate("docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' isn't valid YAML, so it can't be read. The exact error is in the verbose log."
			);
		Logged.Should().Contain(m => m.Contains("Could not parse the amend docs/releases/9.3.0.amend-1.yaml"));
	}

	[Test]
	[NotInParallel]
	public async Task Amend_InvalidCdnSetting_SaysHowToFixIt()
	{
		var previous = Environment.GetEnvironmentVariable(ChangelogCdn.BaseUrlEnvironmentVariable);
		Environment.SetEnvironmentVariable(ChangelogCdn.BaseUrlEnvironmentVariable, "not a url");
		try
		{
			await WriteFile("changelog.yml", Config);
			await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);

			var result = await Validate(Fetcher(new Dictionary<string, string>()), "docs/releases/9.3.0.amend-1.yaml");

			result.Should().BeFalse();
			Collector
				.Diagnostics
				.ToSnapshotText()
				.Should()
				.MatchInlineSnapshot(
					"error docs/releases/9.3.0.amend-1.yaml DOCS_BUILDER_CHANGELOG_CDN isn't a valid URL. Unset it, or set it to a full https:// address."
				);
		}
		finally
		{
			Environment.SetEnvironmentVariable(ChangelogCdn.BaseUrlEnvironmentVariable, previous);
		}
	}

	[Test]
	public async Task Amend_ReleaseCannotBeChecked_KeepsTheUrlAndStatusInTheLog()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);

		var result = await Validate(
			new CdnChangelogFetcher(LoggerFactory, FileSystem, new StubBundleRegistryHandler(HttpStatusCode.InternalServerError)),
			"docs/releases/9.3.0.amend-1.yaml"
		);

		result.Should().BeFalse();
		Collector.Diagnostics.ToSnapshotText().Should().NotContain("http").And.NotContain("500");
		Logged.Should().Contain(
			m => m.Contains("registry.json") && m.Contains("Could not fetch the changelog registry") && m.Contains("500")
		);
	}

	[Test]
	public async Task Amend_LowerAmendOfTheSamePr_AppliesOnlyToTheProductsItTargets()
	{
		// amend-1 adds late.yaml for elasticsearch only; kibana never gets it, so a kibana exclusion of it removes nothing there
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		await WriteFile(
			"docs/releases/9.3.0.amend-2.yaml",
			ExclusionAmendFor("elasticsearch", "kibana").Replace("existing.yaml", "late.yaml")
		);
		var parent = AmendYaml.Replace("late.yaml", "existing.yaml");
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = parent,
			["/bundle/kibana/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/kibana/9.3.0.yaml"] = parent
		};

		var result = await Validate(
			Fetcher(files),
			CiEnvironment(),
			"docs/releases/9.3.0.amend-1.yaml",
			"docs/releases/9.3.0.amend-2.yaml"
		);

		result.Should().BeTrue();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning docs/releases/9.3.0.amend-2.yaml 'late.yaml' isn't in the 9.3.0 release notes for kibana (or its content changed), so removing it does nothing there."
			);
		var amends = (await ReadMetadata()).Amends!.ToDictionary(a => a.File);
		amends["docs/releases/9.3.0.amend-2.yaml"].Removed.Should().Be(1);
	}

	// ── a PR that only adds notes or amends needs the skip label ─────────────────────────────

	private const string SkipLabels = "changelog:skip, skip:releaseNotes";

	private static string ConfigWithSkipLabels => $"{Config}\nrules:\n  create:\n    exclude: \"{SkipLabels}\"\n";

	// language=yaml
	private const string EntryYaml =
		"""
		title: A fix
		type: feature
		products:
		  - product: elasticsearch
		    lifecycle: ga
		""";

	[Test]
	public async Task NotesOnlyPr_WithoutASkipLabel_FailsAndListsEveryConfiguredLabel()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate(null, null, [], ["docs/changelog/note-known-issue-aggregations.yml"]);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  This PR only adds notes or amends. To keep it out of the release notes as a change of its own, add one of these labels: `changelog:skip`, `skip:releaseNotes`."
			);
	}

	[Test]
	public async Task NotesOnlyPr_WithoutASkipLabel_IsEntriesInvalidInTheDecisionMetadata()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate(null, CiEnvironment(), [], ["docs/changelog/note-known-issue-aggregations.yml"]);

		result.Should().BeFalse();
		var metadata = await ReadMetadata();
		metadata.Status.Should().Be("entries-invalid");
		metadata.EntryFindings.Should().ContainSingle(f => f.File == string.Empty && f.Message.Contains("add one of these labels"));
	}

	[Test]
	public async Task NotesOnlyPr_WithATypeLabelAndNoSkipLabel_Fails()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate(null, null, ["type:feature"], ["docs/changelog/note-known-issue-aggregations.yml"]);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	[Test]
	public async Task NotesOnlyPr_WithASkipLabel_Passes()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate(null, null, ["skip:releaseNotes"], ["docs/changelog/note-known-issue-aggregations.yml"]);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task NotesOnlyPr_WithASkipLabel_StillValidatesTheNote()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(
			"docs/changelog/note-no-versions.yml",
			"title: Known issue\ntype: known-issue\nproducts:\n  - product: elasticsearch\n"
		);

		var result = await Validate(null, null, ["changelog:skip"], ["docs/changelog/note-no-versions.yml"]);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/changelog/note-no-versions.yml This note doesn't say which releases it applies to. Add the versions under versions:, for example versions: [9.3.0]."
			);
	}

	[Test]
	public async Task AmendOnlyPr_WithoutASkipLabel_Fails()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);

		var result = await Validate(null, null, [], ["docs/releases/9.3.0.amend-1.yaml"]);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  This PR only adds notes or amends. To keep it out of the release notes as a change of its own, add one of these labels: `changelog:skip`, `skip:releaseNotes`."
			);
	}

	[Test]
	public async Task NotesAndAmendsOnlyPr_WithoutASkipLabel_FailsOnce()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);

		var result = await Validate(
			null,
			null,
			[],
			["docs/changelog/note-known-issue-aggregations.yml", "docs/releases/9.3.0.amend-1.yaml"]
		);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	[Test]
	public async Task NoteAndAnUnrelatedFile_WithoutASkipLabel_Passes()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate(null, null, [], ["docs/changelog/note-known-issue-aggregations.yml", "README.md"]);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task EntryAndANote_WithoutASkipLabel_Passes()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);
		await WriteFile("docs/changelog/42-a-fix.yaml", EntryYaml);

		var result = await Validate(null, null, [], ["docs/changelog/note-known-issue-aggregations.yml", "docs/changelog/42-a-fix.yaml"]);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task TwoEntryFilesForOnePr_InTheSamePr_Fail()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/42-a-fix.yaml", EntryYaml);
		await WriteFile("docs/changelog/42-b-fix.yml", EntryYaml);

		var result = await Validate(null, null, [], ["docs/changelog/42-a-fix.yaml", "docs/changelog/42-b-fix.yml"]);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  PR #42 has more than one changelog file: docs/changelog/42-a-fix.yaml, docs/changelog/42-b-fix.yml. Each pull request has one entry, and only one of these files is kept in the release notes. Merge them into one file or delete all but one."
			);
	}

	[Test]
	public async Task AnEntryFile_ForAPrThatAlreadyHasOneInTheDirectory_Fails()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/42-a-fix.yaml", EntryYaml);
		await WriteFile("docs/changelog/42-b-fix.yaml", EntryYaml);

		var result = await Validate(null, null, [], ["docs/changelog/42-b-fix.yaml"]);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	[Test]
	public async Task EntryFilesForDifferentPrs_Pass()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile("docs/changelog/42-a-fix.yaml", EntryYaml);
		await WriteFile("docs/changelog/43-a-fix.yaml", EntryYaml.Replace("42", "43", StringComparison.Ordinal));

		var result = await Validate(null, null, [], ["docs/changelog/42-a-fix.yaml"]);

		result.Should().BeTrue();
	}

	private const string NotePath = "docs/changelog/note-known-issue-aggregations.yml";

	private IGitHubPrService PrServiceFor(
		string[] changed,
		string[]? removed,
		string[]? labelsOnGitHub = null,
		bool labelsUnavailable = false
	)
	{
		var prService = A.Fake<IGitHubPrService>();
		A.CallTo(() => prService.FetchChangedFilesAsync(A<string>._, A<string>._, A<int>._, A<CancellationToken>._)).Returns(
			Task.FromResult<IReadOnlyList<string>?>(changed)
		);
		A.CallTo(() => prService.FetchRemovedFilesAsync(A<string>._, A<string>._, A<int>._, A<CancellationToken>._)).Returns(
			Task.FromResult<IReadOnlyList<string>?>(removed)
		);
		A.CallTo(() => prService.FetchPrInfoAsync(A<string>._, A<string?>._, A<string?>._, A<CancellationToken>._)).Returns(
			Task.FromResult<GitHubPrInfo?>(labelsUnavailable ? null : new GitHubPrInfo { Labels = labelsOnGitHub ?? [] })
		);
		return prService;
	}

	private Task<bool> ValidateViaApi(IGitHubPrService prService, string[]? prLabels) =>
		new ChangelogEntryValidationService(LoggerFactory, ConfigurationContext, prService, RunnerTempFileSystem).ValidateEntries(
			Collector,
			new ValidateEntriesArguments
			{
				ConfigFile = Path.Join(Root, "changelog.yml"),
				Owner = "elastic",
				Repo = "elasticsearch",
				PrNumber = 42,
				PrLabels = prLabels
			},
			CancellationToken.None
		);

	[Test]
	public async Task NotesOnlyPr_ThatAlsoRemovesAFile_PassesWithoutASkipLabel()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: ["README.md"]), prLabels: []);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task NotesOnlyPr_ThatRemovesNothing_FailsWithoutASkipLabelThroughTheApi()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: []), prLabels: []);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	[Test]
	public async Task NotesOnlyPr_WithoutSuppliedLabels_UsesTheLabelsOnGitHub()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: [], labelsOnGitHub: ["skip:releaseNotes"]), prLabels: null);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task NotesOnlyPr_WithoutSuppliedLabelsAndNoneOnGitHub_Fails()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: [], labelsOnGitHub: []), prLabels: null);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	[Test]
	public async Task NotesOnlyPr_WhoseLabelsGitHubCannotRead_IsReportedAsNotChecked()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: [], labelsUnavailable: true), prLabels: null);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Couldn't read the labels of this PR from GitHub, so the skip label wasn't checked. Pass --pr-labels with the labels of the PR, or try again."
			);
	}

	[Test]
	public async Task NotesOnlyPr_WhoseRemovedFilesGitHubCannotRead_IsReportedAsNotChecked()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: null), prLabels: []);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Couldn't read the removed files of this PR from GitHub, so the skip label wasn't checked. Try again in a few minutes."
			);
	}

	[Test]
	public async Task NotesOnlyPr_ThatRemovesAnAmendWhoseFolderIsGone_StillNeedsTheSkipLabel()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: ["docs/releases/kibana/9.3.0.amend-1.yaml"]), prLabels: []);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
	}

	[Test]
	public async Task NotesOnlyPr_ThatRemovesAnotherFile_PassesEvenWhenTheLabelsCannotBeRead()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: ["README.md"], labelsUnavailable: true), prLabels: null);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task NotesOnlyPr_ThatRenamesANote_StillNeedsTheSkipLabel()
	{
		await WriteFile("changelog.yml", ConfigWithSkipLabels);
		await WriteFile(NotePath, NoteYaml);

		var result = await ValidateViaApi(PrServiceFor([NotePath], removed: ["docs/changelog/note-old-name.yml"]), prLabels: []);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  This PR only adds notes or amends. To keep it out of the release notes as a change of its own, add one of these labels: `changelog:skip`, `skip:releaseNotes`."
			);
	}

	[Test]
	public async Task NotesOnlyPr_WithNoSkipLabelConfigured_Passes()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate("docs/changelog/note-known-issue-aggregations.yml");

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
