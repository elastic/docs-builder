// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Linq;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;
using SharpYaml;

namespace Elastic.Changelog.Bundling;

/// <summary>
/// Service for parsing and filtering changelog entries
/// </summary>
public class ChangelogEntryMatcher(IFileSystem fileSystem, YamlSerializerOptions deserializerOptions, ILogger logger)
{
	/// <summary>
	/// Parses and filters changelog files based on the provided filter criteria.
	/// </summary>
	public async Task<ChangelogMatchResult> MatchChangelogsAsync(
		IDiagnosticsCollector collector,
		IReadOnlyList<string> yamlFiles,
		ChangelogFilterCriteria criteria,
		Cancel ctx
	)
	{
		var changelogEntries = new List<MatchedChangelogFile>();
		var markers = new List<(string FileName, string Link)>();
		var matchedPrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var matchedIssues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var seenChangelogs = new HashSet<string>();

		foreach (var filePath in yamlFiles)
		{
			ctx.ThrowIfCancellationRequested();
			string content;
			try
			{
				content = await fileSystem.File.ReadAllTextAsync(filePath, ctx);
			}
			catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException or StackOverflowException or ThreadAbortException))
			{
				logger.LogWarning(ex, "Error reading file {FilePath}", filePath);
				collector.EmitError(filePath, $"Error processing file: {ex.Message}");
				continue;
			}
			var fileName = fileSystem.Path.GetFileName(filePath);
			if (TryExtractMarkerLink(content, out var link))
			{
				markers.Add((fileName, link!));
				continue;
			}
			var entry = ProcessContent(collector, filePath, fileName, content, criteria, seenChangelogs, matchedPrs, matchedIssues);
			if (entry != null)
				changelogEntries.Add(entry);
		}

		return BuildResult(collector, changelogEntries, markers, criteria, matchedPrs, matchedIssues);
	}

	/// <summary>
	/// Parses and filters changelog entries supplied as in-memory (file name, content) pairs, e.g.
	/// when sourcing entries from the CDN. Behaves identically to <see cref="MatchChangelogsAsync"/>
	/// but reads no files; the file name is used as the entry's identity (path, name, and references).
	/// </summary>
	public ChangelogMatchResult MatchChangelogContents(
		IDiagnosticsCollector collector,
		IReadOnlyList<(string FileName, string Content)> contents,
		ChangelogFilterCriteria criteria,
		Cancel ctx
	)
	{
		var changelogEntries = new List<MatchedChangelogFile>();
		var markers = new List<(string FileName, string Link)>();
		var matchedPrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var matchedIssues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var seenChangelogs = new HashSet<string>();

		foreach (var (fileName, content) in contents)
		{
			ctx.ThrowIfCancellationRequested();
			if (TryExtractMarkerLink(content, out var link))
			{
				markers.Add((fileName, link!));
				continue;
			}
			var entry = ProcessContent(collector, fileName, fileName, content, criteria, seenChangelogs, matchedPrs, matchedIssues);
			if (entry != null)
				changelogEntries.Add(entry);
		}

		return BuildResult(collector, changelogEntries, markers, criteria, matchedPrs, matchedIssues);
	}

	private static ChangelogMatchResult BuildResult(
		IDiagnosticsCollector collector,
		List<MatchedChangelogFile> changelogEntries,
		List<(string FileName, string Link)> markers,
		ChangelogFilterCriteria criteria,
		HashSet<string> matchedPrs,
		HashSet<string> matchedIssues
	)
	{
		ResolveMarkers(collector, markers, changelogEntries);

		if (criteria.PrsToMatch.Count > 0)
		{
			foreach (var pr in criteria.PrsToMatch.Where(pr => !matchedPrs.Contains(pr)))
				collector.EmitWarning(string.Empty, $"No changelog file found for PR: {pr}");
		}

		if (criteria.IssuesToMatch.Count > 0)
		{
			foreach (var issue in criteria.IssuesToMatch.Where(issue => !matchedIssues.Contains(issue)))
				collector.EmitWarning(string.Empty, $"No changelog file found for issue: {issue}");
		}

		return new ChangelogMatchResult { Entries = changelogEntries, MatchedPrs = matchedPrs, MatchedIssues = matchedIssues };
	}

	private static void ResolveMarkers(
		IDiagnosticsCollector collector,
		List<(string FileName, string Link)> markers,
		List<MatchedChangelogFile> entries
	)
	{
		foreach (var (markerFile, link) in markers)
		{
			var parent = entries.FirstOrDefault(
				e => ChangelogFileName.Spellings(link).Any(name => e.FileName.Equals(name, StringComparison.OrdinalIgnoreCase))
			);

			if (parent == null)
			{
				collector.EmitError(
					string.Empty,
					$"Marker '{markerFile}' references PR {link} but no entry for that PR was found. " +
						"The canonical entry may not have been uploaded yet."
				);
				continue;
			}

			if (parent.Data.Link != null)
			{
				collector.EmitError(
					string.Empty,
					$"Marker '{markerFile}' references '{parent.FileName}' which is itself a marker. " +
						"Marker chains (depth > 1) are not supported."
				);
			}
			// Parent is already included in entries; the marker contributes no new entry.
		}
	}

	private static bool TryExtractMarkerLink(string content, out string? link)
	{
		link = null;
		var normalized = content.Trim();
		if (!normalized.StartsWith("link:", StringComparison.OrdinalIgnoreCase))
			return false;

		var value = normalized["link:".Length..].Trim();
		if (value.Contains('\n') || string.IsNullOrWhiteSpace(value))
			return false;

		link = value;
		return true;
	}

	private MatchedChangelogFile? ProcessContent(
		IDiagnosticsCollector collector,
		string filePath,
		string fileName,
		string fileContent,
		ChangelogFilterCriteria criteria,
		HashSet<string> seenChangelogs,
		HashSet<string> matchedPrs,
		HashSet<string> matchedIssues
	)
	{
		try
		{
			// Compute checksum (SHA1)
			var checksum = ChangelogBundlingService.ComputeSha1(fileContent);

			// Deserialize YAML
			var normalizedYaml = ReleaseNotesSerialization.NormalizeYaml(fileContent);
			var yamlDto = YamlSerializer.Deserialize<ChangelogEntryDto>(normalizedYaml, deserializerOptions with { SourceName = filePath })
				?? throw new InvalidOperationException("Failed to deserialize changelog entry YAML.");

			// An ignored file counts as absent: it matches no PR, so the PR is inferred from its metadata.
			if (yamlDto.Ignore is true)
			{
				logger.LogInformation("Skipping {FileName}: it is marked ignore: true", fileName);
				return null;
			}

			if (criteria.RequireEntryShape && DescribeShapeProblem(yamlDto) is { } problem)
			{
				collector.EmitError(
					filePath,
					$"Not removed: this file is not a changelog entry ({problem}). An entry needs a title and a known type."
				);
				return null;
			}

			// Check for duplicates (using checksum)
			if (seenChangelogs.Contains(checksum))
			{
				logger.LogDebug("Skipping duplicate changelog: {FileName} (checksum: {Checksum})", fileName, checksum);
				return null;
			}

			if (!MatchesFilter(yamlDto, fileName, criteria, matchedPrs, matchedIssues))
				return null;

			// Add to seen set
			_ = seenChangelogs.Add(checksum);

			// Convert to domain type
			var data = ReleaseNotesSerialization.ConvertEntry(yamlDto);

			return new MatchedChangelogFile { Data = data, FilePath = filePath, FileName = fileName, Checksum = checksum };
		}
		catch (YamlException ex)
		{
			logger.LogWarning(ex, "Failed to parse YAML file {FilePath}", filePath);
			collector.EmitError(filePath, $"Failed to parse YAML: {ex.Message}");
			return null;
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))
		{
			logger.LogWarning(ex, "Error processing file {FilePath}", filePath);
			collector.EmitError(filePath, $"Error processing file: {ex.Message}");
			return null;
		}
	}

	/// <summary>
	/// What is missing for a file to count as an entry. Uses the type parsing of <see cref="ReleaseNotesSerialization.ConvertEntry"/>,
	/// the one the entry validator applies, and nothing stricter: product and area rules depend on a configuration the caller may not have.
	/// </summary>
	private static string? DescribeShapeProblem(ChangelogEntryDto dto)
	{
		if (string.IsNullOrWhiteSpace(dto.Title))
			return "title is missing";
		return ReleaseNotesSerialization.ConvertEntry(dto).Type == ChangelogEntryType.Invalid
			? string.IsNullOrWhiteSpace(dto.Type) ? "type is missing" : $"type '{dto.Type}' is not recognised"
			: null;
	}

	private static bool MatchesFilter(
		ChangelogEntryDto data,
		string fileName,
		ChangelogFilterCriteria criteria,
		HashSet<string> matchedPrs,
		HashSet<string> matchedIssues
	)
	{
		if (criteria.IncludeAll)
			return true;

		if (criteria.ProductFilters.Count > 0)
			return MatchesProductFilter(data, criteria.ProductFilters);

		if (criteria.PrsToMatch.Count > 0)
			return MatchesPrFilter(data, fileName, criteria, matchedPrs);

		if (criteria.IssuesToMatch.Count > 0)
			return MatchesIssueFilter(data, criteria, matchedIssues);

		return true;
	}

	private static bool MatchesProductFilter(ChangelogEntryDto data, IReadOnlyList<ProductFilter> productFilters)
	{
		if (data.Products == null || data.Products.Count == 0)
			return false;

		foreach (var filter in productFilters)
		{
			// Check if any product in the changelog matches this filter
			foreach (var changelogProduct in data.Products)
			{
				var productMatches = MatchesPattern(changelogProduct.Product, filter.ProductPattern);

				// Target filtering: null or "*" pattern matches everything.
				// For notes (Versions list), any version matching the pattern counts.
				// For legacy entries that still carry Target (read-side compat), fall back to that.
				bool targetMatches;
				if (filter.TargetPattern is null or "*")
				{
					targetMatches = true;
				}
				else if (changelogProduct.Versions is { Count: > 0 })
				{
					targetMatches = changelogProduct.Versions.Any(v => MatchesPattern(v, filter.TargetPattern));
				}
				else
				{
#pragma warning disable CS0618 // reading obsolete Target for backward compat with legacy entries
					targetMatches = MatchesPattern(changelogProduct.Target, filter.TargetPattern);
#pragma warning restore CS0618
				}

				var lifecycleMatches = MatchesPattern(changelogProduct.Lifecycle, filter.LifecyclePattern);

				if (productMatches && targetMatches && lifecycleMatches)
					return true;
			}
		}

		return false;
	}

	private static bool MatchesPrFilter(
		ChangelogEntryDto data,
		string fileName,
		ChangelogFilterCriteria criteria,
		HashSet<string> matchedPrs
	)
	{
		var fileNumbers = ChangelogFileName.Parse(fileName).LeadingNumbers;
		foreach (var pr in criteria.PrsToMatch)
		{
			var normalizedPrToMatch = PullRequestReference.Parse(pr, criteria.DefaultOwner, criteria.DefaultRepo).ComparisonKey;
			if (ChangelogPrIdentity.TryParseNumberFromNormalized(normalizedPrToMatch, out var prNumber) && fileNumbers.Contains(prNumber))
			{
				_ = matchedPrs.Add(pr);
				return true;
			}
		}

		var prs = data.Prs ?? (data.Pr != null ? [data.Pr] : null);
		if (prs is not { Count: > 0 })
			return false;

		foreach (var dataPr in prs.Where(pr => !string.IsNullOrWhiteSpace(pr)))
		{
			var normalizedPr = PullRequestReference.Parse(dataPr, criteria.DefaultOwner, criteria.DefaultRepo).ComparisonKey;
			foreach (var pr in criteria.PrsToMatch)
			{
				var normalizedPrToMatch = PullRequestReference.Parse(pr, criteria.DefaultOwner, criteria.DefaultRepo).ComparisonKey;
				if (normalizedPr == normalizedPrToMatch)
				{
					_ = matchedPrs.Add(pr);
					return true;
				}
			}
		}

		return false;
	}

	private static bool MatchesIssueFilter(ChangelogEntryDto data, ChangelogFilterCriteria criteria, HashSet<string> matchedIssues)
	{
		if (data.Issues is not { Count: > 0 })
			return false;

		foreach (var dataIssue in data.Issues)
		{
			if (string.IsNullOrWhiteSpace(dataIssue))
				continue;
			var normalizedIssue = ChangelogBundlingService.NormalizeIssueForComparison(
				dataIssue,
				criteria.DefaultOwner,
				criteria.DefaultRepo
			);
			foreach (var issue in criteria.IssuesToMatch)
			{
				var normalizedIssueToMatch = ChangelogBundlingService.NormalizeIssueForComparison(
					issue,
					criteria.DefaultOwner,
					criteria.DefaultRepo
				);
				if (normalizedIssue == normalizedIssueToMatch)
				{
					_ = matchedIssues.Add(issue);
					return true;
				}
			}
		}

		return false;
	}

	private static bool MatchesPattern(string? value, string? pattern)
	{
		if (pattern == null)
			return true; // Wildcard matches anything (including null/empty)

		if (value == null)
			return false; // Non-wildcard pattern doesn't match null

		// If pattern ends with *, do prefix match
		if (pattern.EndsWith('*'))
		{
			var prefix = pattern[..^1];
			return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
		}

		// Exact match (case-insensitive)
		return string.Equals(value, pattern, StringComparison.OrdinalIgnoreCase);
	}
}

