// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.ComponentModel.DataAnnotations;
using System.IO.Abstractions;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Actions.Core.Services;
using Documentation.Builder.Arguments;
using Elastic.Changelog;
using Elastic.Changelog.AllowlistIdentity;
using Elastic.Changelog.Backfill;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.Caching;
using Elastic.Changelog.Creation;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.GithubRelease;
using Elastic.Changelog.Onboarding;
using Elastic.Changelog.Rendering;
using Elastic.Changelog.Uploading;
using Elastic.Changelog.Utilities;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;
using Nullean.Argh;
using Nullean.Argh.Documentation;

namespace Documentation.Builder.Commands;

/// <summary>Maintainer commands: product onboarding validation and backfill.</summary>
internal sealed class ChangelogAdminCommands(
	ILoggerFactory logFactory,
	IDiagnosticsCollector collector,
	IConfigurationContext configurationContext
) : ChangelogCommandBase
{
	/// <summary>Validate that every product registered with <c>features.release-notes: dra</c> or <c>on-release</c> has the required onboarding files in its repository.</summary>
	/// <remarks>
	/// Probes each DRA or on-release product's repository (resolved from <c>products.yml</c>: the product key
	/// or its <c>repository:</c> override) via the GitHub contents API for the changelog
	/// configuration (<c>docs/changelog.yml</c> or <c>changelog.yml</c>) and the
	/// <c>release-notes.yml</c> workflow. Exits non-zero when anything is missing, so CI can
	/// gate on registration drift. Set <c>GITHUB_TOKEN</c> to probe private repositories.
	/// </remarks>
	/// <param name="owner">GitHub owner (org) the product repositories live under.</param>
	/// <param name="products">Comma-separated product ids to validate. Defaults to every <c>dra</c> and <c>on-release</c> product. A pull request that registers a product passes the products it adds or changes.</param>
	/// <param name="ct">Cancellation token</param>
	[NoOptionsInjection]
	public async Task<int> ValidateOnboarding([Argument] string? products = null, string owner = "elastic", CancellationToken ct = default)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);
		var service = new ChangelogOnboardingValidationService(logFactory, configurationContext);
		var ids = (products ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		var args = new ValidateOnboardingArguments { Owner = owner, Products = ids };
		serviceInvoker.AddCommand(service, args, static async (s, c, state, ct) => await s.ValidateOnboardingAsync(c, state, ct));
		return await serviceInvoker.InvokeAsync(ctx);
	}

	/// <summary>Backfill changelog entries, notes, and bundles from published release-notes pages.</summary>
	/// <remarks>
	/// <para>Fetches every product's release-notes Markdown — either from the published elastic.co site page
	/// or from a pinned raw.githubusercontent.com ref for products whose published page is an empty
	/// &lt;changelog&gt; stub — parses it into typed bundle YAML, and writes all output to
	/// <c>--output</c> (default: <c>.artifacts/release-notes-backfill/</c>). Nothing is written to S3;
	/// use <c>changelog ci upload bundle --directory &lt;product&gt;/changelog/bundles</c> to publish.</para>
	/// <para>The scope table (<c>BackfillScope.All</c>) covers 38 products (37 site-source + 1 repo-source); use <c>--products</c> to narrow
	/// a run. Entries without a PR reference are emitted as <c>note-*.yaml</c> files. Sourced from a
	/// prototype (<c>scripts/scrape-release-notes.py</c>, 2026-08-25).</para>
	/// </remarks>
	/// <param name="products">Restrict the run to specific product ids (comma-separated or repeated). Defaults to every product in the scope table.</param>
	/// <param name="versions">Restrict the run to specific versions (comma-separated or repeated).</param>
	/// <param name="output">Output directory. Defaults to <c>.artifacts/release-notes-backfill/</c> under the checkout root.</param>
	/// <param name="concurrency">Maximum number of pages fetched concurrently (1–16, default 4).</param>
	/// <param name="dryRun">Fetch and parse every page but write nothing to disk.</param>
	/// <param name="ct">Cancellation token</param>
	[NoOptionsInjection]
	public async Task<int> Backfill(
		string[]? products = null,
		string[]? versions = null,
		string? output = null,
		int concurrency = 4,
		[DryRun] bool dryRun = false,
		CancellationToken ct = default
	)
	{
		var ctx = ct;
		await using var serviceInvoker = new ServiceInvoker(collector);

		var checkout = Paths.WorkingDirectoryRoot;
		var resolved = string.IsNullOrWhiteSpace(output)
			? Path.Join(checkout.FullName, ".artifacts", "release-notes-backfill")
			: Path.GetFullPath(output);

		var physical = new System.IO.Abstractions.FileSystem();
		var fs = new CheckoutsFileSystem(physical.DirectoryInfo.New(checkout.FullName), physical.DirectoryInfo.New(resolved)).Write;

		var service = new ChangelogBackfillService(logFactory, fs);
		var args = new BackfillArguments
		{
			Products = ExpandCommaSeparated(products),
			Versions = ExpandCommaSeparated(versions),
			Output = resolved,
			Concurrency = concurrency,
			DryRun = dryRun
		};

		serviceInvoker.AddCommand(service, args, static async (s, c, state, ct) => await s.Backfill(c, state, ct));
		return await serviceInvoker.InvokeAsync(ctx);
	}
}
