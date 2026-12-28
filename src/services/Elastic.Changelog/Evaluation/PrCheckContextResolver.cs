// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Changelog.GitHub;
using Elastic.Documentation;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Changelog.Evaluation;

/// <summary>Values the caller passed on the command line. A null value means "not passed".</summary>
public sealed record PrCheckOverrides
{
	public string? Title { get; init; }
	public string[]? Labels { get; init; }
	public string? HeadRef { get; init; }
	public string? HeadSha { get; init; }
	public string? HeadRepo { get; init; }
	public bool? IsFork { get; init; }
	public bool? CanCommit { get; init; }
	public bool? MaintainerCanModify { get; init; }
}

/// <summary>Everything the pull request checks need to know about the pull request.</summary>
public sealed record PrCheckContext
{
	public required int PrNumber { get; init; }

	/// <summary>False when no source (option, event payload or GitHub) supplied the labels, so the label check cannot run.</summary>
	public required bool LabelsKnown { get; init; }
	public required string[] Labels { get; init; }
	public required string Title { get; init; }
	public string? Body { get; init; }
	public required string HeadRef { get; init; }
	public required string HeadSha { get; init; }
	public string? HeadRepo { get; init; }
	public required bool IsFork { get; init; }
	public required bool CanCommit { get; init; }
	public required bool MaintainerCanModify { get; init; }
	public string? EventAction { get; init; }
	public bool TitleChanged { get; init; }
	public bool BodyChanged { get; init; }
}

/// <summary>
/// Fills in what <c>changelog validate</c> needs about a pull request. An option wins over the
/// <c>pull_request</c> event payload that GitHub Actions provides, and the payload wins over a GitHub API call.
/// </summary>
public class PrCheckContextResolver(IGitHubPrService prService, IEnvironmentVariables environmentVariables, IFileSystem fileSystem)
{
	public async Task<PrCheckContext> ResolveAsync(
		IDiagnosticsCollector collector,
		int prNumber,
		string owner,
		string repo,
		PrCheckOverrides overrides,
		Cancel ctx
	)
	{
		var read = GithubPullRequestEvent.TryRead(fileSystem, environmentVariables.GetEnvironmentVariable("GITHUB_EVENT_PATH"));
		var payload = read switch
		{
			// An event for another pull request is not this one's payload.
			Loaded<GithubPullRequestEvent> loaded => loaded.Value.Number == prNumber ? loaded.Value : null,
			Missing => null,
			// The API stands in, because an event of another kind (workflow_dispatch, workflow_run) is valid and holds no pull request. The warning says so.
			Unreadable<GithubPullRequestEvent> unreadable => WarnAndFallBack(collector, unreadable)
		};

		var api = payload is null && NeedsApi(overrides)
			? await prService.FetchPrInfoAsync(prNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), owner, repo, ctx)
			: null;

		var labels = overrides.Labels ?? payload?.Labels ?? api?.Labels.ToArray();
		var isFork = overrides.IsFork ?? payload?.IsFork ?? api?.IsFork ?? false;
		var maintainerCanModify = overrides.MaintainerCanModify ?? payload?.MaintainerCanModify ?? false;

		return new PrCheckContext
		{
			PrNumber = prNumber,
			LabelsKnown = labels is not null,
			Labels = labels ?? [],
			Title = overrides.Title ?? payload?.Title ?? api?.Title ?? string.Empty,
			Body = payload?.Body ?? api?.Body,
			HeadRef = overrides.HeadRef ?? payload?.HeadRef ?? api?.HeadRef ?? string.Empty,
			HeadSha = overrides.HeadSha ?? payload?.HeadSha ?? api?.HeadSha ?? string.Empty,
			HeadRepo = overrides.HeadRepo ?? payload?.HeadRepo,
			IsFork = isFork,
			CanCommit = overrides.CanCommit ?? !(isFork && !maintainerCanModify),
			MaintainerCanModify = maintainerCanModify,
			EventAction = payload?.Action,
			TitleChanged = payload?.TitleChanged ?? false,
			BodyChanged = payload?.BodyChanged ?? false
		};
	}

	private static GithubPullRequestEvent? WarnAndFallBack(IDiagnosticsCollector collector, Unreadable<GithubPullRequestEvent> unreadable)
	{
		foreach (var finding in unreadable.Findings)
			collector.EmitWarning(
				finding.File,
				$"The GitHub event file cannot be used: {finding.Message} Reading the pull request from the GitHub API instead."
			);
		return null;
	}

	private static bool NeedsApi(PrCheckOverrides overrides) =>
		overrides.Labels is null || overrides.HeadRef is null || overrides.HeadSha is null || overrides.Title is null;
}
