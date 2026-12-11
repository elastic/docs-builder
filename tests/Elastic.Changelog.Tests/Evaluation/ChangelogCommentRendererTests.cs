// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Evaluation;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Evaluation;

public class ChangelogCommentRendererTests
{
	[Test]
	public void RenderEntryCommitted_EscapesUrlComponents()
	{
		var body = ChangelogCommentRenderer.RenderEntryCommitted("elastic", "test repo", "feature/my branch", "docs/changelog/42 fix.yaml");

		body.Should().Contain("feature%2Fmy%20branch");
		body.Should().Contain("42%20fix.yaml");
	}

	[Test]
	public void RenderCommentOnly_WithYaml_ContainsCodeFence()
	{
		var body = ChangelogCommentRenderer.RenderCommentOnly("docs/changelog", "type: feature\ntitle: Test", "42.yaml", false, false);

		body.Should().Contain("```yaml");
		body.Should().Contain("type: feature");
	}

	[Test]
	public void RenderCommentOnly_ForkVariant_ContainsInformationalGuidance()
	{
		var body = ChangelogCommentRenderer.RenderCommentOnly(
			"docs/changelog",
			"type: feature",
			"42.yaml",
			isFork: true,
			commitFailed: false
		);

		body.Should().Contain("regenerated from the live PR record");
	}

	[Test]
	public void RenderCommentOnly_CommitFailedVariant_ContainsFailureGuidance()
	{
		var body = ChangelogCommentRenderer.RenderCommentOnly(
			"docs/changelog",
			"type: feature",
			"42.yaml",
			isFork: false,
			commitFailed: true
		);

		body.Should().Contain("could not commit");
	}

	[Test]
	public void RenderCommentOnly_NoYaml_ContainsWarning()
	{
		var body = ChangelogCommentRenderer.RenderCommentOnly("docs/changelog", null, null, false, false);

		body.Should().Contain("could not be read");
	}

	[Test]
	public void RenderLabelsNeeded_TypeMissing_ContainsTypeLabelHeadline()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded("type:bug,type:feature", null, null, null);

