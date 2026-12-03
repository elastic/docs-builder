// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Changelog.Evaluation;

/// <summary>Arguments for the <c>changelog validate</c> command.</summary>
public record ValidateEntriesArguments
{
	public required string ConfigFile { get; init; }
	public required string Owner { get; init; }
	public required string Repo { get; init; }
	public required int PrNumber { get; init; }
	/// <summary>The labels of the PR. Null when they were not supplied, so the labels are read from GitHub where a rule needs them.</summary>
	public string[]? PrLabels { get; init; }
	/// <summary>Explicit file list; bypasses API discovery when non-null. Null means discover via GitHub API.</summary>
	public string[]? Files { get; init; }
	/// <summary>When true, also fails if no changelog entry file references this PR (file presence check).</summary>
	public bool RequireChangelogFile { get; init; }

	// PR context — written to decision metadata when running on CI.
	public string HeadRef { get; init; } = "";
	public string HeadSha { get; init; } = "";
	public bool IsFork { get; init; }
	public bool CanCommit { get; init; }
	public bool MaintainerCanModify { get; init; }
	public string? HeadRepo { get; init; }
	/// <summary>Opt-in: record the release-note outcome so the comment job says whether the PR will be part of the release notes.</summary>
	public bool CommentOnSuccess { get; init; }
}
