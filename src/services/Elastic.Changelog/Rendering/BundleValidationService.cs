// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;
using SharpYaml;

namespace Elastic.Changelog.Rendering;

/// <summary>
/// Service for validating changelog bundles before rendering
/// </summary>
public class BundleValidationService(ILoggerFactory logFactory, IFileSystem fileSystem)
{
	private readonly ILogger _logger = logFactory.CreateLogger<BundleValidationService>();
	/// <summary>
	/// Validates all bundles and returns validation result with loaded bundle data
	/// </summary>
	public async Task<BundleValidationResult> ValidateBundlesAsync(
		IDiagnosticsCollector collector,
		IReadOnlyCollection<BundleInput> bundles,
		Cancel ctx
	)
	{
		var bundleDataList = new List<ValidatedBundle>();
		var seenFileNames = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
		var seenPrs = new Dictionary<string, List<string>>();

		foreach (var bundleInput in bundles)
		{
			if (!ValidateBundleInput(collector, bundleInput))
				return CreateInvalidResult(bundleDataList, seenFileNames, seenPrs);

			// Load bundle file
			var bundleContent = await fileSystem.File.ReadAllTextAsync(bundleInput.BundleFile, ctx);

			// Validate bundle structure
			Bundle? bundledData;
			try
			{
				bundledData = ReleaseNotesSerialization.DeserializeBundle(bundleContent);
			}
			catch (YamlException yamlEx)
			{
				collector.EmitError(bundleInput.BundleFile, $"Failed to deserialize bundle file: {yamlEx.Message}", yamlEx);
				return CreateInvalidResult(bundleDataList, seenFileNames, seenPrs);
			}

			// Auto-discover and merge amend files
			var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(fileSystem, bundleInput.BundleFile);
			if (amendFiles.Count > 0)
			{
				_logger.LogInformation("Found {Count} amend file(s) for bundle {BundleFile}", amendFiles.Count, bundleInput.BundleFile);
				var mergedData = await MergeAmendFilesAsync(collector, bundledData, amendFiles, ctx);
				if (mergedData == null)
					return CreateInvalidResult(bundleDataList, seenFileNames, seenPrs);
				bundledData = mergedData;
			}

			// Validate all entries in this bundle
			var result = ValidateBundleEntries(collector, bundleInput, bundledData, seenFileNames, seenPrs);
			if (!result)
				return CreateInvalidResult(bundleDataList, seenFileNames, seenPrs);

			bundleDataList.Add(new ValidatedBundle { Data = bundledData, Input = bundleInput });
		}

		// Check for duplicate file names across bundles
		EmitDuplicateWarnings(collector, seenFileNames, seenPrs);

		return new BundleValidationResult
		{
			IsValid = collector.Errors == 0,
			Bundles = bundleDataList,
			SeenFileNames = seenFileNames,
			SeenPrs = seenPrs
		};
	}

	private async Task<Bundle?> MergeAmendFilesAsync(
		IDiagnosticsCollector collector,
		Bundle mainBundle,
		IReadOnlyList<string> amendFiles,
		Cancel ctx
	)
	{
		var amendBundles = new List<Bundle>();
		var numberedAmendBundles = new List<Bundle>();

		foreach (var amendFile in amendFiles)
		{
			try
			{
				var amendContent = await fileSystem.File.ReadAllTextAsync(amendFile, ctx);
				var amendBundle = ReleaseNotesSerialization.DeserializeBundle(amendContent);
				amendBundles.Add(amendBundle);
				// The scrubber-owned .amend-notes sidecar never changes the intro
				if (!BundleAmendMerger.IsNotesAmendFile(amendFile))
					numberedAmendBundles.Add(amendBundle);
				_logger.LogInformation(
					"Merging amend file {AmendFile} ({AddCount} additions, {ExcludeCount} exclusions)",
					amendFile,
					amendBundle.Entries.Count,
					amendBundle.ExcludeEntries.Count
				);
			}
			catch (YamlException yamlEx)
			{
				collector.EmitError(amendFile, $"Failed to deserialize amend file: {yamlEx.Message}", yamlEx);
				return null;
			}
		}

		var mergedEntries = BundleAmendMerger.MergeEntries(mainBundle.Entries, amendBundles);

		return mainBundle with
		{
			Description = BundleAmendMerger.MergeDescription(mainBundle.Description, numberedAmendBundles),
			Entries = mergedEntries
		};
	}

