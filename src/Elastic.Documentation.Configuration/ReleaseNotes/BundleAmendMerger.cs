// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>An amend file's name and content, in the order it is applied.</summary>
public sealed record AmendToApply(string Name, Bundle Data);

/// <summary>
/// Merges parent bundle entries with amend files (exclusions first, then additions per amend).
/// </summary>
public static class BundleAmendMerger
{
	/// <summary>Whether a path is an amend sidecar (<c>{name}.amend-{N}.yaml</c> or <c>.amend-notes</c>).</summary>
	public static bool IsAmendFile(string filePath) => BundleFileName.Parse(filePath) is AmendedBundleFile;

	/// <summary>Whether a path is the scrubber-owned <c>.amend-notes</c> sidecar.</summary>
	public static bool IsNotesAmendFile(string filePath) => BundleFileName.Parse(filePath) is AmendNotesFile;

	/// <summary>Numeric suffix from an amend file path; <c>0</c> when not a numbered amend file.</summary>
	public static int GetAmendFileNumber(string filePath) => BundleFileName.Parse(filePath) is NumberedAmendFile n ? n.Number : 0;

	/// <summary>
	/// Sort key for applying amend sidecars: numbered files in numeric order, then
	/// <c>.amend-notes</c> (<see cref="GetAmendFileNumber"/> is <c>0</c> for notes).
	/// Do not use this value to pick the next numbered sidecar; use
	/// <see cref="GetAmendFileNumber"/> for that.
	/// </summary>
	public static int GetAmendMergeOrder(string filePath)
	{
		var number = GetAmendFileNumber(filePath);
		return number == 0 ? int.MaxValue : number;
	}

	/// <summary>
	/// Parent bundle path for an amend sidecar, keeping the amend's extension
	/// (<c>repo-9.3.0.amend-1.yaml</c> → <c>repo-9.3.0.yaml</c>); null when
	/// <paramref name="filePath"/> is not an amend file. Works on bare file names and full paths alike.
	/// </summary>
	public static string? GetParentBundlePath(string filePath) => BundleFileName.Parse(filePath).ParentPath;

	/// <summary>
	/// Applies numbered-amend description patches to the parent intro.
	/// An omitted <see cref="Bundle.Description"/> inherits; a non-null value (including empty) replaces.
	/// Empty string clears the effective intro. Callers must pass only numbered amends — not <c>.amend-notes</c>.
	/// </summary>
	public static string? MergeDescription(string? parentDescription, IReadOnlyList<Bundle> numberedAmendsInOrder)
	{
		var current = parentDescription;
		foreach (var amend in numberedAmendsInOrder)
		{
			if (amend.Description is null)
				continue;
			current = amend.Description.Length == 0 ? null : amend.Description;
		}
		return current;
	}

	/// <summary>
	/// Applies amend bundles in order to parent entries and returns the effective entry list.
	/// </summary>
	public static List<BundledEntry> MergeEntries(IReadOnlyList<BundledEntry> parentEntries, IReadOnlyList<Bundle> amendBundlesInOrder)
	{
		var current = parentEntries.ToList();
		foreach (var amend in amendBundlesInOrder)
			current = ApplySingleAmend(current, amend);
		return current;
	}

	/// <summary>
	/// <see cref="MergeEntries"/> with a warning for each thing an amend asks for that does nothing or shows twice: an exclusion that matches no entry at its turn,
	/// an exclusion whose checksum differs from the entry of that name, and an added entry the bundle already lists. The merged entries are the same.
	/// </summary>
	public static Loaded<List<BundledEntry>> MergeEntriesChecked(
		string parentName,
		IReadOnlyList<BundledEntry> parentEntries,
		IReadOnlyList<AmendToApply> amendsInOrder
	)
	{
		var findings = new List<Diagnostic>();
		var current = parentEntries.ToList();
		foreach (var amend in amendsInOrder)
		{
			findings.AddRange(ExclusionFindings(parentName, current, amend));
			current = ApplySingleAmend(current, amend.Data);
			findings.AddRange(DuplicateAdditionFindings(parentName, current, amend));
		}
		return new Loaded<List<BundledEntry>>(current, findings);
	}

	/// <summary>
	/// Warnings for amends of one bundle whose order the file names do not settle: two with the same number (<c>.amend-1</c> and <c>.amend-01</c>), and a
	/// number that is zero or too large, which sorts with the notes sidecar. <paramref name="amendFileNames"/> are the names in the order they are applied.
	/// </summary>
	public static IEnumerable<string> OrderFindings(IEnumerable<string> amendFileNames)
	{
		var numbered = amendFileNames.Select(BundleFileName.Parse).OfType<NumberedAmendFile>().ToList();
		foreach (var unusable in numbered.Where(a => a.Number == 0))
		{
			yield return $"Amend '{unusable.Path}' has no usable number, so it is applied after the numbered amends. Name it '.amend-N' with N from 1 up to {int.MaxValue}.";
		}

		foreach (var same in numbered.Where(a => a.Number > 0).GroupBy(a => a.Number).Where(g => g.Count() > 1))
		{
			yield return $"Amends {string.Join(" and ", same.Select(a => $"'{a.Path}'"))} have the same number, so they are applied in name order. Give each its own number to make the order explicit.";
		}
	}

