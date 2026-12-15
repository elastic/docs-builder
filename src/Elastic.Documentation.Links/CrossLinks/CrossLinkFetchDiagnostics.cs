// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Links.CrossLinks;

public static class CrossLinkFetchDiagnostics
{
	private const string CodexLinkIndexUrl = "https://github.com/elastic/codex-link-index";

	/// <summary>
	/// Emits one summary for the repositories whose link index could not be fetched. Call it after the build:
	/// it is an error when a page linked to one of them, and a warning when none did.
	/// </summary>
	public static void EmitFetchFailures(IDiagnosticsCollector collector, string configurationPath, CrossLinkResolver resolver) =>
		Emit(collector, configurationPath, resolver.CrossLinks, resolver.UnvalidatedRepositories);

	/// <summary>
	/// Emits the summary as a warning when the links are rendered on demand and no build says which ones a page uses.
	/// </summary>
	public static void EmitFetchFailureWarning(IDiagnosticsCollector collector, string configurationPath, FetchedCrossLinks crossLinks) =>
		Emit(collector, configurationPath, crossLinks, linkedRepositories: null);

	/// <summary>
	/// Reports what the rules found in the link manifests and registries a fetch read. They are hints and never anything stronger: the files belong to other
	/// repositories, so a consumer cannot fix them and they must not fail a <c>--strict</c> build.
	/// </summary>
	/// <param name="collector">Where the hints go.</param>
	/// <param name="crossLinks">The fetch whose files were checked.</param>
	/// <param name="alreadyEmitted">Shared by fetches of one run so a file read by several is reported once; null for a single fetch.</param>
	public static void EmitLinkHints(IDiagnosticsCollector collector, FetchedCrossLinks crossLinks, ISet<string>? alreadyEmitted = null)
	{
		foreach (var hint in crossLinks.LinkHints)
		{
			if (alreadyEmitted is null || alreadyEmitted.Add($"{hint.File}|{hint.RuleId}|{hint.Message}"))
				collector.Write(hint with { Severity = Severity.Hint });
		}
	}

	private static void Emit(
		IDiagnosticsCollector collector,
		string configurationPath,
		FetchedCrossLinks crossLinks,
		IReadOnlyCollection<string>? linkedRepositories
	)
	{
		if (crossLinks.FetchFailures.Count == 0)
			return;

		var summary = FormatSummary(crossLinks, linkedRepositories);
		if (linkedRepositories is { Count: > 0 })
			collector.EmitError(configurationPath, summary);
		else
			collector.EmitWarning(configurationPath, summary);
	}

	private static string FormatSummary(FetchedCrossLinks crossLinks, IReadOnlyCollection<string>? linkedRepositories)
	{
		var fetchFailures = crossLinks.FetchFailures;
		var repositories = fetchFailures.Keys.Order(StringComparer.Ordinal).ToArray();
		// A repository the codex reader did not serve was fetched from the public index, so a failure there is not the private index.
		var isCodexFailure = fetchFailures.All(
			failure => failure.Value is RegistryUnavailable && crossLinks.CodexRepositories?.Contains(failure.Key) == true
		);
		var distinctReasons = fetchFailures.Values.Select(failure => failure.Reason).Distinct(StringComparer.Ordinal).ToArray();
		var heading = isCodexFailure && distinctReasons.Length == 1
			? $"Could not fetch the Elastic Internal Docs link index from {CodexLinkIndexUrl}."
			: $"Could not fetch cross-link index data for: {string.Join(", ", repositories)}.";
		var details = distinctReasons.Length == 1
			? distinctReasons[0]
			: string.Join(Environment.NewLine, repositories.Select(repository => $"{repository}: {fetchFailures[repository].Reason}"));
		var validation = linkedRepositories switch
		{
			null => $"Cross-links to {JoinRepositories(repositories)} are not validated.",
			{ Count: 0 } => $"No page links to {JoinRepositories(repositories)}, so no cross-link went unvalidated.",
			_ => $"Cross-links to {JoinRepositories(linkedRepositories)} were not validated."
		};

		return $"{heading}{Environment.NewLine}{Environment.NewLine}{details}{Environment.NewLine}{Environment.NewLine}{validation}";
	}

	private static string JoinRepositories(IEnumerable<string> repositories) => string.Join(", ", repositories);
}