	private bool ValidateBundleInput(IDiagnosticsCollector collector, BundleInput bundleInput)
	{
		if (string.IsNullOrWhiteSpace(bundleInput.BundleFile))
		{
			collector.EmitError(string.Empty, "Bundle file path is required for each --input");
			return false;
		}

		if (!fileSystem.File.Exists(bundleInput.BundleFile))
		{
			collector.EmitError(bundleInput.BundleFile, "Bundle file does not exist");
			return false;
		}

		return true;
	}

	private static bool ValidateBundleEntries(
		IDiagnosticsCollector collector,
		BundleInput bundleInput,
		Bundle bundledData,
		Dictionary<string, List<string>> seenFileNames,
		Dictionary<string, List<string>> seenPrs
	)
	{
		// Continue past invalid entries so every problem in the bundle is reported in one pass.
		var findings = BundleLoader.CheckForRender(bundledData, bundleInput.BundleFile);
		foreach (var finding in findings)
			collector.Write(finding);

		foreach (var entry in bundledData.Entries)
		{
			// Track file names across bundles
			if (!string.IsNullOrWhiteSpace(entry.File?.Name))
			{
				var fileName = entry.File.Name;
				if (!seenFileNames.TryGetValue(fileName, out var bundleList))
				{
					bundleList = [];
					seenFileNames[fileName] = bundleList;
				}
				bundleList.Add(bundleInput.BundleFile);
			}

			if (entry.HasInlineContent && entry.HasProducts)
				TrackPrs(bundleInput.BundleFile, entry, seenPrs);
		}

		return findings.All(f => f.Severity != Severity.Error);
	}

	private static void TrackPrs(string bundleFile, BundledEntry entry, Dictionary<string, List<string>> seenPrs)
	{
		foreach (var pr in entry.Prs ?? [])
		{
			if (string.IsNullOrWhiteSpace(pr))
				continue;
			var normalizedPr = ChangelogBundlingService.NormalizePrForComparison(pr, null, null);
			if (!seenPrs.TryGetValue(normalizedPr, out var prBundleList))
			{
				prBundleList = [];
				seenPrs[normalizedPr] = prBundleList;
			}
			prBundleList.Add(bundleFile);
		}
	}

	private static void EmitDuplicateWarnings(
		IDiagnosticsCollector collector,
		Dictionary<string, List<string>> seenFileNames,
		Dictionary<string, List<string>> seenPrs
	)
	{
		// Check for duplicate file names across bundles
		foreach (var (fileName, bundleFiles) in seenFileNames.Where(kvp => kvp.Value.Count > 1))
		{
			var uniqueBundles = bundleFiles.Distinct().ToList();
			if (uniqueBundles.Count > 1)
				collector.EmitWarning(
					string.Empty,
					$"Changelog file '{fileName}' appears in multiple bundles: {string.Join(", ", uniqueBundles)}"
				);
		}

		// Check for duplicate PRs
		foreach (var (pr, bundleFiles) in seenPrs.Where(kvp => kvp.Value.Count > 1))
		{
			var uniqueBundles = bundleFiles.Distinct().ToList();
			if (uniqueBundles.Count > 1)
				collector.EmitWarning(string.Empty, $"PR '{pr}' appears in multiple bundles: {string.Join(", ", uniqueBundles)}");
		}
	}

	private static BundleValidationResult CreateInvalidResult(
		List<ValidatedBundle> bundles,
		Dictionary<string, List<string>> seenFileNames,
		Dictionary<string, List<string>> seenPrs
	) => new() { IsValid = false, Bundles = bundles, SeenFileNames = seenFileNames, SeenPrs = seenPrs };
}
