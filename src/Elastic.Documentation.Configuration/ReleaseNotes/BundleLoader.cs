// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.IO.Abstractions;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Versions;
using SharpYaml;

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>
/// Service for loading, resolving, filtering, and merging changelog bundles.
/// </summary>
public class BundleLoader(IFileSystem fileSystem)
{
	/// <summary>
	/// The findings of a bundle handed to a render (amend files already merged): <see cref="BundleToRender"/>'s rules, at <paramref name="file"/>.
	/// </summary>
	public static IReadOnlyList<Diagnostic> CheckForRender(Bundle bundle, string file) => new BundleToRender(bundle).Check(file).Findings;

	/// <summary>The findings of a changelog file about to be inlined into a bundle: <see cref="EntryToBundle"/>'s rules, at <paramref name="file"/>.</summary>
	public static IReadOnlyList<Diagnostic> CheckForBundling(ChangelogEntry entry, string file) =>
		new EntryToBundle(entry).Check(file).Findings;

	/// <summary>
	/// Loads all changelog bundles from a folder.
	/// </summary>
	/// <param name="bundlesFolderPath">The absolute path to the bundles folder.</param>
	/// <param name="emitWarning">Callback to emit warnings during loading.</param>
	/// <param name="emitFinding">
	/// Callback for what a bundle tolerates and still renders, such as a release date that is not a date. Defaults to <paramref name="emitWarning"/>;
	/// a caller whose <paramref name="emitWarning"/> reports an error passes one that reports a warning.
	/// </param>
	/// <returns>A list of successfully loaded bundles.</returns>
	public IReadOnlyList<LoadedBundle> LoadBundles(string bundlesFolderPath, Action<string> emitWarning, Action<string>? emitFinding = null)
	{
		emitFinding ??= emitWarning;
		var yamlFiles = fileSystem
			.Directory
			.EnumerateFiles(bundlesFolderPath, "*.yaml")
			.Concat(fileSystem.Directory.EnumerateFiles(bundlesFolderPath, "*.yml"))
			.ToList();

		var loadedBundles = new List<LoadedBundle>();

		foreach (var bundleFile in yamlFiles)
		{
			var bundleData = LoadBundle(bundleFile) switch
			{
				Loaded<Bundle> loaded => Accept(loaded, emitFinding),
				// The file is skipped after its parse failure is warned about.
				Unreadable<Bundle> unreadable => WarnAndSkip(unreadable, emitWarning)
			};
			if (bundleData is null)
				continue;

			var version = GetVersionFromBundle(bundleData) ?? fileSystem.Path.GetFileNameWithoutExtension(bundleFile);
			var repo = GetRepoFromBundle(bundleData);
			var owner = GetOwnerFromBundle(bundleData);
			var entries = ResolveEntries(bundleData, fileSystem.Path.GetFileName(bundleFile), emitWarning);

			loadedBundles.Add(new LoadedBundle(version, repo, owner, bundleData, bundleFile, entries));
		}

		// Merge amend files with their parent bundles
		loadedBundles = MergeAmendFiles(loadedBundles, emitWarning, emitFinding);

		return loadedBundles;
	}

	/// <summary>
	/// Loads bundles from in-memory YAML content rather than a folder. Used by the <c>changelog</c>
	/// directive in <c>cdn:</c> mode, where bundle files are fetched over HTTP.
	/// Amend sidecars (numbered and <c>.amend-notes</c>) are still merged by file name.
	/// </summary>
	/// <param name="bundles">Bundle file name and raw YAML content pairs.</param>
	/// <param name="emitWarning">Callback to emit warnings during loading.</param>
	/// <param name="emitFinding">Callback for what a bundle tolerates and still renders; defaults to <paramref name="emitWarning"/>.</param>
	/// <returns>A list of successfully loaded bundles.</returns>
	public IReadOnlyList<LoadedBundle> LoadBundlesFromContent(
		IReadOnlyList<(string FileName, string Content)> bundles,
		Action<string> emitWarning,
		Action<string>? emitFinding = null
	)
	{
		emitFinding ??= emitWarning;
		var loadedBundles = new List<LoadedBundle>(bundles.Count);

		foreach (var (fileName, content) in bundles)
		{
			Bundle bundleData;
			try
			{
				bundleData = Accept(ReleaseNotesSerialization.ReadBundle(content, fileName), emitFinding);
			}
			catch (YamlException e)
			{
				emitWarning($"Failed to parse changelog bundle '{fileName}': {e.Message}");
				continue;
			}

			var version = GetVersionFromBundle(bundleData) ?? fileSystem.Path.GetFileNameWithoutExtension(fileName);
			var repo = GetRepoFromBundle(bundleData);
			var owner = GetOwnerFromBundle(bundleData);
			var entries = ResolveEntries(bundleData, fileName, emitWarning);

			loadedBundles.Add(new LoadedBundle(version, repo, owner, bundleData, fileName, entries));
		}

		return MergeAmendFiles(loadedBundles, emitWarning, emitFinding);
	}

