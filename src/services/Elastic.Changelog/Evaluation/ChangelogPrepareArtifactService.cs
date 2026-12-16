// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text;
using System.Text.Json;
using Actions.Core.Services;
using Elastic.Changelog.Utilities;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Evaluation;

/// <summary>Service implementing changelog ci changelog-file generate.</summary>
public class ChangelogPrepareArtifactService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	ICoreService coreService,
	IRunnerTempFileSystem fileSystem
) : IService
{
	/// <summary>
	/// UTF-8 encoding without BOM for writing YAML files.
	/// </summary>
	private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogPrepareArtifactService>();
	private readonly IRunnerTempFileSystem _fileSystem = fileSystem;
	private readonly ChangelogConfigurationLoader _configLoader = new(logFactory, configurationContext, fileSystem);

	public async Task<bool> PrepareArtifact(IDiagnosticsCollector collector, PrepareArtifactArguments input, Cancel ctx)
	{
		var status = ResolveStatus(input.EvaluateStatus, input.GenerateOutcome);
		_logger.LogInformation(
			"Resolved artifact status: {Status} (evaluate={Evaluate}, generate={Generate})",
			status,
			input.EvaluateStatus,
			input.GenerateOutcome
		);

		_ = _fileSystem.Directory.CreateDirectory(input.OutputDir);

		string? changelogFilename = null;
		if (status == PrEvaluationResult.Success)
		{
			var sourceYaml = FindStagingYaml(input.StagingDir);

			if (sourceYaml != null)
			{
				// Treat empty as unset: CLI parsers (e.g. Argh) forward `--flag ""`
				// as the empty string instead of null. An empty filename here would
				// make Path.Combine(OutputDir, "") collapse to OutputDir itself and
				// turn the artifact write into a write against the directory path,
				// which fails with EACCES on Linux.
				var hasExistingFilename = !string.IsNullOrEmpty(input.ExistingChangelogFilename);
				changelogFilename = hasExistingFilename
					? _fileSystem.Path.GetFileName(input.ExistingChangelogFilename!)
					: _fileSystem.Path.GetFileName(sourceYaml);

				if (hasExistingFilename)
					_logger.LogInformation("Reusing existing filename {Filename} for stable path on branch", changelogFilename);

				var destYaml = _fileSystem.Path.Combine(input.OutputDir, changelogFilename);
				// Read YAML, normalize to remove any BOM, then write UTF-8 bytes without BOM (avoids provider-specific WriteAllText preamble behavior).
				var yamlContent = await _fileSystem.File.ReadAllTextAsync(sourceYaml, ctx);
				var normalizedContent = ChangelogUtf8Normalization.StripLeadingUtf8BomChar(yamlContent);
				await _fileSystem.File.WriteAllTextAsync(destYaml, normalizedContent, Utf8NoBom, ctx);
				_logger.LogInformation("Normalized and copied changelog YAML: {Source} → {Dest}", sourceYaml, destYaml);
			}
			else
			{
				collector.EmitError(input.StagingDir, "No generated changelog YAML found in staging directory");
				status = PrEvaluationResult.Error;
			}
		}

		// Unreadable means the configuration is invalid and its errors are already reported: no metadata from default rules.
		if (
			await _configLoader.LoadChangelogConfiguration(collector, input.Config, ctx) is not Loaded<ChangelogConfiguration>
			{
				Value: var config
			}
		)
			return false;

		var createRules = config.Rules?.Create;
		var changelogDir = config.Bundle?.Directory ?? "docs/changelog";

		var statusString = status.ToStringFast(true);
		// Null-coalesce the nullable bool inputs into the metadata's concrete
		// `bool` fields. Treating "unspecified" as `false` keeps downstream
		// consumers (apply step) failing closed: an unrecognised or omitted
		// CLI flag never grants commit permission.
		var metadata = new GithubDecisionMetadata
		{
			PrNumber = input.PrNumber,
			HeadRef = input.HeadRef,
			HeadSha = input.HeadSha,
			Status = statusString,
			IsFork = input.IsFork ?? false,
			HeadRepo = input.HeadRepo,
			CanCommit = input.CanCommit ?? false,
			MaintainerCanModify = input.MaintainerCanModify ?? false,
			LabelTable = input.LabelTable,
			ProductLabelTable = input.ProductLabelTable,
			SkipLabels = input.SkipLabels,
			ConfigFile = input.Config,
			ChangelogDir = changelogDir,
			ChangelogFilename = changelogFilename,
			CreateRules = createRules
		};

		var metadataPath = _fileSystem.Path.Combine(input.OutputDir, "metadata.json");
		var json = JsonSerializer.Serialize(metadata, GithubDecisionMetadataJsonContext.Default.GithubDecisionMetadata);
		await _fileSystem.File.WriteAllTextAsync(metadataPath, json, ctx);
		_logger.LogInformation("Wrote artifact metadata to {Path}", metadataPath);

		await coreService.SetOutputAsync("status", statusString);

		return true;
	}

	private string? FindStagingYaml(string stagingDir)
	{
		if (!_fileSystem.Directory.Exists(stagingDir))
			return null;

		var yamlFiles = _fileSystem.Directory.GetFiles(stagingDir, "*.yaml");
		if (yamlFiles.Length == 0)
			return null;

		if (yamlFiles.Length > 1)
		{
			_logger.LogError("Multiple YAML files found in staging directory: {Files}", string.Join(", ", yamlFiles));
			return null;
		}

		return yamlFiles[0];
	}

	internal static PrEvaluationResult ResolveStatus(string evaluateStatus, string generateOutcome)
	{
		if (string.Equals(evaluateStatus, ChangelogPrEvaluationService.ProceedStatus, StringComparison.OrdinalIgnoreCase))
		{
			return generateOutcome.Equals("success", StringComparison.OrdinalIgnoreCase)
				? PrEvaluationResult.Success
				: PrEvaluationResult.Error;
		}

		return PrEvaluationResultExtensions.TryParse(evaluateStatus, out var parsed, ignoreCase: true, allowMatchingMetadataAttribute: true)
			? parsed
			: PrEvaluationResult.Error;
	}
}
