// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text.Json.Serialization.Metadata;
using Actions.Core;
using Actions.Core.Services;
using Actions.Core.Summaries;
using Elastic.Changelog.Creation;
using Elastic.Documentation;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// What the steps of <c>changelog ci changelog-file generate</c> hand to each other: the outputs of the pull request
/// evaluation, and whether the entry was generated.
/// </summary>
public sealed class ChangelogFileGenerateState
{
	public required EvaluatePrArguments Evaluate { get; init; }
	public required CreateChangelogArguments Create { get; init; }
	public required PrepareArtifactArguments Prepare { get; init; }

	/// <summary>The outputs that the evaluation set, by name.</summary>
	public Dictionary<string, string> Outputs { get; } = [];

	/// <summary>One of <c>success</c>, <c>failure</c> or <c>skipped</c>, as <c>changelog ci changelog-file generate</c> reports it to the packaging step.</summary>
	public string GenerateOutcome { get; set; } = "skipped";

	public bool ShouldGenerate => Outputs.TryGetValue("should-generate", out var value) && value == "true";

	public PrepareArtifactArguments PrepareWithOutputs() =>
		Prepare with
		{
			EvaluateStatus = Outputs.GetValueOrDefault("status", Prepare.EvaluateStatus),
			GenerateOutcome = GenerateOutcome,
			LabelTable = Outputs.GetValueOrDefault("label-table"),
			ProductLabelTable = Outputs.GetValueOrDefault("product-label-table"),
			SkipLabels = Outputs.GetValueOrDefault("skip-labels"),
			ExistingChangelogFilename = Outputs.GetValueOrDefault("existing-changelog-filename")
		};
}

/// <summary>
/// Gives the entry creation the values that the pull request evaluation produced, under the <c>CHANGELOG_*</c> names
/// that <see cref="ChangelogCreationService"/> reads in CI. The reads happen after the evaluation ran, so the values are looked up on demand.
/// </summary>
public sealed class ChangelogOutputsEnvironment(
	IEnvironmentVariables inner,
	IReadOnlyDictionary<string, string> outputs,
	int prNumber,
	string owner,
	string repo
) : IEnvironmentVariables
{
	public bool IsRunningOnCI => inner.IsRunningOnCI;

	public string? GetEnvironmentVariable(string name) => name switch
	{
		"CHANGELOG_PR_NUMBER" => prNumber.ToString(CultureInfo.InvariantCulture),
		"CHANGELOG_TITLE" => Output("title"),
		"CHANGELOG_DESCRIPTION" => Output("description"),
		"CHANGELOG_IMPACT" => Output("impact"),
		"CHANGELOG_ACTION" => Output("action"),
		"CHANGELOG_ENTRY_IMPACT" => Output("entry-impact"),
		"CHANGELOG_ENTRY_ACTION" => Output("entry-action"),
		"CHANGELOG_TYPE" => Output("type"),
		"CHANGELOG_PRODUCTS" => Output("products"),
		"CHANGELOG_OWNER" => owner,
		"CHANGELOG_REPO" => repo,
		_ => inner.GetEnvironmentVariable(name)
	};

	private string Output(string key) => outputs.GetValueOrDefault(key, string.Empty);
}

/// <summary>Passes everything to <paramref name="inner"/> and remembers the outputs that are set.</summary>
#pragma warning disable IDE0060 // Remove unused parameter: the interface requires it
public sealed class CapturingCoreService(ICoreService inner, IDictionary<string, string> captured) : ICoreService
{
	public string GetInput(string name, InputOptions? options) => inner.GetInput(name, options);
	public string[] GetMultilineInput(string name, InputOptions? options = null) => inner.GetMultilineInput(name, options);
	public bool GetBoolInput(string name, InputOptions? options = null) => inner.GetBoolInput(name, options);

	public ValueTask SetOutputAsync<T>(string name, T value, JsonTypeInfo<T>? typeInfo = null)
	{
		captured[name] = value switch
		{
			string text => text,
			bool flag => flag ? "true" : "false",
			null => string.Empty,
			_ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
		};
		return inner.SetOutputAsync(name, value, typeInfo);
	}

	public ValueTask ExportVariableAsync(string name, string value) => inner.ExportVariableAsync(name, value);
	public void SetSecret(string secret) => inner.SetSecret(secret);
	public ValueTask AddPathAsync(string inputPath) => inner.AddPathAsync(inputPath);
	public void SetFailed(string message) => inner.SetFailed(message);
	public void SetCommandEcho(bool enabled) => inner.SetCommandEcho(enabled);
	public void WriteDebug(string message) => inner.WriteDebug(message);
	public void WriteError(string message, AnnotationProperties? properties = null) => inner.WriteError(message, properties);
	public void WriteWarning(string message, AnnotationProperties? properties = null) => inner.WriteWarning(message, properties);
	public void WriteNotice(string message, AnnotationProperties? properties = null) => inner.WriteNotice(message, properties);
	public void WriteInfo(string message) => inner.WriteInfo(message);
	public void StartGroup(string name) => inner.StartGroup(name);
	public void EndGroup() => inner.EndGroup();
	public ValueTask<T> GroupAsync<T>(string name, Func<ValueTask<T>> action) => inner.GroupAsync(name, action);
	public ValueTask SaveStateAsync<T>(string name, T value, JsonTypeInfo<T>? typeInfo = null) =>
		inner.SaveStateAsync(name, value, typeInfo);
	public string GetState(string name) => inner.GetState(name);
	public Summary Summary => inner.Summary;
	public bool IsDebug => inner.IsDebug;
}
#pragma warning restore IDE0060
