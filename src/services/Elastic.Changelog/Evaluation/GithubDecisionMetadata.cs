// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json.Serialization;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// GitHub-steering data transferred between CI jobs: every field drives a GitHub Actions decision —
/// <c>CanCommit</c> → should-commit, <c>HeadRepo</c>/<c>HeadRef</c>/<c>HeadSha</c> → the checkout,
/// <c>ChangelogDir</c>/<c>ChangelogFilename</c> → the write target, and <c>LabelTable</c>/
/// <c>ProductLabelTable</c>/<c>SkipLabels</c>/<c>Status</c> → the PR comment bodies.
/// This is an ephemeral upload that exists only for the duration of one check run.
/// </summary>
public record GithubDecisionMetadata
{
	public required int PrNumber { get; init; }
	public required string HeadRef { get; init; }
	public required string HeadSha { get; init; }
	public required string Status { get; init; }
	public required bool IsFork { get; init; }
	public required bool CanCommit { get; init; }
	public required bool MaintainerCanModify { get; init; }
	public string? HeadRepo { get; init; }
	public string? LabelTable { get; init; }
	public string? ProductLabelTable { get; init; }
	public string? AreaLabelTable { get; init; }
	public string? SkipLabels { get; init; }
	/// <summary>Comma-separated list of type labels that all matched when only one is allowed.</summary>
	public string? AmbiguousTypeLabels { get; init; }
	public string? ConfigFile { get; init; }
	/// <summary>Default branch for building config file links (e.g. "main"). Defaults to "main" when null.</summary>
	public string? DefaultBranch { get; init; }
	public string? ChangelogDir { get; init; }
	public string? ChangelogFilename { get; init; }
	public CreateRules? CreateRules { get; init; }
	/// <summary>Which validation gate wrote this record. Null for artifacts written before this field was added.</summary>
	public ValidationGate? Gate { get; init; }
	/// <summary>Outcome of the changelog commit step, written by <c>changelog ci changelog-file record</c> after apply.</summary>
	public CommitOutcome? CommitOutcome { get; init; }
	/// <summary>Repo-relative path to the committed changelog file, when <see cref="CommitOutcome"/> is <c>Committed</c>.</summary>
	public string? CommittedFile { get; init; }
	/// <summary>Findings from the entry-file validation gate. Non-null and non-empty when <see cref="Gate"/> is <see cref="ValidationGate.Entries"/> and validation failed.</summary>
	public List<EntryFinding>? EntryFindings { get; init; }
	/// <summary>Comma-separated product IDs resolved for this PR (from labels or products.yml repo lookup). Used to pre-populate the missing-entry comment snippet.</summary>
	public string? ResolvedProducts { get; init; }
	/// <summary>Comma-separated sections (<c>impact</c>, <c>action</c>) missing from a breaking-change PR description when the <c>missing-impact-action</c> gate failed.</summary>
	public string? MissingSections { get; init; }
	/// <summary>Comma-separated sections (<c>impact</c>, <c>action</c>) found in the PR description when a human-authored entry file already provides them.</summary>
	public string? ConflictingSections { get; init; }
	/// <summary>Resolved changelog type (for example <c>breaking-change</c>), written by <c>changelog validate</c> on success.</summary>
	public string? ResolvedType { get; init; }
	/// <summary>Impact section captured from the PR description, written by <c>changelog validate</c> for breaking changes so the comment can echo it without a staged entry file.</summary>
	public string? Impact { get; init; }
	/// <summary>Action section captured from the PR description. See <see cref="Impact"/>.</summary>
	public string? Action { get; init; }
	/// <summary>Opt-in: post an "included in / excluded from the release notes" comment on success instead of deleting the sticky comment.</summary>
	public bool CommentOnSuccess { get; init; }
	/// <summary>Whether the PR ends up in the release notes. Carried forward across later writes so the comment job sees the first gate's verdict.</summary>
	public ReleaseNoteOutcome? Outcome { get; init; }
	/// <summary>The <c>note-*</c> files the PR adds or changes and where each one lands. Carried forward across later writes.</summary>
	public List<NoteSummary>? Notes { get; init; }
	/// <summary>The numbered amend files the PR adds or changes and what each one does to its parent bundle. Carried forward across later writes.</summary>
	public List<AmendSummary>? Amends { get; init; }
}

/// <summary>Whether a release that a note names has been published.</summary>
public enum NoteReleaseState
{
	/// <summary>The release is published: after upload the scrubber attaches the note to it.</summary>
	Released,
	/// <summary>No bundle exists yet: the note is included when the release is bundled.</summary>
	Unreleased,
	/// <summary>The bundle registry could not be read.</summary>
	Unknown
}