	/// <summary>
	/// Resolves entries from a bundle. Bundles are always self-contained: an entry without inline
	/// content (<c>title</c> + <c>type</c>) is invalid and is skipped with a warning — entry files
	/// are never read from disk.
	/// </summary>
	/// <param name="bundledData">The parsed bundle data.</param>
	/// <param name="bundleName">The bundle file name, used in diagnostics.</param>
	/// <param name="emitWarning">Callback to emit warnings during resolution.</param>
	/// <returns>A list of resolved changelog entries.</returns>
	public static List<ChangelogEntry> ResolveEntries(Bundle bundledData, string bundleName, Action<string> emitWarning)
	{
		var entries = new List<ChangelogEntry>(bundledData.Entries.Count);

		foreach (var entry in bundledData.Entries)
		{
			if (!string.IsNullOrWhiteSpace(entry.Title) && entry.Type != null)
			{
				entries.Add(ReleaseNotesSerialization.ConvertBundledEntry(entry));
				continue;
			}

			var entryName = !string.IsNullOrWhiteSpace(entry.File?.Name) ? entry.File.Name : entry.Title ?? "<unnamed>";
			emitWarning(
				$"Bundle '{bundleName}' entry '{entryName}' has no inline content (title and type are required); bundles must inline their entries. Skipping."
			);
		}

		return entries;
	}

	/// <summary>
	/// Filters entries based on publish blocker configuration.
	/// Uses PublishBlockerExtensions.ShouldBlock() for publish blocker filtering.
	/// </summary>
	/// <param name="entries">The entries to filter.</param>
	/// <param name="publishBlocker">Optional publish blocker configuration.</param>
	/// <returns>Filtered list of entries.</returns>
	public IReadOnlyList<ChangelogEntry> FilterEntries(IReadOnlyList<ChangelogEntry> entries, PublishBlocker? publishBlocker)
	{
		if (publishBlocker is not { HasBlockingRules: true })
			return entries;

		return entries.Where(e => !publishBlocker.ShouldBlock(e)).ToList();
	}

	/// <summary>
	/// Merges bundles that share the same target version/date into a single bundle.
	/// </summary>
	/// <param name="bundles">The sorted list of bundles to merge.</param>
	/// <param name="emitFinding">Callback for bundles of one target that give different release dates, where only the first date is kept.</param>
	/// <returns>A list of bundles where same-target bundles are merged.</returns>
	public static IReadOnlyList<LoadedBundle> MergeBundlesByTarget(IReadOnlyList<LoadedBundle> bundles, Action<string>? emitFinding = null)
	{
		if (bundles.Count <= 1)
			return bundles;

		return bundles
			.GroupBy(b => b.Version)
			.Select(g => MergeBundleGroup(g, emitFinding))
			.OrderByDescending(b => VersionOrDate.Parse(b.Version))
			.ToList();
	}