	private static IEnumerable<Diagnostic> ExclusionFindings(string parentName, List<BundledEntry> current, AmendToApply amend)
	{
		foreach (var exclusion in amend.Data.ExcludeEntries)
		{
			if (current.Any(e => EntryMatchesExclusion(e, exclusion)))
				continue;

			var name = NormalizeFileName(exclusion.File?.Name);
			if (name is null)
				continue;

			var sameName = current.Any(e => string.Equals(NormalizeFileName(e.File?.Name), name, StringComparison.OrdinalIgnoreCase));
			var reason = sameName
				? $"'{parentName}' has an entry with that name but another checksum, so it stays"
				: $"'{parentName}' has no such entry at that point (an earlier amend may have removed it)";
			yield return AmendWarning(
				amend.Name,
				$"Amend '{amend.Name}' removes '{name}', but {reason}. Check the file name and checksum in exclude-entries, or delete the line."
			);
		}
	}

	private static IEnumerable<Diagnostic> DuplicateAdditionFindings(string parentName, List<BundledEntry> merged, AmendToApply amend)
	{
		foreach (var added in amend.Data.Entries.DistinctBy(e => NormalizeFileName(e.File?.Name), StringComparer.OrdinalIgnoreCase))
		{
			var name = NormalizeFileName(added.File?.Name);
			if (
				name is null
				|| merged.Count(e => string.Equals(NormalizeFileName(e.File?.Name), name, StringComparison.OrdinalIgnoreCase)) < 2
			)
				continue;

			yield return AmendWarning(
				amend.Name,
				$"Amend '{amend.Name}' adds '{name}', which '{parentName}' already lists, so it appears twice. Delete it from the amend, or remove the first one with exclude-entries."
			);
		}
	}

	private static Diagnostic AmendWarning(string file, string message) =>
		new() { Severity = Severity.Warning, File = file, Message = message };

	/// <summary>
	/// Collects all exclusion keys already applied by prior amend files.
	/// </summary>
	public static HashSet<string> CollectAppliedExclusionKeys(IReadOnlyList<Bundle> amendBundlesInOrder)
	{
		var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var amend in amendBundlesInOrder)
		{
			foreach (var exclusion in amend.ExcludeEntries)
				_ = keys.Add(BuildExclusionKey(exclusion));
		}
		return keys;
	}

	/// <summary>Whether a bundled entry matches an exclusion record.</summary>
	public static bool EntryMatchesExclusion(BundledEntry entry, BundledEntry exclusion)
	{
		var entryFileName = NormalizeFileName(entry.File?.Name);
		var exclusionFileName = NormalizeFileName(exclusion.File?.Name);
		if (string.IsNullOrEmpty(entryFileName) || string.IsNullOrEmpty(exclusionFileName))
			return false;

		if (!string.Equals(entryFileName, exclusionFileName, StringComparison.OrdinalIgnoreCase))
			return false;

		if (string.IsNullOrWhiteSpace(exclusion.File?.Checksum))
			return true;

		return string.Equals(entry.File?.Checksum, exclusion.File.Checksum, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>Builds a stable key for an exclusion record (file name + checksum).</summary>
	public static string BuildExclusionKey(BundledEntry exclusion)
	{
		var name = NormalizeFileName(exclusion.File?.Name) ?? string.Empty;
		var checksum = exclusion.File?.Checksum ?? string.Empty;
		return $"{name}|{checksum}";
	}

	private static List<BundledEntry> ApplySingleAmend(IReadOnlyList<BundledEntry> entries, Bundle amend)
	{
		var result = ApplyExclusions(entries, amend.ExcludeEntries);
		if (amend.Entries.Count > 0)
			result.AddRange(amend.Entries);
		return result;
	}

	private static List<BundledEntry> ApplyExclusions(IReadOnlyList<BundledEntry> entries, IReadOnlyList<BundledEntry> exclusions)
	{
		if (exclusions.Count == 0)
			return entries.ToList();

		return entries.Where(entry => !exclusions.Any(exclusion => EntryMatchesExclusion(entry, exclusion))).ToList();
	}

	/// <summary>The file name without its directory, which is how an entry is matched by an exclusion: <c>main/note-a.yml</c> is <c>note-a.yml</c>.</summary>
	public static string? NormalizeFileName(string? fileName)
	{
		if (string.IsNullOrWhiteSpace(fileName))
			return null;

		var normalized = fileName.Replace('\\', '/');
		var lastSlash = normalized.LastIndexOf('/');
		return lastSlash >= 0 ? normalized[(lastSlash + 1)..] : normalized;
	}
}
