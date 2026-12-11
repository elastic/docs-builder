// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Changelog.Bundling;

/// <summary>
/// Shared identity for matching a changelog entry to a pull request: leading numeric filename
/// segments or normalized YAML <c>prs:</c> references.
/// </summary>
internal static class ChangelogPrIdentity
{
	/// <summary>
	/// Extracts the PR number from a value already normalized by
	/// <see cref="Elastic.Documentation.ReleaseNotes.PullRequestReference.ComparisonKey"/> (<c>owner/repo#n</c>).
	/// </summary>
	public static bool TryParseNumberFromNormalized(string normalized, out int number)
	{
		number = 0;
		var hash = normalized.LastIndexOf('#');
		if (hash < 0 || hash == normalized.Length - 1)
			return false;
		return int.TryParse(normalized[(hash + 1)..], out number);
	}
}