	/// <summary>
	/// Loads a single bundle from a file. A file that cannot be read or does not parse is <see cref="Unreadable{T}"/>, with a warning that names it and says why,
	/// so the other bundles of the folder still load.
	/// </summary>
	private LoadResult<Bundle> LoadBundle(string filePath)
	{
		try
		{
			var bundleContent = fileSystem.File.ReadAllText(filePath);
			return ReleaseNotesSerialization.ReadBundle(bundleContent, filePath);
		}
		catch (Exception e) when (ReadFailure.Matches(e))
		{
			var fileName = fileSystem.Path.GetFileName(filePath);
			var what = e is YamlException ? "parse" : "read";
			return new Unreadable<Bundle>([
				new Diagnostic
				{
					Severity = Severity.Warning,
					File = filePath,
					Message = $"Failed to {what} changelog bundle '{fileName}': {e.Message}"
				}
			]);
		}
	}

	private static Bundle Accept(Loaded<Bundle> loaded, Action<string> emitFinding)
	{
		foreach (var finding in loaded.Findings)
			emitFinding(finding.Message);
		return loaded.Value;
	}

	private static Bundle? WarnAndSkip(Unreadable<Bundle> unreadable, Action<string> emitWarning)
	{
		foreach (var finding in unreadable.Findings)
			emitWarning(finding.Message);
		return null;
	}

	/// <summary>
	/// Gets the version from a bundle's first product.
	/// </summary>
	private static string? GetVersionFromBundle(Bundle bundledData) =>
		bundledData.Products.Count > 0 ? bundledData.Products[0].Target : null;

	/// <summary>
	/// Gets the repository name from a bundle's first product.
	/// Uses the explicit Repo field if set, otherwise falls back to ProductId.
	/// </summary>
	private static string GetRepoFromBundle(Bundle bundledData)
	{
		if (bundledData.Products.Count == 0)
			return "elastic";

		var firstProduct = bundledData.Products[0];
		// Use explicit Repo if provided, otherwise fall back to ProductId
		return !string.IsNullOrWhiteSpace(firstProduct.Repo) ? firstProduct.Repo : firstProduct.ProductId;
	}

	/// <summary>
	/// Gets the GitHub owner from a bundle's first product.
	/// Uses the explicit Owner field if set, otherwise falls back to "elastic".
	/// </summary>
	private static string GetOwnerFromBundle(Bundle bundledData)
	{
		if (bundledData.Products.Count == 0)
			return "elastic";

		var firstProduct = bundledData.Products[0];
		return !string.IsNullOrWhiteSpace(firstProduct.Owner) ? firstProduct.Owner : "elastic";
	}

	/// <summary>
	/// Merges a group of bundles with the same target version into a single bundle.
	/// </summary>
	private static string IsoDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

	private static LoadedBundle MergeBundleGroup(IGrouping<string, LoadedBundle> group, Action<string>? emitFinding)
	{
		var bundlesList = group.ToList();

		if (bundlesList.Count == 1)
			return bundlesList[0];

		// Merge entries from all bundles
		var mergedEntries = bundlesList.SelectMany(b => b.Entries).ToList();

		// Combine repo names from all contributing bundles
		var combinedRepo = string.Join("+", bundlesList.Select(b => b.Repo).Distinct().OrderBy(r => r));

		// Use the first bundle's metadata as the base
		var first = bundlesList[0];

		var descriptions = bundlesList.Select(b => b.Data?.Description).Where(d => !string.IsNullOrEmpty(d)).ToList();

		var mergedDescription = descriptions.Count switch
		{
			0 => null,
			1 => descriptions[0],
			_ => string.Join("\n\n", descriptions)
		};

		var releaseDates = bundlesList.Select(b => b.Data?.ReleaseDate).Where(d => d.HasValue).Select(d => d!.Value).Distinct().ToList();

		if (releaseDates.Count > 1)
		{
			var dated = bundlesList.Where(b => b.Data?.ReleaseDate is not null).Select(
				b => $"'{Path.GetFileName(b.FilePath)}' ({IsoDate(b.Data!.ReleaseDate!.Value)})"
			);
			emitFinding?.Invoke(
				$"Bundles for '{group.Key}' give different release dates: {string.Join(", ", dated)}. They are shown as one release with the first date, {IsoDate(releaseDates[0])}. " +
					"Give them the same release-date, or remove it from the others."
			);
		}

		var mergedReleaseDate = releaseDates.Count switch
		{
			0 => (DateOnly?)null,
			_ => releaseDates[0]
		};

		var mergedData = first.Data != null
			? first.Data with { Description = mergedDescription, ReleaseDate = mergedReleaseDate }
			: new Bundle { Description = mergedDescription, ReleaseDate = mergedReleaseDate };

		return new LoadedBundle(first.Version, combinedRepo, first.Owner, mergedData, first.FilePath, mergedEntries);
	}

