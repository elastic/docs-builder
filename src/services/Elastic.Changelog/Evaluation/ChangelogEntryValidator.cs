// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Evaluation;

/// <summary>Finding severity level.</summary>
public enum FindingSeverity
{
	Error,
	Warning
}

/// <summary>A validation finding for a changelog entry file.</summary>
public record EntryFileFinding(string File, FindingSeverity Severity, string Message);

/// <summary>
/// Pure, stateless rule engine for changelog entry files.
/// A <see cref="SharpYaml.YamlException"/> during parse should be converted to a single
/// <see cref="EntryFileFinding"/> error by the caller before calling <see cref="Validate"/>.
/// </summary>
public static class ChangelogEntryValidator
{
	/// <summary>
	/// Validates an already-parsed <see cref="ChangelogEntryDto"/> against <paramref name="config"/>
	/// and optionally against a <paramref name="labelDerivedType"/> from the PR labels.
	/// </summary>
	/// <param name="filePath">Repo-relative path used in finding messages.</param>
	/// <param name="entry">The deserialized DTO.</param>
	/// <param name="config">Changelog configuration.</param>
	/// <param name="labelDerivedType">
	/// Type derived from PR labels — null when no label context is available (local runs).
	/// When non-null a missing or mismatching <c>type:</c> produces a label-aware message.
	/// Ignored for a note, which is not tied to the PR that carries it.
	/// </param>
	/// <param name="knownProducts">
	/// Valid product IDs (already normalised to lower-kebab-case) from products.yml.
	/// Null means skip product membership check.
	/// </param>
	/// <param name="filenamePrNumber">PR number parsed from the file name, when there is one.</param>
	/// <param name="isNote">
	/// True for a <c>note-*</c> file: every product must list the release <c>versions</c> the note applies to,
	/// where an entry file may not list any.
	/// </param>
	/// <remarks>
	/// When <c>products.available</c> in the repository's <c>changelog.yml</c> lists products, an entry may only use
	/// those, and the error lists only them. The loader already checks that list against products.yml. Without the
	/// list, for example in a repository with no <c>changelog.yml</c>, any product in <paramref name="knownProducts"/>
	/// is accepted.
	/// </remarks>
	public static IReadOnlyList<EntryFileFinding> Validate(
		string filePath,
		ChangelogEntryDto entry,
		ChangelogConfiguration config,
		ChangelogEntryType? labelDerivedType,
		IReadOnlySet<string>? knownProducts,
		int? filenamePrNumber = null,
		bool isNote = false
	)
	{
		// A note describes a release, not the PR that carries it, so the PR's type label says nothing about its type.
		if (isNote)
			labelDerivedType = null;

		var findings = new List<EntryFileFinding>();
		IReadOnlySet<string>? allowedProducts = config.Products is { Count: > 0 }
			? new HashSet<string>(config.Products.Select(p => p.Id.Replace('_', '-')), StringComparer.OrdinalIgnoreCase)
			: null;

		// ── Marker hygiene ───────────────────────────────────────────────────────────────────────
		var isMarker = entry.Link is not null;
		if (isMarker)
		{
			// A link: marker must carry nothing else.
			var hasOtherFields = !string.IsNullOrWhiteSpace(entry.Title)
				|| entry.Type is not null
				|| entry.Products is { Count: > 0 }
				|| entry.Prs is { Count: > 0 }
				|| entry.Pr is not null
				|| entry.Issues is { Count: > 0 };
			if (hasOtherFields)
				findings.Add(
					Error(filePath, "marker entries (link:) must not contain other fields such as title, type, products, prs, or issues")
				);

			// source-redirect check still applies
			if (entry.SourceRedirect is true)
				findings.Add(Error(filePath, "source-redirect is written by the scrubber and must not appear in authored files"));

			// For markers we skip all other field-level rules.
			return findings;
		}

		// ── source-redirect ──────────────────────────────────────────────────────────────────────
		if (entry.SourceRedirect is true)
			findings.Add(Error(filePath, "source-redirect is written by the scrubber and must not appear in authored files"));

		// ── Title ────────────────────────────────────────────────────────────────────────────────
		if (string.IsNullOrWhiteSpace(entry.Title))
			findings.Add(Error(filePath, "title is required"));
		else if (entry.Title.Length > 80)
			findings.Add(Warning(filePath, $"title exceeds 80 characters (current: {entry.Title.Length})"));

		// ── Description ──────────────────────────────────────────────────────────────────────────
		if (entry.Description is not null && entry.Description.Length > 600)
			findings.Add(Warning(filePath, $"description exceeds 600 characters (current: {entry.Description.Length})"));

		// ── Products ─────────────────────────────────────────────────────────────────────────────
		if (entry.Products is null || entry.Products.Count == 0)
			findings.Add(Error(filePath, "products is required"));
		else
		{
			var productCount = entry.Products.Count;
			for (var i = 0; i < productCount; i++)
			{
				var product = entry.Products[i];
				if (string.IsNullOrWhiteSpace(product.Product))
					findings.Add(Error(filePath, $"products[{i}].product is required"));
				else if (allowedProducts is not null)
				{
					var normalized = product.Product.Replace('_', '-');
					if (!allowedProducts.Contains(normalized))
					{
						var allowed = string.Join(", ", allowedProducts.OrderBy(p => p));
						findings.Add(
							Error(
								filePath,
								$"product '{product.Product}' is not in products.available in changelog.yml. Allowed products: {allowed}"
							)
						);
					}
				}
				else if (knownProducts is not null)
				{
					var normalized = product.Product.Replace('_', '-');
					if (!knownProducts.Contains(normalized))
					{
						var available = string.Join(", ", knownProducts.OrderBy(p => p));
						findings.Add(
							Error(
								filePath,
								$"product '{product.Product}' is not in the list of available products from config/products.yml. Available products: {available}"
							)
						);
					}
				}

				// versions: required on notes, not allowed on entries
#pragma warning disable CS0618
				if (isNote && product.Versions is not { Count: > 0 })
					findings.Add(
						Error(
							filePath,
							$"This note doesn't say which {(productCount > 1 ? $"{product.Product} " : string.Empty)}releases it applies to. Add the versions under versions:, for example versions: [9.3.0]."
						)
					);
				else if (isNote && !(product.Versions ?? []).Any(IsConcreteVersion))
					findings.Add(
						Error(
							filePath,
							$"This note doesn't name a release for {(productCount > 1 ? product.Product : "its product")}: a version of '*' or blank doesn't count. Replace it with real versions, for example versions: [9.3.0]."
						)
					);
				else if (!isNote && product.Versions is { Count: > 0 })
					findings.Add(
						Error(
							filePath,
							"versions is only used in notes. Remove it, or rename the file to start with note- if it is a note."
						)
					);

				// obsolete target:
				if (product.Target is not null)
					findings.Add(Warning(filePath, "products[].target is obsolete; use products[].versions in a note file"));
#pragma warning restore CS0618

				// lifecycle
				if (!string.IsNullOrWhiteSpace(product.Lifecycle))
				{
					var availableLifecycles = config.Lifecycles.Select(l => l.ToStringFast(true)).ToList();
					if (
						!LifecycleExtensions.TryParse(product.Lifecycle, out _, ignoreCase: true, allowMatchingMetadataAttribute: true)
						|| !availableLifecycles.Contains(product.Lifecycle, StringComparer.OrdinalIgnoreCase)
					)
					{
						findings.Add(
							Error(
								filePath,
								$"lifecycle '{product.Lifecycle}' is not valid; expected one of: {string.Join(", ", availableLifecycles)}"
							)
						);
					}
				}
			}
		}

		// ── Type ─────────────────────────────────────────────────────────────────────────────────
		var parsedEntryType = string.IsNullOrEmpty(entry.Type)
			? ChangelogEntryType.Invalid
			: ChangelogEntryTypeExtensions.TryParse(entry.Type, out var t, ignoreCase: true, allowMatchingMetadataAttribute: true)
				? t
				: ChangelogEntryType.Invalid;
		if (string.IsNullOrWhiteSpace(entry.Type) || parsedEntryType == ChangelogEntryType.Invalid)
		{
			if (string.IsNullOrWhiteSpace(entry.Type))
			{
				// Missing
				if (labelDerivedType.HasValue)
				{
					var labelTypeName = labelDerivedType.Value.ToStringFast(true);
					findings.Add(Error(filePath, $"type is omitted; add `type: {labelTypeName}` to match this PR's label"));
				}
				else
					findings.Add(Error(filePath, "type is required"));
			}
			else
			{
				// Present but unrecognised
				findings.Add(Error(filePath, $"type '{entry.Type}' is not recognised; valid values: {string.Join(", ", config.Types)}"));
			}
		}
		else
		{
			// Present and valid — check against label-derived type
			if (labelDerivedType.HasValue && parsedEntryType != labelDerivedType.Value)
			{
				var entryTypeName = parsedEntryType.ToStringFast(true);
				var labelTypeName = labelDerivedType.Value.ToStringFast(true);
				findings.Add(Error(filePath, $"type '{entryTypeName}' does not match label-derived type '{labelTypeName}'"));
			}
		}

		// ── Subtype ──────────────────────────────────────────────────────────────────────────────
		if (!string.IsNullOrWhiteSpace(entry.Subtype))
		{
			if (!config.SubTypes.Contains(entry.Subtype, StringComparer.OrdinalIgnoreCase))
				findings.Add(
					Error(filePath, $"subtype '{entry.Subtype}' is not valid; expected one of: {string.Join(", ", config.SubTypes)}")
				);
			else if (parsedEntryType is not (ChangelogEntryType.BreakingChange or ChangelogEntryType.Invalid))
				findings.Add(Warning(filePath, "subtype is only expected on breaking-change entries"));
		}

		// ── pr: field (optional) ─────────────────────────────────────────────────────────────────
		// If pr: is supplied it must match the PR number encoded in the filename.
		if (!string.IsNullOrWhiteSpace(entry.Pr) && filenamePrNumber.HasValue)
		{
			var rawPr = entry.Pr.Trim().TrimStart('#');
			if (int.TryParse(rawPr, out var declaredPr))
			{
				if (declaredPr != filenamePrNumber.Value)
					findings.Add(
						Error(filePath, $"pr: {declaredPr} does not match the PR number in the filename ({filenamePrNumber.Value})")
					);
			}
			else
			{
				findings.Add(Error(filePath, $"pr: '{entry.Pr}' could not be parsed as a PR number"));
			}
		}

		// ── Areas ────────────────────────────────────────────────────────────────────────────────
		if (config.Areas is { Count: > 0 } && entry.Areas is { Count: > 0 })
		{
			foreach (var area in entry.Areas)
			{
				if (!config.Areas.Contains(area, StringComparer.OrdinalIgnoreCase))
					findings.Add(Error(filePath, $"area '{area}' is not valid; expected one of: {string.Join(", ", config.Areas)}"));
			}
		}

		return findings;
	}