/// <summary>One product and version of a note, with the state of that release.</summary>
public record NoteRelease
{
	public required string Product { get; init; }
	public required string Version { get; init; }
	public required NoteReleaseState State { get; init; }
}

/// <summary>A note file in the PR and the releases it applies to.</summary>
public record NoteSummary
{
	public required string File { get; init; }
	public required List<NoteRelease> Releases { get; init; }
}

/// <summary>An amend file in the PR and its effect on the parent bundle.</summary>
public record AmendSummary
{
	public required string File { get; init; }
	/// <summary>File name of the parent bundle, for example <c>9.3.0.yaml</c>.</summary>
	public required string Parent { get; init; }
	/// <summary>The release version the amend is about, for example <c>9.3.0</c>. Absent in older metadata, where the parent name stands in.</summary>
	public string? Version { get; init; }
	public required int Added { get; init; }
	/// <summary>
	/// Exclusions that name an entry in the bundle. When <see cref="RemovalsUnchecked"/> is set the published bundle could not be read,
	/// and this is the number of exclusions the amend requests.
	/// </summary>
	public required int Removed { get; init; }
	/// <summary>Exclusions that name no entry in the bundle (a typo or a stale checksum), so they remove nothing.</summary>
	public int Unmatched { get; init; }
	/// <summary>The exclusions were not compared with the published bundle.</summary>
	public bool RemovalsUnchecked { get; init; }
	/// <summary>The amend sets <c>description</c>, which replaces (or, when empty, clears) the bundle intro.</summary>
	public required bool IntroReplaced { get; init; }
}

/// <summary>What will happen to a PR at bundling time, as far as the PR-time gates can tell.</summary>
public record ReleaseNoteOutcome
{
	public required bool Included { get; init; }
	public string? Type { get; init; }
	/// <summary>Comma-separated product specs.</summary>
	public string? Products { get; init; }
	/// <summary>Comma-separated areas.</summary>
	public string? Areas { get; init; }
	/// <summary>Why the PR is excluded. Only set when <see cref="Included"/> is <c>false</c>.</summary>
	public string? Reason { get; init; }
}

/// <summary>A single finding from the changelog entry file validation gate.</summary>
public record EntryFinding
{
	public required string File { get; init; }
	public required string Severity { get; init; }
	public required string Message { get; init; }
}

/// <summary>
/// Which validation gate wrote the metadata, used by the comment renderer to select the
/// stage-appropriate body.
/// <list type="bullet">
///   <item><see cref="Labels"/> — written by <c>changelog validate</c> (Step 1: label gate).</item>
///   <item><see cref="File"/> — written by <c>changelog validate</c> (Step 2: changelog file gate).</item>
///   <item><see cref="Entries"/> — written by <c>validate-entries</c> (Step 2: entry-file content gate).</item>
/// </list>
/// Nullable on the record so artifacts without this field still deserialize.
/// </summary>
public enum ValidationGate
{
	/// <summary>Written by <c>changelog validate</c>. Only label presence is checked.</summary>
	Labels,
	/// <summary>Written by <c>changelog validate</c>. The changelog file presence is evaluated.</summary>
	File,
	/// <summary>Written by <c>validate-entries</c>. The content of changelog entry files is validated.</summary>
	Entries,
	/// <summary>Written by <c>validate-entries</c> pre-flight. The repository is not registered in <c>products.yml</c>.</summary>
	Onboarding,
}

/// <summary>Outcome of the apply job's changelog commit step.</summary>
public enum CommitOutcome
{
	/// <summary>The commit step has not run or was not recorded.</summary>
	None,
	/// <summary>The changelog file was committed and pushed to the PR branch.</summary>
	Committed,
	/// <summary>The commit step ran but failed.</summary>
	Failed,
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(GithubDecisionMetadata))]
[JsonSerializable(typeof(ValidationGate))]
[JsonSerializable(typeof(CommitOutcome))]
[JsonSerializable(typeof(CreateRules))]
[JsonSerializable(typeof(FieldMode))]
[JsonSerializable(typeof(MatchMode))]
[JsonSerializable(typeof(ReleaseNoteOutcome))]
[JsonSerializable(typeof(EntryFinding))]
[JsonSerializable(typeof(List<EntryFinding>))]
[JsonSerializable(typeof(NoteSummary))]
[JsonSerializable(typeof(List<NoteSummary>))]
[JsonSerializable(typeof(NoteRelease))]
[JsonSerializable(typeof(NoteReleaseState))]
[JsonSerializable(typeof(AmendSummary))]
[JsonSerializable(typeof(List<AmendSummary>))]
public sealed partial class GithubDecisionMetadataJsonContext : JsonSerializerContext;