	/// <summary>
	/// Merges amend files with their parent bundles.
	/// Numbered sidecars (<c>{baseName}.amend-{N}.yaml</c>) apply in numeric order, then the
	/// reconciler-owned <c>{baseName}.amend-notes.yaml</c> sidecar.
	/// </summary>
	/// <param name="bundles">The list of loaded bundles including amend files.</param>
	/// <param name="emitWarning">Callback to emit warnings during entry resolution.</param>
	/// <returns>A list of bundles with amend file entries merged into their parent bundles.</returns>
	private List<LoadedBundle> MergeAmendFiles(List<LoadedBundle> bundles, Action<string> emitWarning, Action<string> emitFinding)
	{
		if (bundles.Count <= 1)
			return bundles;

		var bundlesByPath = bundles.ToDictionary(b => b.FilePath, StringComparer.OrdinalIgnoreCase);
		var amendBundles = bundles.Where(b => BundleAmendMerger.IsAmendFile(b.FilePath)).ToList();

		if (amendBundles.Count == 0)
			return bundles;

		var mergedAmendPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var mergedParents = new Dictionary<string, LoadedBundle>(StringComparer.OrdinalIgnoreCase);

		var amendsByParent = amendBundles.GroupBy(a => BundleAmendMerger.GetParentBundlePath(a.FilePath)).Where(group => group.Key != null);

		foreach (var group in amendsByParent)
		{
			var parentPath = group.Key!;
			if (!bundlesByPath.TryGetValue(parentPath, out var parentBundle))
				continue;

			// The file path breaks a tie, so the order does not depend on how the file system lists the folder.
			var orderedAmends = group
				.OrderBy(a => BundleAmendMerger.GetAmendMergeOrder(a.FilePath))
				.ThenBy(a => a.FilePath, StringComparer.Ordinal)
				.ToList();
			var parentName = fileSystem.Path.GetFileName(parentPath);
			foreach (var message in BundleAmendMerger.OrderFindings(orderedAmends.Select(a => fileSystem.Path.GetFileName(a.FilePath))))
				emitFinding(message);

			var orderedAmendData = orderedAmends.Select(a => a.Data).ToList();
			var numberedAmendData = orderedAmends.Where(a => !BundleAmendMerger.IsNotesAmendFile(a.FilePath)).Select(a => a.Data).ToList();

			var merge = BundleAmendMerger.MergeEntriesChecked(
				parentName,
				parentBundle.Data.Entries,
				[.. orderedAmends.Select(a => new AmendToApply(fileSystem.Path.GetFileName(a.FilePath), a.Data))]
			);
			foreach (var finding in merge.Findings)
				emitFinding(finding.Message);
			var mergedEntryList = merge.Value;
			var mergedDescription = BundleAmendMerger.MergeDescription(parentBundle.Data.Description, numberedAmendData);
			var mergedBundleData = parentBundle.Data with { Entries = mergedEntryList, Description = mergedDescription };
			var resolvedEntries = ResolveEntries(mergedBundleData, fileSystem.Path.GetFileName(parentPath), emitWarning);

			mergedParents[parentPath] = new LoadedBundle(
				parentBundle.Version,
				parentBundle.Repo,
				parentBundle.Owner,
				mergedBundleData,
				parentPath,
				resolvedEntries
			);

			foreach (var amend in group)
				_ = mergedAmendPaths.Add(amend.FilePath);
		}

		return bundles
			.Where(bundle => !mergedAmendPaths.Contains(bundle.FilePath))
			.Select(bundle => mergedParents.TryGetValue(bundle.FilePath, out var mergedBundle) ? mergedBundle : bundle)
			.ToList();
	}
}
