// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Creation;

/// <summary>
/// Service for validating changelog input against configuration
/// </summary>
public class CreateChangelogArgumentsValidator(IConfigurationContext configurationContext, ILogger? logger = null)
{
	/// <summary>
	/// Validates that if a PR is just a number, owner and repo must be provided.
	/// </summary>
	public bool ValidatePrFormat(IDiagnosticsCollector collector, string? prUrl, string? owner, string? repo)
	{
		if (
			!string.IsNullOrWhiteSpace(prUrl)
			&& int.TryParse(prUrl, out _)
			&& (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
		)
		{
			collector.EmitError(string.Empty, "When a pull request is given as just a number, both --owner and --repo must be provided");
			return false;
		}

		return true;
	}

	/// <summary>
	/// Validates that if any PR is a bare number, owner and repo must be provided.
	/// </summary>
	public bool ValidateMultiplePrFormat(IDiagnosticsCollector collector, string[] prs, string? owner, string? repo)
	{
		var anyAreNumbers = prs.Any(pr => int.TryParse(pr.Trim(), out _));
		if (anyAreNumbers && (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo)))
		{
			collector.EmitError(string.Empty, "When a pull request is given as a bare number, both --owner and --repo must be provided");
			return false;
		}

		return true;
	}

	/// <summary>
	/// Validates that if an issue is just a number, owner and repo must be provided.
	/// </summary>
	public bool ValidateIssueFormat(IDiagnosticsCollector collector, string? issueUrl, string? owner, string? repo)
	{
		if (
			!string.IsNullOrWhiteSpace(issueUrl)
			&& int.TryParse(issueUrl.Trim(), out _)
			&& (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
		)
		{
			collector.EmitError(string.Empty, "When --issues is specified as just a number, both --owner and --repo must be provided");
			return false;
		}

		return true;
	}

	/// <summary>
	/// Validates that if any issue is a bare number, owner and repo must be provided.
	/// </summary>
	public bool ValidateMultipleIssueFormat(IDiagnosticsCollector collector, string[] issues, string? owner, string? repo)
	{
		var anyAreNumbers = issues.Any(i => int.TryParse(i.Trim(), out _));
		if (anyAreNumbers && (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo)))
		{
			collector.EmitError(string.Empty, "When --issues contains any bare number, both --owner and --repo must be provided");
			return false;
		}

		return true;
	}

	/// <summary>
	/// Validates required fields after PR or issue processing.
	/// </summary>
	public bool ValidateRequiredFields(
		IDiagnosticsCollector collector,
		CreateChangelogArguments input,
		bool prFetchFailed,
		bool fromIssue = false
	)
	{
		// Validate title
		if (string.IsNullOrWhiteSpace(input.Title))
		{
			if (prFetchFailed)
				collector.EmitWarning(
					string.Empty,
					"Title is missing. The changelog will be created with title commented out. Please manually update the title field."
				);
			else
			{
				var titleHint = fromIssue ? "specify --issues to derive it from the issue" : "pass a pull request or --issues to derive it";
				collector.EmitError(string.Empty, $"Title is required. Provide --title or {titleHint}.");
				return false;
			}
		}

		// Validate type
		if (string.IsNullOrWhiteSpace(input.Type))
		{
			if (prFetchFailed)
				collector.EmitWarning(
					string.Empty,
					"Type is missing. The changelog will be created with type commented out. Please manually update the type field."
				);
			else
			{
				var source = fromIssue ? "issue" : "PR";
				collector.EmitError(
					string.Empty,
					$"Type is required. Provide --type or pass a pull request or --issues to derive it from {source} labels (requires pivot.types mapping in changelog.yml)."
				);
				return false;
			}
		}

		// Validate products
		if (input.Products.Count == 0)
		{
			collector.EmitError(string.Empty, "At least one product is required");
			return false;
		}

		return true;
	}

