// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Actions.Core.Services;
using Elastic.Changelog.Creation;
using Elastic.Changelog.Utilities;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// Service implementing the changelog validate command.
/// Validates only label/type/product resolution — no GitHub API access, no title, no entry-pool lookup.
/// Suitable as a label-only gate on <c>pull_request</c> events.
/// </summary>
public class ChangelogLabelValidationService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	ICoreService coreService,
	IRunnerTempFileSystem fileSystem,
	IEnvironmentVariables? env = null
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogLabelValidationService>();
	private readonly ChangelogConfigurationLoader _configLoader = new(logFactory, configurationContext, fileSystem);
	private readonly GithubDecisionMetadataWriter _metadataWriter = new(logFactory, fileSystem);

	/// <summary>
	/// Validates that the PR's labels contain a recognised type label, optionally with product labels.
	/// Exits non-zero only on <c>no-label</c>; all other paths (skipped, ok) return zero.
	/// When running on CI (<c>GITHUB_ACTIONS</c> is set), writes a <see cref="GithubDecisionMetadata"/>
	/// file for the downstream <c>changelog ci comment</c> command to pick up.
	/// </summary>
	public async Task<bool> ValidateLabels(IDiagnosticsCollector collector, ValidateLabelsArguments input, Cancel ctx)
	{
		// A missing file loads the defaults; Unreadable means the configuration is invalid and its errors are already reported.
		if (
			await _configLoader.LoadChangelogConfiguration(collector, input.Config, ctx) is not Loaded<ChangelogConfiguration>
			{
				Value: var config
			}
		)
			return false;

		var defaultBranch = config.Bundle?.Branch ?? "main";

		// Label-based skip check: all products blocked → skipped
		var skipLabels = ChangelogPrEvaluationService.CollectExcludeLabels(config.Rules?.Create);
		if (PrInfoProcessor.AreAllProductsBlocked(input.PrLabels, config.Rules?.Create))
		{
			_logger.LogInformation("All products blocked by label rules; skipping");
			await Finish(
				"skipped",
				skipLabels: skipLabels,
				outcome: new ReleaseNoteOutcome
				{
					Included = false,
					Reason = PrInfoProcessor.DescribeBlockedReason(input.PrLabels, config.Rules?.Create)
				}
			);
			return true;
		}

		var resolution = PrLabelResolver.Resolve(input.PrLabels, config);
		var resolvedType = resolution.Type;
		var ambiguousTypeLabels = resolution.AmbiguousTypeLabels;
		var resolvedProducts = resolution.Products;
		var productLabelTable = resolution.ProductLabelTable;
		var areaLabelTable = resolution.AreaLabelTable;

		if (ambiguousTypeLabels != null)
		{
			_logger.LogInformation("Multiple type labels found on PR: {Labels}", ambiguousTypeLabels);
			collector.EmitError(string.Empty, $"Multiple type labels found: {ambiguousTypeLabels}. Remove all but one.");
			await Finish(
				"no-label",
				ambiguousTypeLabels: ambiguousTypeLabels,
				skipLabels: skipLabels,
				labelKeys: ChangelogPrEvaluationService.BuildLabelKeys(config.LabelToType)
			);
			return false;
		}

		if (resolvedType == null)
		{
			_logger.LogInformation("No type label found on PR");
			var typeLabels = config.LabelToType is { Count: > 0 } ? string.Join(", ", config.LabelToType.Keys) : "(none configured)";
			var skipHint = skipLabels != null ? $" To skip changelog generation add one of: {skipLabels}." : "";
			collector.EmitError(
				string.Empty,
				$"No matching changelog type label found on this PR. Add one of the following labels: {typeLabels}.{skipHint}"
			);
			var labelTable = ChangelogPrEvaluationService.BuildLabelTable(config.LabelToType);
			var labelKeys = ChangelogPrEvaluationService.BuildLabelKeys(config.LabelToType);
			await Finish(
				"no-label",
				labelTable: labelTable,
				labelKeys: labelKeys,
				productLabelTable: productLabelTable,
				skipLabels: skipLabels,
				areaLabelTable: areaLabelTable
			);
			return false;
		}

		if (resolution.MissingProduct || resolution.MissingArea)
		{
			if (resolution.MissingProduct)
			{
				_logger.LogInformation("No matching product label on PR");
				var productLabels = config.LabelToProducts is { Count: > 0 }
					? string.Join(", ", config.LabelToProducts.Keys)
					: "(none configured)";
				collector.EmitError(
					string.Empty,
					$"No matching product label found on this PR. Add one of the following labels: {productLabels}."
				);
			}

			if (resolution.MissingArea)
			{
				_logger.LogInformation("No matching area label on PR");
				collector.EmitError(string.Empty, AreaResolution.MissingAreaLabelMessage("this PR", config));
			}

			await Finish(
				"no-label",
				productLabelTable: resolution.MissingProduct ? productLabelTable : null,
				skipLabels: skipLabels,
				areaLabelTable: areaLabelTable
			);
			return false;
		}

		_logger.LogInformation("Label validation complete: type={Type}, products={Products}", resolvedType, resolvedProducts);
		var areas = config.LabelToAreas is { Count: > 0 } ? PrInfoProcessor.MapLabelsToAreas(input.PrLabels, config.LabelToAreas) : [];
		await Finish(
			"ok",
			type: resolvedType,
			products: resolvedProducts,
			skipLabels: skipLabels,
			outcome: new ReleaseNoteOutcome
			{
				Included = true,
				Type = resolvedType,
				Products = resolvedProducts,
				Areas = areas.Count > 0 ? string.Join(", ", areas) : null
			}
		);
		return true;

		async Task Finish(
			string status,
			string? type = null,
			string? products = null,
			string? labelTable = null,
			string? labelKeys = null,
			string? productLabelTable = null,
			string? skipLabels = null,
			string? ambiguousTypeLabels = null,
			string? areaLabelTable = null,
			ReleaseNoteOutcome? outcome = null
		)
		{
			_ = await SetOutputs(status, type, products, labelTable, productLabelTable, skipLabels, ambiguousTypeLabels, areaLabelTable);

			if (env?.IsRunningOnCI == true && input.PrNumber > 0)
			{
				var metadata = new GithubDecisionMetadata
				{
					Gate = ValidationGate.Labels,
					PrNumber = input.PrNumber,
					HeadRef = input.HeadRef,
					HeadSha = input.HeadSha,
					Status = status,
					IsFork = input.IsFork,
					CanCommit = input.CanCommit,
					MaintainerCanModify = input.MaintainerCanModify,
					HeadRepo = input.HeadRepo,
					LabelTable = labelKeys ?? labelTable,
					ProductLabelTable = productLabelTable,
					AreaLabelTable = areaLabelTable,
					SkipLabels = skipLabels,
					ConfigFile = input.ConfigFile,
					AmbiguousTypeLabels = ambiguousTypeLabels,
					DefaultBranch = defaultBranch,
					CommentOnSuccess = input.CommentOnSuccess,
					Outcome = input.CommentOnSuccess ? outcome : null
				};
				await _metadataWriter.WriteAsync(collector, metadata, ctx);
			}
		}
	}

	private async Task<bool> SetOutputs(
		string status,
		string? type = null,
		string? products = null,
		string? labelTable = null,
		string? productLabelTable = null,
		string? skipLabels = null,
		string? ambiguousTypeLabels = null,
		string? areaLabelTable = null
	)
	{
		await coreService.SetOutputAsync("status", status);
		if (type != null)
			await coreService.SetOutputAsync("type", OutputSanitizer.SanitizeForOutput(type, OutputSanitizer.TypeMaxLength));
		if (products != null)
			await coreService.SetOutputAsync("products", OutputSanitizer.SanitizeForOutput(products, OutputSanitizer.LabelsMaxLength));
		if (labelTable != null)
			await coreService.SetOutputAsync(
				"label-table",
				OutputSanitizer.SanitizeForOutput(labelTable, OutputSanitizer.LabelTableMaxLength)
			);
		if (productLabelTable != null)
			await coreService.SetOutputAsync(
				"product-label-table",
				OutputSanitizer.SanitizeForOutput(productLabelTable, OutputSanitizer.LabelTableMaxLength)
			);
		if (areaLabelTable != null)
			await coreService.SetOutputAsync(
				"area-label-table",
				OutputSanitizer.SanitizeForOutput(areaLabelTable, OutputSanitizer.LabelTableMaxLength)
			);
		if (skipLabels != null)
			await coreService.SetOutputAsync("skip-labels", OutputSanitizer.SanitizeForOutput(skipLabels, OutputSanitizer.LabelsMaxLength));
		if (ambiguousTypeLabels != null)
			await coreService.SetOutputAsync(
				"ambiguous-type-labels",
				OutputSanitizer.SanitizeForOutput(ambiguousTypeLabels, OutputSanitizer.LabelsMaxLength)
			);
		return true;
	}
}