		body.Should().Contain("Changelog label needed");
		body.Should().Contain("type:feature");
		body.Should().Contain("type:bug");
	}

	[Test]
	public void RenderLabelsNeeded_TypeMissing_RendersInlineLabels()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded("type:bug,type:feature", null, null, null);

		body.Should().Contain("`type:bug`");
		body.Should().Contain("`type:feature`");
		body.Should().NotContain("| Label |");
	}

	[Test]
	public void RenderLabelsNeeded_WithOwnerRepo_RendersConfigFileLink()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(
			"type:bug",
			null,
			null,
			"docs/changelog.yml",
			owner: "elastic",
			repo: "docs",
			defaultBranch: "main"
		);

		body.Should().Contain("[current changelog configuration](https://github.com/elastic/docs/blob/main/docs/changelog.yml)");
	}

	[Test]
	public void RenderLabelsNeeded_ProductMissing_ContainsProductLabelHeadline()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(null, "| @Product:ECH | cloud |", null, null);

		body.Should().Contain("Product label needed");
		body.Should().Contain("@Product:ECH");
	}

	[Test]
	public void RenderLabelsNeeded_AmbiguousTypeLabels_ContainsMultipleTypeHeadline()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(null, null, null, null, ambiguousTypeLabels: "type:bug,type:feature");

		body.Should().Contain("Multiple type labels set");
		body.Should().Contain("type:bug");
		body.Should().Contain("type:feature");
	}

	[Test]
	public void RenderLabelsNeeded_BothMissing_ContainsBothTables()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded("type:bug,type:feature", "| @Product:ECH | cloud |", null, null);

		body.Should().Contain("Changelog labels needed");
		body.Should().Contain("type:feature");
		body.Should().Contain("@Product:ECH");
	}

	[Test]
	public void RenderResolved_ContainsTitleAndCheckmark()
	{
		var body = ChangelogCommentRenderer.RenderResolved();

		body.Should().Contain(ChangelogCommentRenderer.Title);
		body.Should().Contain("✅");
	}

	[Test]
	public void WrapCodeFence_ContentWithThreeBacktickRun_UsesFourBackticks()
	{
		var content = "prefix ``` suffix";
		var fenced = ChangelogCommentRenderer.WrapCodeFence(content);

		fenced.Should().StartWith("````");
	}

	[Test]
	public void WrapInlineCode_ValueStartsWithBacktick_AddsPadding()
	{
		var result = ChangelogCommentRenderer.WrapInlineCode("`starts-with-tick");

		result.Should().Contain(" `starts-with-tick ");
	}

	[Test]
	[Arguments("entry-committed")]
	[Arguments("comment-only")]
	[Arguments("labels-needed")]
	[Arguments("resolved")]
	public void AllBodies_StartWithTitle(string variant)
	{
		var body = variant switch
		{
			"entry-committed" => ChangelogCommentRenderer.RenderEntryCommitted("owner", "repo", "main", "file.yaml"),
			"comment-only" => ChangelogCommentRenderer.RenderCommentOnly(null, "type: feature", "42.yaml", false, false),
			"labels-needed" => ChangelogCommentRenderer.RenderLabelsNeeded("type:bug,type:feature", null, null, null),
			"resolved" => ChangelogCommentRenderer.RenderResolved(),
			_ => throw new InvalidOperationException()
		};

		body.Should().StartWith(ChangelogCommentRenderer.Title);
	}

	[Test]
	public void RenderCommentOnly_LongBody_TruncatesAt65536()
	{
		var longYaml = new string('x', 70_000);
		var body = ChangelogCommentRenderer.RenderCommentOnly(null, longYaml, "42.yaml", false, false);

		body.Length.Should().BeLessThanOrEqualTo(65_536);
		body.Should().Contain("truncated");
	}

	// ──────────────────────────────────────────────────────────────────────────────────────────────
	// RenderEntriesInvalid
	// ──────────────────────────────────────────────────────────────────────────────────────────────

	[Test]
	public void RenderEntriesInvalid_PrLevelFinding_HasNoFileHeading()
	{
		var findings = new List<EntryFinding>
		{
			new() { File = "", Severity = "Error", Message = "This PR only adds notes or amends. Add a skip label." }
		};

		var body = ChangelogCommentRenderer.RenderEntriesInvalid(findings, null);

		body.Should().MatchInlineSnapshot(
			"""
			### 📋 Changelog

			❌ **Changelog check failed** — fix the issues below and push again.

			- ❌ This PR only adds notes or amends. Add a skip label.
			"""
		);
	}

	[Test]
	public void RenderEntriesInvalid_PrLevelFindingNextToAFileFinding_ListsThePrLevelOneFirstWithoutAHeading()
	{
		var findings = new List<EntryFinding>
		{
			new()
			{
				File = "docs/changelog/note-a.yml",
				Severity = "Error",
				Message = "This note doesn't say which releases it applies to."
			},
			new() { File = "", Severity = "Error", Message = "This PR only adds notes or amends. Add a skip label." }
		};

		var body = ChangelogCommentRenderer.RenderEntriesInvalid(findings, null);

		body.Should().MatchInlineSnapshot(
			"""
			### 📋 Changelog

			❌ **Changelog check failed** — fix the issues below and push again.

			- ❌ This PR only adds notes or amends. Add a skip label.

			**`docs/changelog/note-a.yml`**
			- ❌ This note doesn't say which releases it applies to.
			"""
		);
	}

	[Test]
	public void RenderEntriesInvalid_StartsWithTitle()
	{
		var findings = new List<EntryFinding>
		{
			new() { File = "docs/changelog/42.yaml", Severity = "Error", Message = "title is required" }
		};
		var body = ChangelogCommentRenderer.RenderEntriesInvalid(findings, null);
		body.Should().StartWith(ChangelogCommentRenderer.Title);
	}

	[Test]
	public void RenderEntriesInvalid_ContainsHeadline()
	{
		var findings = new List<EntryFinding>
		{
			new() { File = "docs/changelog/42.yaml", Severity = "Error", Message = "title is required" }
		};
		var body = ChangelogCommentRenderer.RenderEntriesInvalid(findings, null);
		body.Should().Contain("❌ **Changelog check failed** — fix the issues below and push again.").And.NotContain("validation failed");
	}

	[Test]
	public void RenderEntriesInvalid_ErrorFinding_ContainsRedCross()
	{
		var findings = new List<EntryFinding>
		{
			new() { File = "docs/changelog/42.yaml", Severity = "Error", Message = "title is required" }
		};
		var body = ChangelogCommentRenderer.RenderEntriesInvalid(findings, null);
		body.Should().Contain("❌");
		body.Should().Contain("title is required");
	}

	[Test]
	public void RenderEntriesInvalid_WarningFinding_ContainsWarningIcon()
	{
		var findings = new List<EntryFinding>
		{
			new() { File = "docs/changelog/42.yaml", Severity = "Warning", Message = "title exceeds 80 characters" }
		};
		var body = ChangelogCommentRenderer.RenderEntriesInvalid(findings, null);
		body.Should().Contain("⚠️");
		body.Should().Contain("title exceeds 80 characters");
	}

	[Test]
	public void RenderEntriesInvalid_WithOwnerRepo_RendersFileLink()
	{
		var findings = new List<EntryFinding>
		{
			new() { File = "docs/changelog/42.yaml", Severity = "Error", Message = "title is required" }
		};
		var body = ChangelogCommentRenderer.RenderEntriesInvalid(
			findings,
			new ChangelogCommentRenderer.BlobLinkBase("elastic", "my-repo", "main")
		);
		body.Should().Contain("https://github.com/elastic/my-repo/blob/main/");
	}

	[Test]
	public void RenderEntriesInvalid_MultipleFindingsSameFile_GroupedUnderFile()
	{
		var findings = new List<EntryFinding>
		{
			new() { File = "docs/changelog/42.yaml", Severity = "Error", Message = "title is required" },
			new() { File = "docs/changelog/42.yaml", Severity = "Warning", Message = "description too long" }
		};
		var body = ChangelogCommentRenderer.RenderEntriesInvalid(findings, null);
		// File should appear only once as a header
		body.Split("42.yaml").Length.Should().Be(2);
	}

	// ──────────────────────────────────────────────────────────────────────────────────────────────
	// RenderMissingEntry
	// ──────────────────────────────────────────────────────────────────────────────────────────────

	[Test]
	public void RenderMissingEntry_StartsWithTitle()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry(null, 42);
		body.Should().StartWith(ChangelogCommentRenderer.Title);
	}

	[Test]
	public void RenderMissingEntry_ContainsPrNumber()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 99);
		body.Should().Contain("99.yaml");
		body.Should().Contain("pending");
	}

	[Test]
	public void RenderMissingEntry_DefaultDir_UsesDefaultPath()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry(null, 7);
		body.Should().Contain("docs/changelog/7.yaml");
	}

	[Test]
	public void RenderMissingEntry_CustomDir_UsesCustomPath()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("changelogs", 7);
		body.Should().Contain("changelogs/7.yaml");
	}

	[Test]
	public void RenderMissingEntry_Fork_ContainsBashScript()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 42, isFork: true, resolvedProducts: "my-product");
		body.Should().Contain("mkdir -p -- \"docs/changelog\"");
		body.Should().Contain("cat > \"docs/changelog/42.yaml\"");
		body.Should().Contain("product: my-product");
	}

	[Test]
	public void RenderMissingEntry_Fork_ContainsDocsBuilderScript()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 42, isFork: true);
		body.Should().Contain("docs-builder changelog add");
		body.Should().Contain("changelog add 42");
		body.Should().NotContain("--config");
		body.Should().NotContain("--output");
	}

	[Test]
	public void RenderMissingEntry_Fork_GitCommandsNotDuplicated()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 42, isFork: true);
		// git push should appear exactly once (in the shared "Then commit and push" block)
		body.Split("git push").Length.Should().Be(2);
	}

	[Test]
	public void RenderMissingEntry_Fork_ContainsForkGuidanceExplanation()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry(null, 5, isFork: true);
		body.Should().Contain("external contributor");
	}

	[Test]
	public void RenderMissingEntry_NotFork_DoesNotContainBashScript()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 42, isFork: false);
		body.Should().NotContain("cat >");
		body.Should().NotContain("docs-builder changelog add");
		body.Should().NotContain("disable");
	}

	[Test]
	public void RenderMissingEntry_Fork_HasSofterTone()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 42, isFork: true);
		body.Should().Contain("needed");
		body.Should().NotContain("disable");
	}

	[Test]
	public void RenderMissingEntry_NotFork_CanCommit_SaysPending()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 42, isFork: false, canCommit: true);
		body.Should().Contain("pending");
		body.Should().Contain("automatically");
	}

	[Test]
	public void RenderMissingEntry_NotFork_CannotCommit_SaysNeeded()
	{
		var body = ChangelogCommentRenderer.RenderMissingEntry("docs/changelog", 42, isFork: false, canCommit: false);
		body.Should().Contain("needed");
		body.Should().NotContain("automatically");
	}

	[Test]
	public void RenderRepositoryNotOnboarded_StartsWithTitle()
	{
		var body = ChangelogCommentRenderer.RenderRepositoryNotOnboarded("my-repo");
		body.Should().StartWith(ChangelogCommentRenderer.Title);
	}

	[Test]
	public void RenderRepositoryNotOnboarded_ContainsRepoAndYamlSnippet()
	{
		var body = ChangelogCommentRenderer.RenderRepositoryNotOnboarded("my-repo");
		body.Should().Contain("my-repo");
		body.Should().Contain("products.yml");
		body.Should().Contain("release-notes: true");
	}

	[Test]
	public void RenderRepositoryNotOnboarded_BacktickRepoName_FencedCorrectly()
	{
		// A repo name containing backticks should still render without breaking the fence
		var body = ChangelogCommentRenderer.RenderRepositoryNotOnboarded("normal-repo");
		body.Should().Contain("```yaml");
	}

	// ──────────────────────────────────────────────────────────────────────────────────────────────
	// RenderMissingImpactAction / RenderBreakingChangeCaptured
	// ──────────────────────────────────────────────────────────────────────────────────────────────

	[Test]
	public void RenderMissingImpactAction_BothMissing_ShowsBothHeadingsInTemplate()
	{
		var body = ChangelogCommentRenderer.RenderMissingImpactAction("impact,action", 42);

		body.Should().StartWith(ChangelogCommentRenderer.Title);
		body.Should().Contain("PR #42");
		body.Should().Contain("## Impact");
		body.Should().Contain("## Action");
	}

	[Test]
	public void RenderMissingImpactAction_OnlyActionMissing_TemplateHasOnlyAction()
	{
		var body = ChangelogCommentRenderer.RenderMissingImpactAction("action", 42);

		body.Should().Contain("## Action");
		body.Should().NotContain("## Impact");
	}

	[Test]
	public void RenderBreakingChangeCaptured_RendersDetailsWithFencedValues()
	{
		var body = ChangelogCommentRenderer.RenderBreakingChangeCaptured("Users break.", "Upgrade.");

		body.Should().StartWith("<details><summary>");
		body.Should().Contain("Users break.");
		body.Should().Contain("Upgrade.");
		body.Should().EndWith("</details>");
	}

	[Test]
	public void RenderBreakingChangeCaptured_MissingValue_ShowsNotProvided()
	{
		var body = ChangelogCommentRenderer.RenderBreakingChangeCaptured("Users break.", null);

		body.Should().Contain("_Not provided_");
	}

	[Test]
	public void RenderBreakingChangeCaptured_HostileContent_StaysInsideFence()
	{
		var body = ChangelogCommentRenderer.RenderBreakingChangeCaptured("```\n</details>\n```", "ok");

		// The fence around the value must be longer than the embedded backtick run.
		body.Should().Contain("````text\n```\n</details>\n```\n````");
	}

	[Test]
	public void RenderConflictingImpactAction_NamesEntryFileAndSections()
	{
		var body = ChangelogCommentRenderer.RenderConflictingImpactAction("docs/changelog/42.yaml", "impact,action", 42);

		body.Should().StartWith(ChangelogCommentRenderer.Title);
		body.Should().Contain("docs/changelog/42.yaml");
		body.Should().Contain("## Impact").And.Contain("## Action");
	}

	[Test]
	public void RenderMissingImpactAction_WithEntryFile_AsksForYamlFields()
	{
		var body = ChangelogCommentRenderer.RenderMissingImpactAction("action", 42, "docs/changelog/42.yaml");

		body.Should().Contain("docs/changelog/42.yaml");
		body.Should().Contain("action: ");
		body.Should().NotContain("## Action");
	}

	[Test]
	public void RenderLabelsNeeded_AbsoluteConfigPath_LinksToTheDefaultRepoPath()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(
			"| Label | Type |",
			null,
			null,
			"/home/runner/work/repo/repo/docs/changelog.yml",
			owner: "elastic",
			repo: "repo"
		);

		body.Should().Contain("https://github.com/elastic/repo/blob/main/docs/changelog.yml");
		body.Should().NotContain("/home/runner");
	}

	[Test]
	public void RenderReleaseNoteOutcome_Included_ListsTypeProductsAndAreas()
	{
		var body = ChangelogCommentRenderer.RenderReleaseNoteOutcome(new ReleaseNoteOutcome
		{
			Included = true,
			Type = "feature",
			Products = "kibana",
			Areas = "Dashboards"
		});

		body.Should().StartWith(ChangelogCommentRenderer.Title);
		body
			.Should()
			.Contain("will be part of the release notes")
			.And
			.Contain("`feature`")
			.And
			.Contain("`kibana`")
			.And
			.Contain("`Dashboards`");
	}

	[Test]
	public void RenderReleaseNoteOutcome_AreaWithBackticks_CannotBreakOutOfInlineCode()
	{
		var body = ChangelogCommentRenderer.RenderReleaseNoteOutcome(new ReleaseNoteOutcome { Included = true, Areas = "a`b" });

		body.Should().Contain("``a`b``");
	}

	[Test]
	public void RenderReleaseNoteOutcome_Excluded_StatesTheReason()
	{
		var body = ChangelogCommentRenderer.RenderReleaseNoteOutcome(new ReleaseNoteOutcome
		{
			Included = false,
			Reason = "it has the label skip"
		});

		body.Should().Contain("will not be part of the release notes** because it has the label skip");
	}

	[Test]
	public void RenderReleaseNoteOutcome_WithImpactAndAction_AppendsCapturedBlock()
	{
		var body = ChangelogCommentRenderer.RenderReleaseNoteOutcome(
			new ReleaseNoteOutcome { Included = true, Type = "breaking-change" },
			"Breaks.",
			"Fix."
		);

		body.Should().Contain("Breaks.").And.Contain("Fix.");
	}

	[Test]
	public void RenderLabelsNeeded_AreaMissing_ContainsAreaHeadlineAndTable()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(null, null, null, null, areaLabelTable: "| `:Search` | Search |");

		body.Should().Contain("Area label needed").And.Contain("add an area label");
		body.Should().Contain("**area** labels").And.Contain("`:Search`");
		body.Should().NotContain("Add a type label that matches");
	}

	[Test]
	public void RenderLabelsNeeded_ProductAndAreaMissing_ListsBothPivots()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(
			null,
			"| `@Product:ECH` | cloud |",
			null,
			null,
			areaLabelTable: "| `:Search` | Search |"
		);

		body.Should().Contain("Changelog labels needed").And.Contain("add product and area labels");
		body.Should().Contain("**product** labels").And.Contain("**area** labels");
	}

	[Test]
	public void RenderLabelsNeeded_ProductAndAreaMissing_CollapsesEachTable()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(
			null,
			"| `@Product:ECH` | cloud |",
			null,
			null,
			areaLabelTable: "| `:Search` | Search |"
		);

		body.Should().Contain("<details><summary>Show the product labels</summary>\n\n| `@Product:ECH` | cloud |\n\n</details>");
		body.Should().Contain("<details><summary>Show the area labels</summary>\n\n| `:Search` | Search |\n\n</details>");
	}

	[Test]
	public void RenderLabelsNeeded_TypeMissing_KeepsTypeLabelsVisible() =>
		ChangelogCommentRenderer
			.RenderLabelsNeeded("type:bug,type:feature", null, null, null)
			.Should()
			.Contain("`type:bug`")
			.And
			.NotContain("<details>");

	[Test]
	public void RenderLabelsNeeded_TypeProductAndAreaMissing_ListsAllThreePivots()
	{
		var body = ChangelogCommentRenderer.RenderLabelsNeeded(
			"type:bug,type:feature",
			"| `@Product:ECH` | cloud |",
			null,
			null,
			areaLabelTable: "| `:Search` | Search |"
		);

		body.Should().Contain("add type, product and area labels");
		body.Should().Contain("type labels").And.Contain("**product** labels").And.Contain("**area** labels");
	}

	[Test]
	public void RenderLabelsNeeded_TypeMissing_HeadlineIsUnchangedByAreaSupport() =>
		ChangelogCommentRenderer
			.RenderLabelsNeeded("type:bug", null, null, null)
			.Should()
			.Contain("🏷️ **Changelog label needed** — add a type label so we can determine this PR's release-notes status.");

	[Test]
	public void RenderNotesAndAmends_ListsWhereEachNoteLandsAndWhatEachAmendDoes()
	{
		List<NoteSummary> notes =
		[
			new()
			{
				File = "docs/changelog/note-known-issue-aggregations.yml",
				Releases =
				[
					new() { Product = "elasticsearch", Version = "9.3.0", State = NoteReleaseState.Released },
					new() { Product = "elasticsearch", Version = "9.4.0", State = NoteReleaseState.Unreleased },
					new() { Product = "kibana", Version = "9.3.0", State = NoteReleaseState.Unknown }
				]
			}
		];
		List<AmendSummary> amends =
		[
			new() { File = "docs/releases/9.3.0.amend-1.yaml", Parent = "9.3.0.yaml", Added = 1, Removed = 2, IntroReplaced = true }
		];

		var body = ChangelogCommentRenderer.RenderValidPr(
			notes,
			amends,
			[],
			new ChangelogCommentRenderer.BlobLinkBase("elastic", "test-repo", "main")
		);

		body.Should().MatchInlineSnapshot(
			"""
			### 📋 Changelog

			✅ **Changelog notes and amends are valid**

			**Notes**
			- [`docs/changelog/note-known-issue-aggregations.yml`](https://github.com/elastic/test-repo/blob/main/docs/changelog/note-known-issue-aggregations.yml): `elasticsearch 9.3.0` is released: this note is added to its published release notes when the PR merges, unless those were written by hand. `elasticsearch 9.4.0` isn't released yet. The note will be included in its release notes. I couldn't check whether `kibana 9.3.0` is released. This doesn't block the PR.

			**Amends**
			- [`docs/releases/9.3.0.amend-1.yaml`](https://github.com/elastic/test-repo/blob/main/docs/releases/9.3.0.amend-1.yaml): Changes the `9.3.0` release notes: adds 1 entry, removes 2 entries, replaces the intro. Published when the PR merges.
			"""
		);
	}

	[Test]
	public void RenderNotesAndAmends_AmendWithoutChanges_SaysSo()
	{
		List<AmendSummary> amends =
		[
			new() { File = "docs/releases/9.3.0.amend-1.yaml", Parent = "9.3.0.yaml", Added = 0, Removed = 0, IntroReplaced = false }
		];

		var body = ChangelogCommentRenderer.RenderValidPr([], amends, [], null);

		body.Should().Contain("Doesn't change the `9.3.0` release notes.");
	}

	[Test]
	public void RenderValidPr_AmendWhoseExclusionsMatchNothing_SaysHowManyEntriesItRemoves()
	{
		List<AmendSummary> amends =
		[
			new()
			{
				File = "docs/releases/9.3.0.amend-1.yaml",
				Parent = "9.3.0.yaml",
				Added = 0,
				Removed = 1,
				Unmatched = 2,
				IntroReplaced = false
			}
		];

		var body = ChangelogCommentRenderer.RenderValidPr([], amends, [], null);

		body.Should().Contain("removes 1 entry (2 removals don't match the release notes)");
	}

	[Test]
	public void RenderValidPr_AmendWhoseExclusionsWereNotChecked_SaysWhatItRequests()
	{
		List<AmendSummary> amends =
		[
			new()
			{
				File = "docs/releases/9.3.0.amend-1.yaml",
				Parent = "9.3.0.yaml",
				Added = 0,
				Removed = 2,
				RemovalsUnchecked = true,
				IntroReplaced = false
			}
		];

		var body = ChangelogCommentRenderer.RenderValidPr([], amends, [], null);

		body
			.Should()
			.Contain("asks to remove 2 entries (couldn't check them against the published release notes)")
			.And
			.NotContain("removes 2");
	}

	[Test]
	public void RenderValidPr_AmendThatRemovesNothing_SaysSo()
	{
		List<AmendSummary> amends =
		[
			new()
			{
				File = "docs/releases/9.3.0.amend-1.yaml",
				Parent = "9.3.0.yaml",
				Added = 0,
				Removed = 0,
				Unmatched = 1,
				IntroReplaced = false
			}
		];

		var body = ChangelogCommentRenderer.RenderValidPr([], amends, [], null);

		body.Should().Contain("removes nothing (1 removal doesn't match the release notes)");
	}

	[Test]
	public void RenderValidPr_BranchNameWithSpecialCharacters_IsEscapedInTheLink()
	{
		List<NoteSummary> notes = [new() { File = "docs/changelog/note-a.yml", Releases = [] }];

		var body = ChangelogCommentRenderer.RenderValidPr(
			notes,
			[],
			[],
			new ChangelogCommentRenderer.BlobLinkBase("elastic", "repo", "release#candidate/1 2")
		);

		body.Should().Contain("https://github.com/elastic/repo/blob/release%23candidate/1%202/docs/changelog/note-a.yml");
	}
}
