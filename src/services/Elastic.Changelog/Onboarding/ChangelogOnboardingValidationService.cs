// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Onboarding;

/// <summary>Arguments for validating release-notes onboarding.</summary>
public record ValidateOnboardingArguments
{
	/// <summary>GitHub owner (org) the product repositories live under.</summary>
	public string Owner { get; init; } = "elastic";

	/// <summary>
	/// Product ids to validate. When empty, every <c>dra</c> and <c>on-release</c> product is validated.
	/// A pull request that registers a product passes only the products it adds or changes.
	/// </summary>
	public IReadOnlyCollection<string> Products { get; init; } = [];
}

/// <summary>
/// Validates that every product registered with <c>features.release-notes: prestage</c> or
/// <c>on-release</c> in <c>products.yml</c> has the required onboarding files in its repository.
/// A product without them would silently be skipped or fail at bundle time.
/// </summary>
public class ChangelogOnboardingValidationService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	GitHubApiTransport? transport = null
) : IService
{
	/// <summary>
	/// Workflow files a repository must carry, for both the <c>dra</c> and <c>on-release</c> paths: the
	/// <c>release-notes.yml</c> caller of the shared docs-actions workflow. The caller workflows that docs-actions
	/// documents as optional (<c>release-notes-comments.yml</c>, <c>release-notes-changelog-file.yml</c>) are not required.
	/// </summary>
	internal static readonly string[] RequiredWorkflows = [".github/workflows/release-notes.yml"];

	/// <summary>Accepted changelog configuration locations, in discovery order.</summary>
	internal static readonly string[] ChangelogConfigCandidates = ["docs/changelog.yml", "changelog.yml"];

	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogOnboardingValidationService>();
	private readonly GitHubApiTransport _transport = transport ?? new GitHubApiTransport();

	public async Task<bool> ValidateOnboardingAsync(IDiagnosticsCollector collector, ValidateOnboardingArguments args, Cancel ctx)
	{
		var managedProducts = configurationContext
			.Catalog
			.Products
			.Products
			.Values
			.Where(p => p.Features.ReleaseNotes is ReleaseNotesPath.DailyReleasableArtifacts or ReleaseNotesPath.OnRelease)
			.OrderBy(p => p.Id, StringComparer.Ordinal)
			.ToList();

		if (args.Products.Count > 0)
		{
			var unknown = args
				.Products
				.Where(id => !configurationContext.Catalog.Products.Products.ContainsKey(id))
				.Order(StringComparer.Ordinal)
				.ToList();
			foreach (var id in unknown)
				collector.EmitError(string.Empty, $"Product '{id}' is not defined in products.yml.");
			if (unknown.Count > 0)
				return false;

			managedProducts = managedProducts.Where(p => args.Products.Contains(p.Id, StringComparer.Ordinal)).ToList();
			if (managedProducts.Count == 0)
			{
				_logger.LogInformation(
					"None of the requested products declares 'features.release-notes: dra' or 'on-release'; nothing to validate."
				);
				return true;
			}
		}

		if (managedProducts.Count == 0)
		{
			_logger.LogInformation(
				"No products declare 'features.release-notes: dra' or 'on-release' in products.yml; nothing to validate."
			);
			return true;
		}

		_logger.LogInformation("Validating release-notes onboarding for {Count} product(s)", managedProducts.Count);

		// A full run checks only the repositories that have a changelog config: most registered products have never
		// onboarded, and a probe of each of them reports noise. Naming products with --products checks them in full,
		// so a pull request that registers a product still fails when its repository has no config.
		var onlyWithConfig = args.Products.Count == 0;

		var valid = true;
		foreach (var product in managedProducts)
		{
			ctx.ThrowIfCancellationRequested();
			var repo = product.Repository ?? product.Id;

			if (onlyWithConfig)
			{
				var hasConfig = await HasChangelogConfigAsync(collector, args.Owner, repo, ctx);
				if (hasConfig == null)
				{
					valid = false;
					continue;
				}

				if (hasConfig == false)
				{
					_logger.LogInformation(
						"Product '{ProductId}' ({Owner}/{Repo}): no changelog config, skipped. Name it with --products to check it anyway",
						product.Id,
						args.Owner,
						repo
					);
					continue;
				}
			}

			if (!await ValidateProduct(collector, product.Id, product.Features.ReleaseNotes, args.Owner, repo, ctx))
				valid = false;
		}

		return valid;
	}

	/// <summary>Whether the repository holds a changelog config. Returns null after emitting an error when the probe fails.</summary>
	private async Task<bool?> HasChangelogConfigAsync(IDiagnosticsCollector collector, string owner, string repo, Cancel ctx)
	{
		foreach (var candidate in ChangelogConfigCandidates)
		{
			var exists = await FileExistsAsync(collector, owner, repo, candidate, ctx);
			if (exists == null)
				return null;
			if (exists == true)
				return true;
		}

		return false;
	}

	private async Task<bool> ValidateProduct(
		IDiagnosticsCollector collector,
		string productId,
		ReleaseNotesPath path,
		string owner,
		string repo,
		Cancel ctx
	)
	{
		var missing = new List<string>();

		foreach (var workflow in RequiredWorkflows)
		{
			var exists = await FileExistsAsync(collector, owner, repo, workflow, ctx);
			if (exists == null)
				return false;
			if (exists == false)
				missing.Add(workflow);
		}

		var hasConfig = await HasChangelogConfigAsync(collector, owner, repo, ctx);
		if (hasConfig == null)
			return false;

		if (hasConfig == false)
			missing.Add(string.Join(" or ", ChangelogConfigCandidates));

		if (missing.Count > 0)
		{
			var pathLabel = path == ReleaseNotesPath.DailyReleasableArtifacts ? "dra" : "on-release";
			collector.EmitError(
				string.Empty,
				$"Product '{productId}' declares 'features.release-notes: {pathLabel}' but {owner}/{repo} is missing required onboarding file(s): {string.Join(", ", missing)}. " +
					"See the release-notes onboarding documentation, or change the product's release-notes path in products.yml."
			);
			return false;
		}

		_logger.LogInformation("Product '{ProductId}' ({Owner}/{Repo}): {Path} onboarding files present", productId, owner, repo, path);
		return true;
	}

	/// <summary>
	/// Probes a repository path via the GitHub contents API. Returns null after emitting an error
	/// for any response other than found/not-found — an unreadable repo (bad credentials, rate
	/// limiting) must fail the validation run rather than pass it vacuously.
	/// </summary>
	private async Task<bool?> FileExistsAsync(IDiagnosticsCollector collector, string owner, string repo, string path, Cancel ctx)
	{
		var url = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/contents/{path}";
		using var response = await _transport.GetAsync(url, ctx);
		if (response.StatusCode == HttpStatusCode.OK)
			return true;
		if (response.StatusCode == HttpStatusCode.NotFound)
			return false;

		collector.EmitError(
			string.Empty,
			$"Could not probe {owner}/{repo} for '{path}': {(int)response.StatusCode} {response.ReasonPhrase}. " +
				"Ensure GITHUB_TOKEN is set and can read the repository."
		);
		return null;
	}
}