	/// <summary>
	/// Validates that every product in a <c>release note</c> has at least one concrete version
	/// in its <see cref="ProductReference.Versions"/> list. The <c>target</c> field is obsolete and
	/// must not be used; the CLI now parses the middle positional slot as a pipe-separated version
	/// list into <see cref="ProductReference.Versions"/>.
	/// </summary>
	public bool ValidateNoteProducts(IDiagnosticsCollector collector, CreateChangelogArguments input)
	{
		foreach (var product in input.Products)
		{
			if (product.Versions.Count == 0)
			{
				collector.EmitError(
					string.Empty,
					$"Product '{product.Product}' must have at least one specific version for 'release note'. " +
						"Use --products 'product version[|version2...] [lifecycle]' with a concrete version " +
						"(for example, 'elasticsearch 9.3.0|9.4.0 ga' or 'cloud-serverless 2026-05-15')."
				);
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Validates that no product in a <c>changelog add</c> entry carries a specific version target.
	/// The <c>target</c> field is obsolete for entries; applicability is expressed through the origin
	/// branch. Wildcards (<c>*</c>) and absent values are still accepted for bundle filter profiles.
	/// </summary>
	public bool ValidateNoVersionTarget(IDiagnosticsCollector collector, CreateChangelogArguments input)
	{
		foreach (var product in input.Products)
		{
			if (product.Versions.Count > 0)
			{
				collector.EmitError(
					string.Empty,
					$"Product '{product.Product}' specifies version(s) '{string.Join("|", product.Versions)}'. " +
						"'changelog add' does not require or allow product versions."
				);
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Validates input values against configuration.
	/// </summary>
	public bool ValidateAgainstConfiguration(IDiagnosticsCollector collector, CreateChangelogArguments input, ChangelogConfiguration config)
	{
		// Validate type is in allowed list (only if type is provided)
		if (!string.IsNullOrWhiteSpace(input.Type) && !config.Types.Contains(input.Type))
		{
			logger?.LogInformation("Types enabled in this repository: {Types}", string.Join(", ", config.Types));
			var known = ChangelogConfiguration.DefaultTypes.Contains(input.Type);
			collector.EmitError(
				string.Empty,
				known
					? $"'{input.Type}' isn't enabled in this repository. Add {input.Type}: under pivot.types in docs/changelog.yml."
					: $"'{input.Type}' isn't a valid type. Use one of: {string.Join(", ", config.Types.Where(t => t != "invalid"))}."
			);
			return false;
		}

		// Validate subtype if provided
		if (!string.IsNullOrWhiteSpace(input.Subtype) && !config.SubTypes.Contains(input.Subtype))
		{
			collector.EmitError(
				string.Empty,
				$"'{input.Subtype}' isn't a valid subtype. Use one of: {string.Join(", ", config.SubTypes)}."
			);
			return false;
		}

		// Validate areas if configuration provides available areas
		if (config.Areas != null && config.Areas.Count > 0 && input.Areas != null)
		{
			foreach (var area in input.Areas.Where(area => !config.Areas.Contains(area)))
			{
				logger?.LogInformation("Areas enabled in this repository: {Areas}", string.Join(", ", config.Areas));
				collector.EmitError(
					string.Empty,
					$"'{area}' isn't an area this repository uses. Add it under pivot.areas in docs/changelog.yml, or use one of the areas defined there."
				);
				return false;
			}
		}

		// Validate products against products.yml
		var validProductIds = configurationContext.Catalog.Products.Products.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var product in input.Products)
		{
			// Normalize product ID (replace underscores with hyphens for comparison)
			var normalizedProductId = product.Product?.Replace('_', '-') ?? string.Empty;
			if (!validProductIds.Contains(normalizedProductId))
			{
				logger?.LogInformation("Known products: {Products}", string.Join(", ", validProductIds.OrderBy(p => p)));
				collector.EmitError(string.Empty, $"'{product.Product}' isn't a known product. Check the spelling.");
				return false;
			}
		}

		// Validate lifecycle values in products
		var availableLifecycleStrings = config.Lifecycles.Select(l => l.ToStringFast(true)).ToList();
		foreach (var product in input.Products.Where(product => !string.IsNullOrWhiteSpace(product.Lifecycle)))
		{
			if (
				!LifecycleExtensions.TryParse(product.Lifecycle, out _, ignoreCase: true, allowMatchingMetadataAttribute: true)
				|| !availableLifecycleStrings.Contains(product.Lifecycle, StringComparer.OrdinalIgnoreCase)
			)
			{
				collector.EmitError(
					string.Empty,
					$"'{product.Lifecycle}' isn't a valid lifecycle for {product.Product}. Use one of: {string.Join(", ", availableLifecycleStrings)}."
				);
				return false;
			}
		}

		return true;
	}
}
