// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Codex;

internal static class CodexConfigurationLoader
{
	/// <summary>
	/// Loads a <see cref="CodexConfiguration"/> and its required <c>environment</c> field from <paramref name="configFile"/>
	/// (<see cref="PublishedCodexConfiguration"/>, whose <c>Configuration.Environment</c> is set). A file that is missing, cannot be
	/// read or holds any error is <see cref="Unreadable{T}"/>. Report the findings with <see cref="ReportGlobally{T}"/>.
	/// </summary>
	internal static LoadResult<PublishedCodexConfiguration> LoadForPublish(IFileInfo configFile, string originalPath) =>
		Load(configFile, originalPath, CodexSiteLoader.LoadForPublish);

	/// <summary>
	/// Loads a <see cref="CodexConfiguration"/> without requiring the <c>environment</c> field.
	/// Use for commands that resolve the environment from other sources (CLI argument, env var).
	/// </summary>
	internal static LoadResult<CodexConfiguration> Load(IFileInfo configFile, string originalPath) =>
		Load(configFile, originalPath, CodexSiteLoader.Load);

	/// <summary>
	/// Writes the findings of a codex load. Errors are global (no file), as the codex commands have always reported them;
	/// the rest are written as found. Returns <paramref name="result"/> so the caller matches on the case.
	/// </summary>
	internal static LoadResult<T> ReportGlobally<T>(this LoadResult<T> result, IDiagnosticsCollector collector) where T : class
	{
		foreach (var finding in result.Findings())
		{
			if (finding.Severity == Severity.Error)
				collector.EmitGlobalError(finding.Message);
			else
				collector.Write(finding);
		}
		return result;
	}

	private static LoadResult<T> Load<T>(
		IFileInfo configFile,
		string originalPath,
		Func<string, string, LoadResult<T>> load
	) where T : class
	{
		string text;
		try
		{
			if (!configFile.Exists)
				return Failed<T>($"Codex configuration file not found: {originalPath}");

			using var reader = configFile.OpenText();
			text = reader.ReadToEnd();
		}
		catch (Exception ex)
		{
			return Failed<T>($"Failed to read codex configuration '{originalPath}': {ex.Message}", ex);
		}

		var result = load(text, originalPath);
		// A load that holds any error is a failure, even when it produced a record: the codex commands stop on it.
		return result is Loaded<T> && !result.HasErrors() ? result : new Unreadable<T>(result.Findings());
	}

	// Same text as IDiagnosticsCollector.EmitGlobalError(message, exception) writes.
	private static LoadResult<T> Failed<T>(string message, Exception? exception = null) where T : class =>
		new Unreadable<T>([
			new Diagnostic
			{
				Severity = Severity.Error,
				File = string.Empty,
				Message = message + (exception != null ? Environment.NewLine + exception : string.Empty) +
					(exception?.InnerException != null ? Environment.NewLine + exception.InnerException : string.Empty)
			}
		]);
}