/// <summary>
/// Filter criteria for matching changelog entries
/// </summary>
public record ChangelogFilterCriteria
{
	public required bool IncludeAll { get; init; }
	public required IReadOnlyList<ProductFilter> ProductFilters { get; init; }
	public required HashSet<string> PrsToMatch { get; init; }
	public required HashSet<string> IssuesToMatch { get; init; }
	public string? DefaultOwner { get; init; }
	public string? DefaultRepo { get; init; }

	/// <summary>
	/// When set, a file that parses but lacks the title or type of an entry is reported as an error and left out,
	/// instead of being matched. Set by <c>changelog remove</c>, which must not delete anything that is not an entry.
	/// </summary>
	public bool RequireEntryShape { get; init; }
}

/// <summary>
/// Product filter with wildcard support
/// </summary>
public record ProductFilter
{
	public string? ProductPattern { get; init; }
	public string? TargetPattern { get; init; }
	public string? LifecyclePattern { get; init; }
}

/// <summary>
/// A matched changelog file with parsed data and file metadata
/// </summary>
public record MatchedChangelogFile
{
	public required ChangelogEntry Data { get; init; }
	public required string FilePath { get; init; }
	public required string FileName { get; init; }
	public required string Checksum { get; init; }
}

/// <summary>
/// Result of matching changelog entries
/// </summary>
public record ChangelogMatchResult
{
	public required IReadOnlyList<MatchedChangelogFile> Entries { get; init; }
	public required HashSet<string> MatchedPrs { get; init; }
	public required HashSet<string> MatchedIssues { get; init; }
}
