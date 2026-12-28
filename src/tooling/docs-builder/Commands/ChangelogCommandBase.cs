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

/// <summary>Shared helpers of the changelog and release command classes.</summary>
internal abstract class ChangelogCommandBase
{
	internal ChangelogFileSystem FileSystem { get; init; } = ChangelogFileSystem.FromWorkingDirectory();

	/// <summary>
	/// Ends a command whose changelog.yml did not load. The loader has already reported why (file and reason), so this only
	/// drains the diagnostics and returns the failure exit code. Nothing is written or deleted on the strength of an invalid configuration.
	/// </summary>
	protected static async Task<int> StopOnInvalidConfigurationAsync(IDiagnosticsCollector collector, CancellationToken ctx)
	{
		_ = collector.StartAsync(ctx);
		await collector.WaitForDrain();
		await collector.StopAsync(ctx);
		return 1;
	}

	/// <summary>
	/// Resolves the repository owner and name: an option, then <c>GITHUB_REPOSITORY</c> (set on every GitHub Actions runner),
	/// then the git remote <c>origin</c>.
	/// </summary>
	protected (string Owner, string Repo, string RepoRoot) ResolveOwnerRepo(
		string? owner,
		string? repo,
		IEnvironmentVariables environmentVariables
	)
	{
		var cwd = Directory.GetCurrentDirectory();
		var repoRoot = Paths.FindGitRoot(FileSystem.DirectoryInfo.New(cwd))?.FullName ?? cwd;

		string? envOwner = null;
		string? envRepo = null;
		var slug = environmentVariables.GetEnvironmentVariable("GITHUB_REPOSITORY");
		var slash = slug?.IndexOf('/') ?? -1;
		if (slug is not null && slash > 0 && slash < slug.Length - 1)
		{
			envOwner = slug[..slash];
			envRepo = slug[(slash + 1)..];
		}

		string? gitOwner = null;
		string? gitRepo = null;
		if (
			(owner is null || repo is null)
			&& (envOwner is null || envRepo is null)
			&& GitRemoteConfigurationReader.TryReadOriginUrl(FileSystem, repoRoot, out var originUrl)
		)
			_ = GitHubRemoteParser.TryParseGitHubComOwnerRepo(originUrl, out gitOwner, out gitRepo);

		return (owner ?? envOwner ?? gitOwner ?? "", repo ?? envRepo ?? gitRepo ?? "", repoRoot);
	}

	protected static List<string> ExpandCommaSeparated(string[]? values)
	{
		if (values is not { Length: > 0 })
			return [];

		var result = new List<string>();
		foreach (var value in values.Where(v => !string.IsNullOrWhiteSpace(v)))
		{
			if (value.Contains(','))
				result.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
			else
				result.Add(value);
		}
		return result;
	}

	protected async Task<BundleDescriptionInputResult> ResolveBundleDescription(
		IDiagnosticsCollector collector,
		string? description,
		string? descriptionFile,
		bool clearDescription,
		Cancel ctx
	)
	{
		var request = new BundleDescriptionRequest(
			description,
			NormalizeDescriptionFile(descriptionFile),
			ClearDescription: clearDescription,
			Stdin: Console.In
		);
		return await BundleDescriptionInput.ResolveAsync(collector, FileSystem, request, ctx);
	}

	/// <summary>
	/// A whitespace-only path stays non-null so the resolver still sees the flag as supplied and rejects it,
	/// instead of treating the run as if no description source was given.
	/// </summary>
	protected string? NormalizeDescriptionFile(string? descriptionFile)
	{
		if (string.IsNullOrWhiteSpace(descriptionFile))
			return descriptionFile;

		return descriptionFile.Trim() == BundleDescriptionInput.StdinPath
			? BundleDescriptionInput.StdinPath
			: NormalizePath(descriptionFile);
	}

	/// <summary>
	/// Normalizes a file path by expanding tilde (~) to the user's home directory
	/// and converting relative paths to absolute paths.
	/// </summary>
	/// <param name="path">The path to normalize</param>
	/// <returns>The normalized absolute path</returns>
	protected static string NormalizePath(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
			return path;

		var trimmedPath = path.Trim();

		// Expand tilde to user's home directory
		if (trimmedPath.StartsWith("~/", StringComparison.Ordinal) || trimmedPath.StartsWith("~\\", StringComparison.Ordinal))
		{
			var homeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			homeDirectory = homeDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			trimmedPath = homeDirectory + Path.DirectorySeparatorChar + trimmedPath[2..];
		}
		else if (trimmedPath == "~")
		{
			trimmedPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		}

		// Convert to absolute path (handles relative paths like ./file or ../file)
		return Path.GetFullPath(trimmedPath);
	}
}