	/// <summary>A release version a note can attach to. <c>changelog note</c> drops blanks and the wildcard <c>*</c> the same way.</summary>
	private static bool IsConcreteVersion(string version) => !string.IsNullOrWhiteSpace(version) && version.Trim() != "*";

	/// <summary>
	/// Validates the filename convention: must be <c>&lt;digits&gt;[-&lt;name&gt;].yaml|yml</c>.
	/// </summary>
	public static IReadOnlyList<EntryFileFinding> ValidateFilename(string filePath)
	{
		var filename = Path.GetFileName(filePath);
		if (!TryParseFilenameAsPrNumber(filePath, out _))
			return [Error(filePath, $"filename '{filename}' must start with a PR number (e.g. 14-my-feature.yaml or 14.yaml)")];
		return [];
	}

	/// <summary>
	/// Tries to parse the leading PR number from a changelog entry filename.
	/// Valid formats: <c>&lt;digits&gt;.yaml</c>, <c>&lt;digits&gt;-&lt;name&gt;.yaml</c>.
	/// </summary>
	public static bool TryParseFilenameAsPrNumber(string filePath, out int prNumber)
	{
		prNumber = 0;
		var stem = Path.GetFileNameWithoutExtension(filePath);
		if (string.IsNullOrEmpty(stem))
			return false;
		var i = 0;
		while (i < stem.Length && char.IsDigit(stem[i]))
			i++;
		// Must start with digits, followed by end-of-stem or a dash separator
		if (i == 0 || (i < stem.Length && stem[i] != '-'))
			return false;
		return int.TryParse(stem[..i], out prNumber) && prNumber > 0;
	}

	private static EntryFileFinding Error(string file, string message) => new(file, FindingSeverity.Error, message);
	private static EntryFileFinding Warning(string file, string message) => new(file, FindingSeverity.Warning, message);
}
