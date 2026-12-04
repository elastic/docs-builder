// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Versions;

namespace Elastic.Documentation.Isolated;

/// <summary>
/// Breaking changes in one unreleased version of the preview. Preview bundles are already the changes since the last
/// shipped release, so this is the list reviewers use to find new breaking changes (elastic/docs-eng-team#1162).
/// </summary>
public sealed record BreakingChangeNotice(string ProductId, string Version, int Count);

/// <summary>Counts the breaking changes a version page will show.</summary>
public static class BreakingChangeNotices
{
	/// <summary>
	/// One notice per version that has a visible breaking change, newest first. An entry whose feature id is hidden by
	/// the bundle is left out, because the breaking-changes page hides it too.
	/// </summary>
	public static IReadOnlyList<BreakingChangeNotice> Count(string productId, IReadOnlyList<LoadedBundle> bundles)
	{
		var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var bundle in bundles)
		{
			var visible = VisibleBreakingChanges(bundle);
			if (visible == 0)
				continue;

			// The same trim the site uses for the version page, so the notice links to that page.
			var version = bundle.Version.TrimStart('v');
			totals[version] = totals.GetValueOrDefault(version) + visible;
		}

		return [
			.. totals.OrderByDescending(pair => VersionOrDate.Parse(pair.Key)).Select(
				pair => new BreakingChangeNotice(productId, pair.Key, pair.Value)
			)
		];
	}

	private static int VisibleBreakingChanges(LoadedBundle bundle)
	{
		var hidden = new HashSet<string>(bundle.HideFeatures, StringComparer.OrdinalIgnoreCase);
		return bundle.Entries.Count(
			entry => entry.Type == ChangelogEntryType.BreakingChange &&
				(string.IsNullOrWhiteSpace(entry.FeatureId) || !hidden.Contains(entry.FeatureId))
		);
	}
}
