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
	protected readonly ChangelogFileSystem FileSystem = ChangelogFileSystem.FromWorkingDirectory();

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
