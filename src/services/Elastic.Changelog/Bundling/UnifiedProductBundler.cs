// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.ReleaseSchedule;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;
using SharpYaml;

namespace Elastic.Changelog.Bundling;

/// <summary>What happened to one product of <c>release unified bundle</c>.</summary>
public enum ProductBundleOutcome
{
	Bundled,

	/// <summary>The product is not onboarded to changelogs. A warning says why, and the run goes on.</summary>
	Skipped,

	/// <summary>The commit range has no changelog entries. The product released with no notes, and the run goes on.</summary>
	Empty,
	Failed
}

/// <summary>
/// Bundles the release notes of one product for <c>release unified bundle</c>: finds its <c>changelog.yml</c>, takes the
/// first bundle profile, and bundles the commit range. A product that is not onboarded is skipped with a warning, or
/// fails when <c>failWhenNotOnboarded</c> is set. Not onboarded means no <c>changelog.yml</c>, no bundle profile, or no
/// entry pool on the CDN. The bundler itself reports the last one, with its own owner, repo, branch and CDN or local
/// sourcing rules, so an invalid configuration still fails before the pool is looked at.
/// </summary>
public sealed class UnifiedProductBundler(
	ChangelogBundlingService bundleService,
	HttpClient http,
	IFileSystem fileSystem,
	ILogger logger,
	IDiagnosticsCollector collector,
	PreviewProblemLog? problems = null
)
{
	public async Task<ProductBundleOutcome> BundleAsync(
		ProductBundleRange range,
		string outputDirectory,
		string? changelogConfigsDir,
		bool failWhenNotOnboarded,
		Cancel ctx
	)
	{
		var outcome = await BundleCoreAsync(range, outputDirectory, changelogConfigsDir, failWhenNotOnboarded, ctx);

		// A product that wrote nothing leaves no folder behind.
		if (
			outcome is ProductBundleOutcome.Skipped or ProductBundleOutcome.Empty
			&& fileSystem.Directory.Exists(outputDirectory)
			&& !fileSystem.Directory.EnumerateFileSystemEntries(outputDirectory).Any()
		)
			fileSystem.Directory.Delete(outputDirectory);

		return outcome;
	}

	private async Task<ProductBundleOutcome> BundleCoreAsync(
		ProductBundleRange range,
		string outputDirectory,
		string? changelogConfigsDir,
		bool failWhenNotOnboarded,
		Cancel ctx
	)
	{
		var (productId, repoKey, _, _, commitHash) = range;
		var resolver = new ChangelogConfigResolver(http, fileSystem, logger, collector);
		var config = await resolver.ResolveAsync(productId, repoKey, commitHash, changelogConfigsDir, ctx);
		if (config.Failed)
			return ProductBundleOutcome.Failed;

		var changelogYaml = config.Content;
		if (changelogYaml is null)
			return NotOnboarded(
				$"Product '{productId}' (repo: elastic/{repoKey}@{commitHash[..8]}) has no changelog.yml — " +
					"add docs/changelog.yml or changelog.yml to the repository, or provide a prototype in --changelog-configs.",
				failWhenNotOnboarded
			);

		IReadOnlyList<BundleProfileSummary> profiles;
		try
		{
			profiles = ChangelogConfigurationLoader.ReadBundleProfiles(changelogYaml);
		}
		catch (YamlException ex)
		{
			var msg = $"Product '{productId}' changelog.yml is not valid YAML: {ex.Message}";
			logger.LogError("{Message}", msg);
			collector.EmitError(string.Empty, msg);
			return ProductBundleOutcome.Failed;
		}

		if (profiles.Count == 0)
			return NotOnboarded(
				$"Product '{productId}' (repo: elastic/{repoKey}@{commitHash[..8]}) changelog.yml has no bundle.profiles section. " +
					"Add a bundle profile to the changelog.yml to opt into DRA bundling.",
				failWhenNotOnboarded
			);

		var profileName = ChooseProfile(productId, profiles);

		var tempConfig = fileSystem.Path.Combine(outputDirectory, $"changelog-config-{repoKey}-{commitHash[..8]}.yml");
		await fileSystem.File.WriteAllTextAsync(tempConfig, changelogYaml, ctx);

		try
		{
			string? poolMissing = null;
			var emptyRange = false;
			var arguments = UnifiedBundleArguments.Create(range, profileName, tempConfig, outputDirectory) with
			{
				OnPoolMissing = failWhenNotOnboarded ? null : message => poolMissing = message,
				OnEmptyRange = () => emptyRange = true,
				// The start is the previous release's manifest commit, usually on another branch than the end.
				DivergenceIsExpected = true,
				TolerateMissingLabels = problems is not null,
				OnPullRequestProblem = problems is null ? null : problem => problems.Add(range.ProductId, range.Version, problem)
			};

			var success = await bundleService.BundleChangelogs(collector, arguments, ctx);
			if (poolMissing is not null)
				return NotOnboarded(
					$"Product '{productId}' (repo: elastic/{repoKey}): {poolMissing} Onboard the repository to the changelog workflow so its entries are uploaded.",
					fail: false
				);

			if (emptyRange)
				return ProductBundleOutcome.Empty;

			return success ? ProductBundleOutcome.Bundled : ProductBundleOutcome.Failed;
		}
		finally
		{
			fileSystem.File.Delete(tempConfig);
		}
	}

	/// <summary>
	/// The profile that bundles <paramref name="productId"/>. A <c>changelog.yml</c> with profiles for several products, such as
	/// a stack release next to a serverless one, names the right one by its <c>product</c>. When none or several match, the first
	/// profile is used and the choice is logged.
	/// </summary>
	private string ChooseProfile(string productId, IReadOnlyList<BundleProfileSummary> profiles)
	{
		if (profiles.Count == 1)
			return profiles[0].Name;

		var matching = profiles.Where(p => string.Equals(p.Product, productId, StringComparison.OrdinalIgnoreCase)).ToList();
		if (matching.Count == 1)
			return matching[0].Name;

		var first = profiles[0].Name;
		logger.LogWarning(
			"'{Product}' changelog.yml has {Count} profiles and {Matching} of them bundle that product; using the first: '{Profile}'",
			productId,
			profiles.Count,
			matching.Count,
			first
		);
		return first;
	}

	private ProductBundleOutcome NotOnboarded(string message, bool fail)
	{
		if (!fail)
		{
			logger.LogWarning("{Message} Skipping it.", message);
			return ProductBundleOutcome.Skipped;
		}

		logger.LogError("{Message}", message);
		collector.EmitError(string.Empty, message);
		return ProductBundleOutcome.Failed;
	}
}
