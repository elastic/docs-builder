// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Links;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;
using Nullean.ScopedFileSystem;

namespace Elastic.Documentation.Refactor.Tracking;

public class LocalChangeTrackingService(
	ILoggerFactory logFactory,
	IConfigurationContext configurationContext,
	IEnvironmentVariables? environment = null,
	Func<string?, DocumentationFileSystem>? resolveFileSystem = null,
	Func<IDirectoryInfo, string, IRepositoryTracker>? trackerFactory = null
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<LocalChangeTrackingService>();
	private readonly IEnvironmentVariables _env = environment ?? SystemEnvironmentVariables.Instance;

	public Task<bool> ValidateRedirects(IDiagnosticsCollector collector, string? path, ScopedFileSystem fs)
	{
		var runningOnCi = !string.IsNullOrEmpty(_env.GetEnvironmentVariable("GITHUB_ACTIONS"));

		var docFs = resolveFileSystem is { } resolve ? resolve(path) : DocumentationFileSystem.Resolve(path);
		var buildContext = new BuildContext(collector, docFs, configurationContext) { AvailableExporters = ExportOptions.MetadataOnly };
		var redirectFile = new RedirectFile(buildContext);
		Dictionary<string, LinkRedirect> redirects;
		var redirectsFileMissing = !redirectFile.Source.Exists;
		if (redirectsFileMissing)
		{
			var requirement = GetRedirectRequirement(buildContext.Git);
			if (requirement is RedirectsOptional(var reason))
			{
				_logger.LogInformation(
					"Redirect file {RedirectFile} does not exist, no redirects to validate. {Reason}",
					redirectFile.Source,
					reason
				);
				return Task.FromResult(true);
			}
			_logger.LogInformation(
				"Redirect file {RedirectFile} does not exist but the repository is published through assembler.yml, validating changes against an empty set of redirects.",
				redirectFile.Source
			);
			redirects = [];
		}
		else if (redirectFile.Redirects is { } parsed)
			redirects = parsed;
		else
		{
			collector.EmitError(redirectFile.Source, "It was not possible to parse the redirects file.");
			return Task.FromResult(false);
		}

		// the checkout is resolved from the docset anchor with a depth that covers docsets nested several levels below the repository root
		var root = buildContext.DocumentationCheckoutDirectory;
		var relativePath = Path.GetRelativePath(root.FullName, buildContext.DocumentationSourceDirectory.FullName);
		_logger.LogInformation("Using relative path {RelativePath} for validating changes", relativePath);
		var tracker = trackerFactory?.Invoke(root, relativePath) ?? CreateTracker(runningOnCi, collector, buildContext, relativePath);
		var changed = tracker
			.GetChangedFiles()
			.Where(c =>
			{
				var fi = fs.FileInfo.New(c.FilePath);
				return fi.Extension is ".md" && !fi.HasParent("_snippets");
			})
			.ToArray();

		if (changed.Length != 0)
			_logger.LogInformation("Found {Count} changes to files related to documentation in the current branch.", changed.Length);

		var deletedAndRenamed = changed.Where(c => c.ChangeType is GitChangeType.Deleted or GitChangeType.Renamed).ToArray();
		var missingCount = 0;
		var missingFileHint = redirectsFileMissing ? MissingRedirectsFileHint(redirectFile.Source) : string.Empty;
		foreach (var change in deletedAndRenamed)
		{
			var lookupPath = change is RenamedGitChange renamed ? renamed.OldFilePath : change.FilePath;
			// Normalize separators to '/' on Windows: redirects.yml keys and the configured
			// excludes are always forward-slash, but Path.GetRelativePath returns '\' on Windows.
			var docSetRelativePath = Path.GetRelativePath(
				buildContext.DocumentationSourceDirectory.FullName,
				Path.Join(root.FullName, lookupPath)
			).OptionalWindowsReplace();
			var rootRelativePath = Path.GetRelativePath(root.FullName, Path.Join(root.FullName, lookupPath)).OptionalWindowsReplace();
			if (buildContext.Configuration.IsExcluded(docSetRelativePath))
				continue;
			if (redirects.ContainsKey(docSetRelativePath))
				continue;
			if (redirects.ContainsKey(rootRelativePath))
			{
				collector.EmitError(
					redirectFile.Source,
					$"Redirect contains path relative to root '{rootRelativePath}' but should be relative to the documentation set '{docSetRelativePath}'"
				);
				continue;
			}
			missingCount++;

			if (change is RenamedGitChange rename)
				collector.EmitError(
					redirectFile.Source,
					$"Missing '{docSetRelativePath}' in redirects.yml. '{rename.OldFilePath}' was renamed to '{rename.NewFilePath}' but it has no redirect configuration set.{missingFileHint}"
				);
			else if (change.ChangeType is GitChangeType.Deleted)
				collector.EmitError(
					redirectFile.Source,
					$"Missing '{docSetRelativePath}' in redirects.yml. '{change.FilePath}' was deleted but it has no redirect targets. This will lead to broken links.{missingFileHint}"
				);
		}

		if (missingCount != 0)
		{
			var relativeRedirectFile = Path.GetRelativePath(root.FullName, redirectFile.Source.FullName);
			_logger.LogInformation(
				"Found {Count} changes that still require updates to: {RedirectFile}",
				missingCount,
				relativeRedirectFile
			);
		}

		return Task.FromResult(collector.Errors == 0);
	}

	private IRepositoryTracker CreateTracker(
		bool runningOnCi,
		IDiagnosticsCollector collector,
		BuildContext buildContext,
		string relativePath
	) =>
		runningOnCi
			? new IntegrationGitRepositoryTracker(
				buildContext.DocumentationCheckoutDirectory,
				buildContext.DocumentationSourceDirectory,
				_env
			)
			: new LocalGitRepositoryTracker(logFactory, collector, buildContext.DocumentationCheckoutDirectory, relativePath);

	private RedirectRequirement GetRedirectRequirement(GitCheckoutInformation git)
	{
		if (!git.IsAvailable || git.Remote is "elastic/docs-builder-unknown")
			return new RedirectsOptional("The repository could not be determined from git.");

		var assembler = AssemblyLoader.Deserialize(
			configurationContext.ConfigurationFileProvider.AssemblerFile.ReadToEnd(),
			skipPrivateRepositories: false
		);
		// private repositories are part of the assembled site too, so the configuration is read without filtering them out
		return assembler.AvailableRepositories.ContainsKey(git.RepositoryName)
			? new RedirectsRequired()
			: new RedirectsOptional($"Repository '{git.RepositoryName}' is not published through assembler.yml, redirects are optional.");
	}

	private static string MissingRedirectsFileHint(IFileInfo redirectFile) =>
		$" The redirects file '{redirectFile.FullName}' does not exist yet: create it, repositories published through assembler.yml must provide redirects for removed or moved pages.";
}

internal readonly union RedirectRequirement(RedirectsRequired, RedirectsOptional);

internal sealed record RedirectsRequired;

internal sealed record RedirectsOptional(string Reason);
