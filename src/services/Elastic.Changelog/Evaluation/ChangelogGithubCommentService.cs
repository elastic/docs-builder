// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Changelog.GitHub;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;
using SharpYaml;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// Service implementing the hidden <c>changelog ci comment</c> command.
/// Reads the decision metadata and renders + posts the appropriate sticky PR comment.
///
/// Body selection:
/// <list type="table">
///   <item><term><c>CommitOutcome == Committed</c></term><description>Entry-committed body with blob + edit links.</description></item>
///   <item><term><c>CommitOutcome == Failed</c></term><description>Comment-only body, commit-failed variant.</description></item>
///   <item><term>Status success and <c>!CanCommit</c></term><description>Comment-only body (fork / comment-only strategy).</description></item>
///   <item><term>Status no-label</term><description>Labels-needed body with label tables.</description></item>
///   <item><term>Status skipped</term><description>Skipped body (hidden as 'resolved') to clear stale failure comment.</description></item>
///   <item><term>Status missing-impact-action</term><description>Missing-sections body with a copy-pasteable Impact/Action template.</description></item>
///   <item><term>Status success, breaking-change entry</term><description>Keeps the sticky comment and echoes the captured Impact and Action in a collapsible block.</description></item>
///   <item><term>Status success, no staged file</term><description>Deletes the sticky comment — no need to litter once labels are validated.</description></item>
/// </list>
/// </summary>
public class ChangelogGithubCommentService(
	ILoggerFactory logFactory,
	IGitHubCommentService commentService,
	IRunnerTempFileSystem fileSystem
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogGithubCommentService>();
	private readonly GithubDecisionMetadataWriter _reader = new(logFactory, fileSystem);

	/// <summary>
	/// Reads metadata, selects the appropriate body, and upserts the sticky comment.
	/// A comment failure logs a warning but returns <c>true</c> so the exit code reflects the
	/// verdict, not a transient API error.
	/// </summary>
	public async Task<bool> PostComment(
		IDiagnosticsCollector collector,
		GithubCommentArguments input,
		Cancel ctx
	) => await _reader.ReadAsync(input.MetadataPath, ctx) switch
	{
		Loaded<GithubDecisionMetadata> loaded => await PostComment(loaded.Value, input, ctx),
		Unreadable<GithubDecisionMetadata> unreadable => ReportUnreadable(collector, input.MetadataPath, unreadable),
		Missing => SkipMissing(input.MetadataPath)
	};

	private bool ReportUnreadable(IDiagnosticsCollector collector, string path, Unreadable<GithubDecisionMetadata> unreadable)
	{
		collector.EmitError(
			path,
			$"The decision metadata could not be read ({string.Join(" ", unreadable.Findings.Select(f => f.Message))}), so no comment was posted or cleared. Re-run the checks from the start."
		);
		return false;
	}

	private bool SkipMissing(string path)
	{
		_logger.LogWarning("Decision metadata not found at {Path} — skipping comment", path);
		return true;
	}

	private async Task<bool> PostComment(GithubDecisionMetadata metadata, GithubCommentArguments input, Cancel ctx)
	{
		// Resolve owner/repo from the GITHUB_REPOSITORY env var injected by the command layer.
		var owner = input.Owner;
		var repo = input.Repo;

		var body = SelectBody(metadata, input.MetadataDir, owner, repo);
		if (body is null)
		{
			if (IsSuccess(metadata.Status) || IsSkipped(metadata.Status) || IsManuallyEdited(metadata.Status))
			{
				_logger.LogInformation(
					"PR #{PrNumber} is {Status} — deleting stale failure comment if present",
					metadata.PrNumber,
					metadata.Status
				);
				_ = await commentService.DeleteStickyCommentAsync(owner, repo, metadata.PrNumber, ctx);
			}
			else
				_logger.LogInformation("No comment body selected for PR #{PrNumber} — nothing to post", metadata.PrNumber);
			return true;
		}

		var nodeId = await commentService.UpsertStickyCommentAsync(owner, repo, metadata.PrNumber, body, ctx);
		if (nodeId is null)
			_logger.LogWarning("Comment post did not succeed for PR #{PrNumber} — continuing", metadata.PrNumber);

		return true;
	}

	private string? SelectBody(GithubDecisionMetadata metadata, string metadataDir, string owner, string repo)
	{
		var body = SelectBaseBody(metadata, metadataDir, owner, repo);

		// A passing PR that adds notes or amends, or whose entry files only have warnings, says what the check found. It is one comment:
		// with the opt-in outcome comment on, the sections go below the release-note outcome.
		var notes = metadata.Notes ?? [];
		var amends = metadata.Amends ?? [];
		var warnings = IsSuccess(metadata.Status) && metadata.Gate == ValidationGate.Entries
			? (metadata.EntryFindings ?? []).Where(f => f.Severity == "Warning").ToList()
			: [];
		if (body is null && IsSuccess(metadata.Status) && (notes.Count > 0 || amends.Count > 0 || warnings.Count > 0))
		{
			_logger.LogInformation("Rendering the valid-with-details body for PR #{PrNumber}", metadata.PrNumber);
			var links = LinkBase(metadata, owner, repo);
			body = metadata.CommentOnSuccess && metadata.Outcome is { } outcomeBeforeSections
				? ChangelogCommentRenderer.AppendValidSections(
					RenderOutcomeBody(metadata, outcomeBeforeSections, metadataDir),
					notes,
					amends,
					warnings,
					links
				)
				: ChangelogCommentRenderer.RenderValidPr(notes, amends, warnings, links);
		}

		// Opt-in: a passing check (or a skipped PR) says whether the PR will be part of the release notes, one comment in place of the other bodies below.
		if (
			body is null
			&& metadata.CommentOnSuccess
			&& metadata.Outcome is { } outcome
			&& (IsSuccess(metadata.Status) || IsSkipped(metadata.Status))
		)
			return RenderOutcomeBody(metadata, outcome, metadataDir);

		// Breaking changes keep their comment on success and echo what was scraped from the PR description, so there are no surprises at bundling time.
		var generated = metadata.Gate is not ValidationGate.Entries && (IsSuccess(metadata.Status) || metadata.CommitOutcome is not null);
		if (!generated)
			return body;

		// The staged entry is what bundling will use, so it wins when it is available (changelog add runs).
		return TryReadStagedEntry(metadataDir) switch
		{
			Loaded<ChangelogEntry> loaded => StagedEntryBody(metadata, body, loaded.Value),
			Missing => ScrapedSectionsBody(metadata, body),
			// The read logged why. Nothing usable is staged, so the scraped sections stand in, as when nothing is staged.
			Unreadable<ChangelogEntry> => ScrapedSectionsBody(metadata, body)
		};
	}

	private string? StagedEntryBody(GithubDecisionMetadata metadata, string? body, ChangelogEntry entry)
	{
		if (entry is not { Type: ChangelogEntryType.BreakingChange } || (entry.Impact is null && entry.Action is null))
			return body;

		_logger.LogInformation("Echoing staged Impact/Action for breaking change in PR #{PrNumber}", metadata.PrNumber);
		return body is null
			? ChangelogCommentRenderer.RenderBreakingChangeResolved(entry.Impact, entry.Action, entryGenerated: true)
			: ChangelogCommentRenderer.AppendBreakingChangeCaptured(body, entry.Impact, entry.Action);
	}

	// Nothing is staged (a changelog validate run): fall back to the sections it scraped from the PR description.
	private string? ScrapedSectionsBody(GithubDecisionMetadata metadata, string? body)
	{
		var breakingTypeName = ChangelogEntryType.BreakingChange.ToStringFast(true);
		if (
			!string.Equals(metadata.ResolvedType, breakingTypeName, StringComparison.OrdinalIgnoreCase)
			|| (metadata.Impact is null && metadata.Action is null)
		)
			return body;

		_logger.LogInformation("Echoing scraped Impact/Action for breaking change in PR #{PrNumber}", metadata.PrNumber);
		// After a commit attempt the body already carries the commit result, so append. Otherwise the generic comment-only body
		// would only warn that the entry could not be read, so replace it.
		return body is null || metadata.CommitOutcome is null
			? ChangelogCommentRenderer.RenderBreakingChangeResolved(metadata.Impact, metadata.Action, entryGenerated: false)
			: ChangelogCommentRenderer.AppendBreakingChangeCaptured(body, metadata.Impact, metadata.Action);
	}

	private string RenderOutcomeBody(GithubDecisionMetadata metadata, ReleaseNoteOutcome outcome, string metadataDir)
	{
		var staged = TryReadStagedEntry(metadataDir);
		var (impact, action) = staged switch
		{
			Loaded<ChangelogEntry> loaded when loaded.Value.Type is ChangelogEntryType.BreakingChange =>
				(loaded.Value.Impact, loaded.Value.Action),
			Loaded<ChangelogEntry> => ScrapedBreakingSections(metadata),
			Missing => ScrapedBreakingSections(metadata),
			// The read logged why; the scraped sections stand in.
			Unreadable<ChangelogEntry> => ScrapedBreakingSections(metadata)
		};
		return ChangelogCommentRenderer.RenderReleaseNoteOutcome(outcome, impact, action);
	}

	private static (string? Impact, string? Action) ScrapedBreakingSections(GithubDecisionMetadata metadata) =>
		string.Equals(metadata.ResolvedType, ChangelogEntryType.BreakingChange.ToStringFast(true), StringComparison.OrdinalIgnoreCase)
			? (metadata.Impact, metadata.Action)
			: (null, null);

	/// <summary><see cref="Missing"/> when no entry is staged (or the staged file could not be read, which <c>ReadStagedYaml</c> logs), <see cref="Unreadable{T}"/> when it does not parse.</summary>
	private ReadResult<ChangelogEntry> TryReadStagedEntry(string metadataDir)
	{
		var (yaml, _) = ReadStagedYaml(metadataDir);
		if (string.IsNullOrWhiteSpace(yaml))
			return new Missing();

		try
		{
			return new Loaded<ChangelogEntry>(ReleaseNotesSerialization.DeserializeEntry(yaml), []);
		}
		catch (YamlException ex)
		{
			_logger.LogWarning(ex, "Could not parse staged changelog YAML from {Dir}", metadataDir);
			return new Unreadable<ChangelogEntry>([
				new Diagnostic { Severity = Severity.Warning, File = metadataDir, Message = ex.Message }
			]);
		}
	}

	/// <summary>
	/// The files a PR adds exist in its head until it merges, so links point at the head commit of the head repository, which is a fork
	/// for a fork PR. Without a head ref there is nothing to link to.
	/// </summary>
	private static ChangelogCommentRenderer.BlobLinkBase? LinkBase(GithubDecisionMetadata metadata, string owner, string repo)
	{
		var reference = !string.IsNullOrWhiteSpace(metadata.HeadSha) ? metadata.HeadSha : metadata.HeadRef;
		if (string.IsNullOrWhiteSpace(reference))
			return null;

		var headRepo = metadata.HeadRepo;
		var slash = headRepo?.IndexOf('/') ?? -1;
		return slash > 0 && slash < headRepo!.Length - 1
			? new ChangelogCommentRenderer.BlobLinkBase(headRepo[..slash], headRepo[(slash + 1)..], reference)
			: new ChangelogCommentRenderer.BlobLinkBase(owner, repo, reference);
	}

	private string? SelectBaseBody(GithubDecisionMetadata metadata, string metadataDir, string owner, string repo)
	{
		// Gate failure: breaking-change PR lacks Impact and/or Action sections.
		if (
			metadata.Gate == ValidationGate.File
			&& string.Equals(metadata.Status, "missing-impact-action", StringComparison.OrdinalIgnoreCase)
		)
		{
			_logger.LogInformation("Rendering missing-impact-action body for PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderMissingImpactAction(metadata.MissingSections, metadata.PrNumber, EntryPath(metadata));
		}

		// Gate failure: a human-authored entry file and the PR description both provide Impact/Action.
		if (
			metadata.Gate == ValidationGate.File
			&& string.Equals(metadata.Status, "conflicting-impact-action", StringComparison.OrdinalIgnoreCase)
		)
		{
			_logger.LogInformation("Rendering conflicting-impact-action body for PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderConflictingImpactAction(
				EntryPath(metadata),
				metadata.ConflictingSections,
				metadata.PrNumber
			);
		}

		// Gate failure: the entry file for the PR cannot be read. The findings name the file and how to fix it.
		if (
			metadata.Gate == ValidationGate.File
			&& string.Equals(metadata.Status, "unreadable-entry", StringComparison.OrdinalIgnoreCase)
			&& metadata.EntryFindings is { Count: > 0 }
		)
		{
			_logger.LogInformation("Rendering entries-invalid body for the unreadable entry file of PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderEntriesInvalid(metadata.EntryFindings, LinkBase(metadata, owner, repo));
		}

		// Committed: entry-committed body with blob + edit links.
		if (metadata.CommitOutcome == CommitOutcome.Committed && !string.IsNullOrWhiteSpace(metadata.CommittedFile))
		{
			_logger.LogInformation("Rendering entry-committed body for PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderEntryCommitted(owner, repo, metadata.HeadRef, metadata.CommittedFile);
		}

		// Commit failed: comment-only body, commit-failed variant.
		if (metadata.CommitOutcome == CommitOutcome.Failed)
		{
			_logger.LogInformation("Rendering comment-only/commit-failed body for PR #{PrNumber}", metadata.PrNumber);
			var (yamlContent, yamlFilename) = ReadStagedYaml(metadataDir);
			return ChangelogCommentRenderer.RenderCommentOnly(
				metadata.ChangelogDir,
				yamlContent,
				yamlFilename,
				metadata.IsFork,
				commitFailed: true
			);
		}

		var isSuccess = IsSuccess(metadata.Status);
		var isNoLabel = IsNoLabel(metadata.Status);

		// Success but cannot commit (fork or comment-only strategy): comment-only informational body.
		// The Entries and File gates only validate. They never generate or stage an entry, so there is no entry to describe
		// and CanCommit is irrelevant there.
		if (isSuccess && !metadata.CanCommit && metadata.Gate is not (ValidationGate.Entries or ValidationGate.File))
		{
			_logger.LogInformation("Rendering comment-only/no-commit body for PR #{PrNumber}", metadata.PrNumber);
			var (yamlContent, yamlFilename) = ReadStagedYaml(metadataDir);
			return ChangelogCommentRenderer.RenderCommentOnly(
				metadata.ChangelogDir,
				yamlContent,
				yamlFilename,
				metadata.IsFork,
				commitFailed: false
			);
		}

		// Pre-flight (onboarding gate): repository not registered in products.yml.
		if (metadata.Gate == ValidationGate.Onboarding)
		{
			_logger.LogInformation("Rendering repository-not-onboarded body for PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderRepositoryNotOnboarded(repo);
		}

		// Step 2 (entry gate): changelog entry file content has validation errors. A passing check with warnings is not a failure.
		if (metadata.Gate == ValidationGate.Entries && metadata.EntryFindings is { Count: > 0 } && !IsSuccess(metadata.Status))
		{
			_logger.LogInformation("Rendering entries-invalid body for PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderEntriesInvalid(metadata.EntryFindings, LinkBase(metadata, owner, repo));
		}

		// Step 2 (file gate): changelog file missing (require-changelog-file failure).
		if (metadata.Gate == ValidationGate.File && string.Equals(metadata.Status, "missing-entry", StringComparison.OrdinalIgnoreCase))
		{
			_logger.LogInformation("Rendering missing-entry body for PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderMissingEntry(
				metadata.ChangelogDir,
				metadata.PrNumber,
				metadata.IsFork,
				metadata.CanCommit,
				metadata.ResolvedProducts
			);
		}

		// Step 1 (label gate): labels are missing — tell the author which ones to add.
		// Dispatches on Gate when present; falls back to status for artifacts written before Gate was added.
		// changelog validate (File gate) also reports missing labels, with the same wording.
		if (isNoLabel && metadata.Gate is null or ValidationGate.Labels or ValidationGate.File)
		{
			_logger.LogInformation("Rendering labels-needed body for PR #{PrNumber}", metadata.PrNumber);
			return ChangelogCommentRenderer.RenderLabelsNeeded(
				metadata.LabelTable,
				metadata.ProductLabelTable,
				metadata.SkipLabels,
				metadata.ConfigFile,
				metadata.AmbiguousTypeLabels,
				owner,
				repo,
				metadata.DefaultBranch,
				metadata.AreaLabelTable
			);
		}

		// Success or skipped: signal to delete the sticky comment (no body needed).
		return null;
	}

	/// <summary>
	/// Reads the first <c>.yaml</c> sibling of <c>metadata.json</c> in the artifact directory.
	/// Returns <c>(null, null)</c> when none is found.
	/// </summary>
	private (string? content, string? filename) ReadStagedYaml(string metadataDir)
	{
		try
		{
			var yamlFiles = fileSystem.Directory.GetFiles(metadataDir, "*.yaml");

			if (yamlFiles.Length == 0)
				return (null, null);

			var first = yamlFiles[0];
			var content = fileSystem.File.ReadAllText(first);
			return (content.Trim(), fileSystem.Path.GetFileName(first));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "Could not read staged YAML from {Dir}", metadataDir);
			return (null, null);
		}
	}

	private static bool IsSuccess(string status) =>
		string.Equals(status, "success", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(status, "proceed", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase);

	private static string? EntryPath(GithubDecisionMetadata metadata) =>
		string.IsNullOrWhiteSpace(metadata.ChangelogFilename)
			? null
			: string.IsNullOrWhiteSpace(metadata.ChangelogDir)
				? metadata.ChangelogFilename
				: metadata.ChangelogDir + "/" + metadata.ChangelogFilename;

	private static bool IsNoLabel(string status) => string.Equals(status, "no-label", StringComparison.OrdinalIgnoreCase);
	private static bool IsManuallyEdited(string status) => string.Equals(status, "manually-edited", StringComparison.OrdinalIgnoreCase);

	private static bool IsSkipped(string status) => string.Equals(status, "skipped", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Arguments for the hidden <c>changelog ci comment</c> command.</summary>
public record GithubCommentArguments
{
	public required string MetadataPath { get; init; }
	/// <summary>Directory containing the metadata file (used to locate the staged YAML sibling).</summary>
	public required string MetadataDir { get; init; }
	public required string Owner { get; init; }
	public required string Repo { get; init; }
}
