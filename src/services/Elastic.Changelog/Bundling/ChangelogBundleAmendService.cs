// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.Utilities;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Bundling;

/// <summary>
/// Arguments for the AmendBundle method
/// </summary>
public record AmendBundleArguments
{
	/// <summary>
	/// Path to the parent bundle: a local file, or a CDN locator
	/// <c>/bundle/{product}/{file}.yaml</c>.
	/// </summary>
	public required string BundlePath { get; init; }

	/// <summary>
	/// Paths to changelog YAML files to add to the bundle
	/// </summary>
	public IReadOnlyList<string> AddFiles { get; init; } = [];

	/// <summary>
	/// Paths to changelog YAML files to remove from the effective bundle
	/// </summary>
	public IReadOnlyList<string> RemoveFiles { get; init; } = [];

	/// <summary>
	/// Remove by file name when the bundle checksum does not match the sourced changelog.
	/// </summary>
	public bool Force { get; init; }

	/// <summary>
	/// Force local entry sourcing for this run (CLI <c>--force-local</c>).
	/// </summary>
	public bool ForceLocal { get; init; }

	/// <summary>
	/// Preview changes without writing an amend file.
	/// </summary>
	public bool DryRun { get; init; }

	/// <summary>
	/// Directory or <c>{parent}.amend-N</c> path (same <c>.yaml</c>/<c>.yml</c> extension as the parent)
	/// for the new sidecar. Used only when the parent is a CDN bundle locator; local parents always
	/// write beside the parent file.
	/// </summary>
	public string? Output { get; init; }

	/// <summary>
	/// Bundle intro patch. <see langword="null"/> inherits the parent; empty string clears;
	/// any other value replaces (after placeholder substitution).
	/// </summary>
	public string? Description { get; init; }
}

/// <summary>
/// Service for amending changelog bundles with additional entries
/// </summary>
public class ChangelogBundleAmendService(
	ILoggerFactory logFactory,
	IChangelogFileSystem fileSystem,
	IConfigurationContext? configurationContext = null,
	CdnChangelogEntryFetcher? entryFetcher = null,
	CdnChangelogFetcher? bundleFetcher = null
) : IService
{
	/// <summary>
	/// UTF-8 encoding without BOM for writing YAML files.
	/// </summary>
	private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

	private readonly ILogger _logger = logFactory.CreateLogger<ChangelogBundleAmendService>();
	private readonly IChangelogFileSystem _fileSystem = fileSystem;
	private readonly CdnChangelogEntryFetcher _entryFetcher = entryFetcher ?? new CdnChangelogEntryFetcher(logFactory);
	private readonly CdnChangelogFetcher _bundleFetcher = bundleFetcher ?? new CdnChangelogFetcher(logFactory, fileSystem);
	private readonly ChangelogConfigurationLoader? _configLoader = configurationContext != null
		? new ChangelogConfigurationLoader(logFactory, configurationContext, fileSystem)
		: null;

	/// <summary>
	/// Amends a bundle with additional or excluded changelog entries, creating a new immutable amend file.
	/// </summary>
	public async Task<bool> AmendBundle(IDiagnosticsCollector collector, AmendBundleArguments input, Cancel ctx)
	{
		try
		{
			if (input.AddFiles.Count == 0 && input.RemoveFiles.Count == 0 && input.Description is null)
			{
				collector.EmitError(string.Empty, BundleDescriptionInput.AmendRequiresChange);
				return false;
			}

			var parent = await ResolveParentAsync(input.BundlePath, collector, ctx);
			if (parent is null)
				return false;

			var releasedParent = await EnsureParentReleasedAsync(parent, input.BundlePath, collector, ctx);
			if (releasedParent is null)
				return false;
			parent = releasedParent;

			ChangelogConfiguration? changelogConfig = null;
			if (_configLoader != null)
			{
				changelogConfig = await _configLoader.LoadChangelogConfiguration(collector, null, ctx);
				if (changelogConfig is null)
					return false;
			}

			var writeDirectory = ResolveWriteDirectory(parent, input, changelogConfig, collector, out var requestedAmendFileName);
			var (amendsOk, existingAmends) = await LoadExistingAmendBundlesAsync(parent, writeDirectory, collector, ctx);
			if (!amendsOk)
				return false;
			var existingAmendBundles = existingAmends.All;
			var nextAmendNumber = existingAmends.NextNumber;

			var parentBundle = parent.Bundle;
			var useLocalChangelogs = (changelogConfig?.Bundle?.UseLocalChangelogs ?? false) || input.ForceLocal;
#pragma warning disable CS0618
			var authoringRepo = ChangelogRepoOwnerResolver.NormalizeRepo(
				changelogConfig?.Bundle?.Repo ?? (parentBundle.Products.Count > 0 ? parentBundle.Products[0].Repo : null)
			);
#pragma warning restore CS0618
			var useCdn = ChangelogEntrySourcing.ShouldSourceFromCdn(authoringRepo, useLocalChangelogs: useLocalChangelogs);

			IReadOnlyDictionary<string, string>? cdnContents = null;
			if (useCdn && (input.AddFiles.Count > 0 || input.RemoveFiles.Count > 0))
			{
				var fetched = await FetchCdnContentsAsync(
					collector,
					new CdnAmendSourceRequest(
						parentBundle,
						changelogConfig,
						authoringRepo!,
						input.AddFiles,
						input.RemoveFiles,
						input.Force
					),
					ctx
				);
				if (fetched is null)
					return false;
				cdnContents = fetched;
			}

			var addSources = await SourceInputFilesAsync(
				collector,
				input.AddFiles,
				"--add",
				useCdn,
				cdnContents,
				requireContent: true,
				force: false,
				ctx
			);
			if (addSources is null)
				return false;

			var removeSources = await SourceInputFilesAsync(
				collector,
				input.RemoveFiles,
				"--remove",
				useCdn,
				cdnContents,
				requireContent: false,
				force: input.Force,
				ctx
			);
			if (removeSources is null)
				return false;

			var effectiveEntries = BundleAmendMerger.MergeEntries(parentBundle.Entries, existingAmendBundles);
			var appliedExclusionKeys = BundleAmendMerger.CollectAppliedExclusionKeys(existingAmendBundles);
			var exclusionContext = new ExclusionContext(
				effectiveEntries,
				appliedExclusionKeys,
				NotesOnlyFileNames(effectiveEntries, BundleAmendMerger.MergeEntries(parentBundle.Entries, existingAmends.Numbered)),
				input.Force
			);

			var excludeEntries = new List<BundledEntry>();
			foreach (var removeSource in removeSources)
			{
				var exclusion = BuildExclusionEntry(collector, removeSource, exclusionContext);
				if (exclusion == null)
					return false;
				if (exclusion is RemoveExclusionResult.Skip)
					continue;

				var entry = ((RemoveExclusionResult.Add)exclusion).Entry;
				excludeEntries.Add(entry);
				_ = appliedExclusionKeys.Add(BundleAmendMerger.BuildExclusionKey(entry));
			}

			// An entry removed in this run is no longer in the bundle once the amend applies, so a renamed copy is not a duplicate of it.
			var duplicateScope = effectiveEntries.Where(
				e => !excludeEntries.Any(x => BundleAmendMerger.EntryMatchesExclusion(e, x))
			).ToList();
			var entries = new List<BundledEntry>();
			if (addSources.Count > 0)
			{
				foreach (var addSource in addSources)
				{
					var entry = LoadChangelogContent(collector, addSource);
					if (entry == null)
						return false;
					if (
						!ValidateAddedEntry(
							collector,
							addSource,
							entry,
							new AddedEntryContext(parentBundle, duplicateScope, entries, changelogConfig, KnownProductIds())
						)
					)
						return false;
					entries.Add(entry);
				}
			}

			if (excludeEntries.Count == 0 && entries.Count == 0 && input.Description is null)
			{
				collector.EmitWarning(string.Empty, "No changes to apply; amend file was not created.");
				return true;
			}

			string? amendDescription = null;
			if (input.Description is not null)
			{
				if (input.Description.Length == 0)
					amendDescription = string.Empty;
				else
				{
					var firstProduct = parentBundle.Products.Count > 0 ? parentBundle.Products[0] : null;
					try
					{
						amendDescription = BundleDescriptionSubstitution.SubstitutePlaceholders(
							input.Description,
							firstProduct?.Target,
							firstProduct?.Lifecycle?.ToStringFast(true),
							firstProduct?.Owner ?? "elastic",
							firstProduct?.Repo ?? firstProduct?.ProductId,
							validateResolvable: true
						);
					}
					catch (InvalidOperationException ex)
					{
						collector.EmitError(string.Empty, $"Description placeholder substitution failed: {ex.Message}");
						return false;
					}
				}
			}

			var amendFileName = $"{parent.BaseName}.amend-{nextAmendNumber}{parent.Extension}";
			if (
				!string.IsNullOrWhiteSpace(requestedAmendFileName)
				&& !string.Equals(requestedAmendFileName, amendFileName, StringComparison.OrdinalIgnoreCase)
			)
			{
				collector.EmitError(
					input.Output ?? string.Empty,
					$"--output file name '{requestedAmendFileName}' must be '{amendFileName}' (next amend number is {nextAmendNumber})."
				);
				return false;
			}

			var amendFilePath = _fileSystem.Path.Join(writeDirectory, amendFileName);

			if (input.DryRun)
			{
				_logger.LogInformation(
					"Dry run: would exclude {ExcludeCount} and add {AddCount} entries at {AmendFilePath} (description patch: {HasDescriptionPatch})",
					excludeEntries.Count,
					entries.Count,
					amendFilePath,
					input.Description is not null
				);
				return true;
			}

			_logger.LogInformation(
				"Creating amend file: {AmendFilePath} (exclude={ExcludeCount}, add={AddCount}, description patch: {HasDescriptionPatch})",
				amendFilePath,
				excludeEntries.Count,
				entries.Count,
				input.Description is not null
			);

			// Copy the parent's complete products (target, repo, owner) so the amend is self-contained:
			// upload destination discovery, the registry's per-product target, and :version:-filtered
			// CDN fetches all derive from a bundle file's own products.
			var amendBundle = AmendDocumentBuilder.Build(parentBundle.Products, entries, excludeEntries, description: amendDescription);

			var yaml = ReleaseNotesSerialization.SerializeBundle(amendBundle);

			var outputDir = _fileSystem.Path.GetDirectoryName(amendFilePath);
			if (!string.IsNullOrWhiteSpace(outputDir) && !_fileSystem.Directory.Exists(outputDir))
				_ = _fileSystem.Directory.CreateDirectory(outputDir);

			var normalizedYaml = ChangelogUtf8Normalization.StripLeadingUtf8BomChar(yaml);
			await _fileSystem.File.WriteAllTextAsync(amendFilePath, normalizedYaml, Utf8NoBom, ctx);
			_logger.LogInformation(
				"Created amend file: {AmendFilePath} with {ExcludeCount} exclusions and {AddCount} additions. Upload with: changelog upload --artifact-type bundle",
				amendFilePath,
				excludeEntries.Count,
				entries.Count
			);

			return true;
		}
		catch (IOException ioEx)
		{
			collector.EmitError(string.Empty, $"IO error creating amend file: {ioEx.Message}", ioEx);
			return false;
		}
		catch (UnauthorizedAccessException uaEx)
		{
			collector.EmitError(string.Empty, $"Access denied creating amend file: {uaEx.Message}", uaEx);
			return false;
		}
	}

	private readonly record struct CdnAmendSourceRequest(
		Bundle ParentBundle,
		ChangelogConfiguration? ChangelogConfig,
		string AuthoringRepo,
		IReadOnlyList<string> AddPaths,
		IReadOnlyList<string> RemovePaths,
		bool ForceRemove
	);

	private readonly record struct CdnPoolLocation(Uri BaseUri, string Owner, string Repo, string Branch);

	private async Task<IReadOnlyDictionary<string, string>?> FetchCdnContentsAsync(
		IDiagnosticsCollector collector,
		CdnAmendSourceRequest request,
		Cancel ctx
	)
	{
		var parentOwner = request.ParentBundle.Products.Count > 0 ? request.ParentBundle.Products[0].Owner : null;
#pragma warning disable CS0618
		var owner = ChangelogRepoOwnerResolver.ResolveOwner(
			request.ChangelogConfig?.Bundle?.Owner,
			request.ChangelogConfig?.Bundle?.Repo,
			parentOwner
		)
#pragma warning restore CS0618
			?? ChangelogEntrySourcing.DefaultOwner;
		var configuredBranch = request.ChangelogConfig?.Bundle?.Branch;
		var branch = string.IsNullOrWhiteSpace(configuredBranch) ? ChangelogEntrySourcing.DefaultBranch : configuredBranch;

		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
		{
			collector.EmitError(
				string.Empty,
				$"No valid changelog CDN base URL is configured. Set the {ChangelogCdn.BaseUrlEnvironmentVariable} environment variable to an absolute http(s) URL."
			);
			return null;
		}

		var pool = new CdnPoolLocation(baseUri, owner, request.AuthoringRepo, branch);
		var contents = new Dictionary<string, string>(StringComparer.Ordinal);
		var addNames = DistinctFileNames(request.AddPaths);
		if (addNames.Count > 0)
		{
			var adds = await FetchNamedRequiredAsync(collector, pool, addNames, ctx).ConfigureAwait(false);
			if (adds is null)
				return null;
			foreach (var entry in adds)
				contents[entry.FileName] = entry.Content;
		}

		var removeNames = DistinctFileNames(request.RemovePaths);
		if (removeNames.Count == 0)
			return contents;

		if (!request.ForceRemove)
		{
			var removes = await FetchNamedRequiredAsync(collector, pool, removeNames, ctx).ConfigureAwait(false);
			if (removes is null)
				return null;
			foreach (var entry in removes)
				contents[entry.FileName] = entry.Content;
			return contents;
		}

		foreach (var name in removeNames)
		{
			if (contents.ContainsKey(name))
				continue;

			var captured = new List<string>();
			var result = await _entryFetcher.FetchNamedAsync(
				pool.BaseUri,
				pool.Owner,
				pool.Repo,
				pool.Branch,
				[name],
				captured.Add,
				ctx
			).ConfigureAwait(false);
			if (result is not null)
			{
				foreach (var entry in result)
					contents[entry.FileName] = entry.Content;
				continue;
			}

			if (captured.TrueForAll(IsNamedFetchNotFound))
				continue;

			foreach (var msg in captured)
				collector.EmitError(string.Empty, msg);
			return null;
		}

		return contents;
	}

	private async Task<IReadOnlyList<CdnChangelogEntry>?> FetchNamedRequiredAsync(
		IDiagnosticsCollector collector,
		CdnPoolLocation pool,
		IReadOnlyList<string> names,
		Cancel ctx
	)
	{
		var fatal = false;
		var result = await _entryFetcher.FetchNamedAsync(
			pool.BaseUri,
			pool.Owner,
			pool.Repo,
			pool.Branch,
			names,
			msg =>
			{
				fatal = true;
				collector.EmitError(string.Empty, msg);
			},
			ctx
		).ConfigureAwait(false);
		return fatal || result is null ? null : result;
	}

	private List<string> DistinctFileNames(IReadOnlyList<string> paths) =>
		paths
			.Select(p => _fileSystem.Path.GetFileName(p))
			.Where(n => !string.IsNullOrWhiteSpace(n))
			.Distinct(StringComparer.Ordinal)
			.ToList();

	private static bool IsNamedFetchNotFound(string message) => message.Contains("404", StringComparison.Ordinal);

	private async Task<IReadOnlyList<SourcedChangelog>?> SourceInputFilesAsync(
		IDiagnosticsCollector collector,
		IReadOnlyList<string> files,
		string optionName,
		bool useCdn,
		IReadOnlyDictionary<string, string>? cdnContents,
		bool requireContent,
		bool force,
		Cancel ctx
	)
	{
		if (files.Count == 0)
			return [];

		var sourced = new List<SourcedChangelog>();
		foreach (var file in files)
		{
			var fileName = _fileSystem.Path.GetFileName(file);
			if (useCdn)
			{
				if (cdnContents is not null && cdnContents.TryGetValue(fileName, out var cdnYaml))
				{
					sourced.Add(new SourcedChangelog(fileName, cdnYaml, file));
					continue;
				}

				if (!requireContent && force)
				{
					sourced.Add(new SourcedChangelog(fileName, Content: null, file));
					continue;
				}

				collector.EmitError(
					file,
					requireContent
						? $"Changelog '{fileName}' was not found in the CDN pool. Ensure the entry was uploaded (changelog upload), or pass --force-local to read a local file."
						: $"Changelog '{fileName}' was not found in the CDN pool. Ensure the entry was uploaded (changelog upload), pass --force-local to read a local file, or pass --force to exclude by file name."
				);
				return null;
			}

			if (_fileSystem.File.Exists(file))
			{
				var content = await _fileSystem.File.ReadAllTextAsync(file, ctx).ConfigureAwait(false);
				sourced.Add(new SourcedChangelog(fileName, content, file));
				continue;
			}

			if (!requireContent && force)
			{
				sourced.Add(new SourcedChangelog(fileName, Content: null, file));
				continue;
			}

			var currentDir = _fileSystem.Directory.GetCurrentDirectory();
			collector.EmitError(
				file,
				$"File does not exist. Current directory: {currentDir}. " +
					$"Tip: Repeat {optionName} for each file, or use comma-separated values (e.g., {optionName} \"file1.yaml,file2.yaml\"). " +
					"Paths support tilde (~) expansion and can be relative or absolute. " +
					"When sourcing from the CDN, paths are matched by file name and do not need to exist locally."
			);
			return null;
		}

		return sourced;
	}

	private async Task<ResolvedParent?> ResolveParentAsync(string bundlePath, IDiagnosticsCollector collector, Cancel ctx)
	{
		// Locator syntax is checked before local existence: a bare `bundle/{product}/{file}.yaml`
		// path is documented as a CDN locator even without a leading slash, so it must win over an
		// on-disk file that happens to live at that same relative path. Prefix a local path with
		// `./` to force local resolution when it would otherwise match the locator shape.
		if (ChangelogKeys.TryParseBundleLocator(bundlePath, out var product, out var fileName))
			return await ResolveCdnParentAsync(bundlePath, product, fileName, collector, ctx).ConfigureAwait(false);

		if (_fileSystem.File.Exists(bundlePath))
			return await ResolveLocalParentAsync(bundlePath, collector, ctx).ConfigureAwait(false);

		var currentDir = _fileSystem.Directory.GetCurrentDirectory();
		collector.EmitError(
			bundlePath,
			$"Bundle file does not exist. Current directory: {currentDir}. " +
				"A CDN parent must look like /bundle/{product}/{file}.yaml (or an http(s) URL with that path)."
		);
		return null;
	}

	private async Task<ResolvedParent?> ResolveLocalParentAsync(string bundlePath, IDiagnosticsCollector collector, Cancel ctx)
	{
		if (BundleAmendMerger.IsAmendFile(bundlePath))
		{
			collector.EmitError(bundlePath, "The bundle path is an amend sidecar; pass the parent bundle instead.");
			return null;
		}

		if (!HasYamlExtension(bundlePath))
		{
			collector.EmitError(bundlePath, "The parent bundle must be a .yaml or .yml file.");
			return null;
		}

		// The [Existing, RejectSymbolicLinks, FileExtensions] argument attributes only apply to
		// FileInfo parameters; bundlePath is a plain string here because it may also be a CDN
		// locator, so symlink rejection for the local-parent branch is enforced explicitly.
		if (_fileSystem.FileInfo.New(bundlePath).LinkTarget != null)
		{
			collector.EmitError(bundlePath, "The parent bundle must not be a symlink.");
			return null;
		}

		var (ok, bundle) = await TryDeserializeParentBundleAsync(bundlePath, collector, ctx).ConfigureAwait(false);
		if (!ok || bundle is null)
			return null;

		var fileName = _fileSystem.Path.GetFileName(bundlePath);
		return new ResolvedParent
		{
			Bundle = bundle,
			FileName = fileName,
			BaseName = _fileSystem.Path.GetFileNameWithoutExtension(fileName),
			Extension = _fileSystem.Path.GetExtension(fileName),
			IsCdn = false,
			LocalPath = bundlePath
		};
	}

	private async Task<ResolvedParent?> ResolveCdnParentAsync(
		string bundlePath,
		string product,
		string fileName,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		if (BundleAmendMerger.IsAmendFile(fileName))
		{
			collector.EmitError(bundlePath, "The bundle path is an amend sidecar; pass the parent bundle instead.");
			return null;
		}

		if (!HasYamlExtension(fileName))
		{
			collector.EmitError(bundlePath, "A CDN parent must be a .yaml or .yml bundle file under /bundle/{product}/.");
			return null;
		}

		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
		{
			collector.EmitError(
				string.Empty,
				$"No valid changelog CDN base URL is configured. Set the {ChangelogCdn.BaseUrlEnvironmentVariable} environment variable to an absolute http(s) URL."
			);
			return null;
		}

		var fatal = false;
		var fetched = await _bundleFetcher.FetchNamedBundleAsync(
			baseUri,
			product,
			fileName,
			msg =>
			{
				fatal = true;
				collector.EmitError(bundlePath, msg);
			},
			ctx
		).ConfigureAwait(false);

		if (fatal || fetched is null)
			return null;

		try
		{
			var bundle = ReleaseNotesSerialization.DeserializeBundle(fetched.Value.Content);
			return new ResolvedParent
			{
				Bundle = bundle,
				FileName = fetched.Value.FileName,
				BaseName = _fileSystem.Path.GetFileNameWithoutExtension(fetched.Value.FileName),
				Extension = _fileSystem.Path.GetExtension(fetched.Value.FileName),
				IsCdn = true,
				CdnProduct = product,
				CdnAmends = [.. fetched.Value.AmendSidecars.Select(a => (a.FileName, a.Content))]
			};
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			collector.EmitError(bundlePath, $"Failed to parse parent bundle YAML: {ex.Message}", ex);
			return null;
		}
	}

	private string ResolveWriteDirectory(
		ResolvedParent parent,
		AmendBundleArguments input,
		ChangelogConfiguration? changelogConfig,
		IDiagnosticsCollector collector,
		out string? requestedAmendFileName
	)
	{
		requestedAmendFileName = null;
		if (!parent.IsCdn)
		{
			if (!string.IsNullOrWhiteSpace(input.Output))
			{
				collector.EmitWarning(
					input.Output,
					"--output is ignored for a local parent bundle; the amend file is written next to the parent."
				);
			}

			return _fileSystem.Path.GetDirectoryName(parent.LocalPath) ?? string.Empty;
		}

		if (!string.IsNullOrWhiteSpace(input.Output))
		{
			if (HasYamlExtension(input.Output))
			{
				requestedAmendFileName = _fileSystem.Path.GetFileName(input.Output);
				var directory = _fileSystem.Path.GetDirectoryName(input.Output);
				return string.IsNullOrWhiteSpace(directory) ? _fileSystem.Directory.GetCurrentDirectory() : directory;
			}

			return input.Output;
		}

		if (!string.IsNullOrWhiteSpace(changelogConfig?.Bundle?.OutputDirectory))
			return changelogConfig.Bundle.OutputDirectory;

		return _fileSystem.Directory.GetCurrentDirectory();
	}

	private sealed record ExistingAmends(List<Bundle> All, List<Bundle> Numbered, int NextNumber)
	{
		public static ExistingAmends None { get; } = new([], [], 0);
	}

	/// <summary>
	/// Loads the amends that exist for the parent: the published ones and the ones next to the parent on disk. The next amend number
	/// follows the highest of them. A local sidecar that differs from the published sidecar of the same name is an error: the local copy
	/// would silently stand in for the published one.
	/// </summary>
	private async Task<(bool Ok, ExistingAmends Amends)> LoadExistingAmendBundlesAsync(
		ResolvedParent parent,
		string writeDirectory,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		var byFileName = new Dictionary<string, Bundle>(StringComparer.OrdinalIgnoreCase);

		foreach (var (fileName, content) in parent.CdnAmends)
		{
			if (!TryDeserializeAmend(fileName, content, collector, out var bundle) || bundle is null)
				return (false, ExistingAmends.None);
			byFileName[fileName] = bundle;
		}

		var siblingParentPath = parent.IsCdn ? _fileSystem.Path.Join(writeDirectory, parent.FileName) : parent.LocalPath!;
		foreach (var amendPath in DiscoverAmendFiles(_fileSystem, siblingParentPath))
		{
			try
			{
				var content = await _fileSystem.File.ReadAllTextAsync(amendPath, ctx);
				var fileName = _fileSystem.Path.GetFileName(amendPath);
				var local = ReleaseNotesSerialization.DeserializeBundle(content);
				if (
					byFileName.TryGetValue(fileName, out var published)
					&& AmendFingerprint.Compute(published) != AmendFingerprint.Compute(local)
				)
				{
					collector.EmitError(
						amendPath,
						$"The local amend '{fileName}' differs from the published amend of the same name. Restore the published copy or move the local file away, then run the command again."
					);
					return (false, ExistingAmends.None);
				}

				byFileName[fileName] = local;
			}
			catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))
			{
				collector.EmitError(amendPath, $"Failed to deserialize amend file: {ex.Message}", ex);
				return (false, ExistingAmends.None);
			}
		}

		var orderedNames = byFileName.Keys.OrderBy(BundleAmendMerger.GetAmendMergeOrder).ToList();
		var nextNumber = orderedNames.Select(BundleAmendMerger.GetAmendFileNumber).DefaultIfEmpty(0).Max() + 1;
		return (true, new ExistingAmends(
			[.. orderedNames.Select(name => byFileName[name])],
			[.. orderedNames.Where(name => !BundleAmendMerger.IsNotesAmendFile(name)).Select(name => byFileName[name])],
			nextNumber
		));
	}

	private static bool TryDeserializeAmend(string fileName, string content, IDiagnosticsCollector collector, out Bundle? bundle)
	{
		try
		{
			bundle = ReleaseNotesSerialization.DeserializeBundle(content);
			return true;
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))
		{
			collector.EmitError(fileName, $"Failed to deserialize amend file: {ex.Message}", ex);
			bundle = null;
			return false;
		}
	}

	private static bool HasYamlExtension(string path)
	{
		var extension = Path.GetExtension(path);
		return extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)
			|| extension.Equals(".yml", StringComparison.OrdinalIgnoreCase);
	}

	private sealed record ResolvedParent
	{
		public required Bundle Bundle { get; init; }
		public required string FileName { get; init; }
		public required string BaseName { get; init; }
		public required string Extension { get; init; }
		public required bool IsCdn { get; init; }
		public string? LocalPath { get; init; }
		public string? CdnProduct { get; init; }
		public IReadOnlyList<(string FileName, string Content)> CdnAmends { get; init; } = [];
	}

	private readonly record struct ExclusionContext(
		IReadOnlyList<BundledEntry> EffectiveEntries,
		HashSet<string> AppliedExclusionKeys,
		HashSet<string> NotesOnlyFileNames,
		bool Force
	);

	/// <summary>File names of entries that only the scrubber-owned <c>.amend-notes</c> sidecar brings into the bundle.</summary>
	private static HashSet<string> NotesOnlyFileNames(IReadOnlyList<BundledEntry> all, IReadOnlyList<BundledEntry> withoutNotes)
	{
		var numbered = withoutNotes.Select(e => e.File?.Name).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
		return all
			.Select(e => e.File?.Name)
			.OfType<string>()
			.Where(name => !numbered.Contains(name))
			.ToHashSet(StringComparer.OrdinalIgnoreCase);
	}

	private RemoveExclusionResult? BuildExclusionEntry(IDiagnosticsCollector collector, SourcedChangelog source, ExclusionContext context)
	{
		var effectiveEntries = context.EffectiveEntries;
		var appliedExclusionKeys = context.AppliedExclusionKeys;
		var force = context.Force;
		var fileName = source.FileName;

		// The renderer applies .amend-notes after the numbered amends, so an exclusion cannot take such an entry out of the release.
		if (context.NotesOnlyFileNames.Contains(fileName))
		{
			collector.EmitError(
				source.DisplayPath,
				$"Changelog '{fileName}' exists only in the .amend-notes sidecar, which the changelog scrubber owns. " +
					"A numbered amend cannot remove it: the renderer applies the sidecar after the numbered amends, so the entry would stay. No changelog command removes it."
			);
			return null;
		}

		var fileChecksum = source.Content is null ? string.Empty : ChangelogBundlingService.ComputeSha1(source.Content);

		var strictExclusion = new BundledEntry { File = new BundledFile { Name = fileName, Checksum = fileChecksum } };

		var exclusionKey = BundleAmendMerger.BuildExclusionKey(strictExclusion);
		if (!string.IsNullOrEmpty(fileChecksum) && appliedExclusionKeys.Contains(exclusionKey))
		{
			collector.EmitWarning(source.DisplayPath, $"Changelog '{fileName}' is already excluded by a prior amend file; skipping.");
			return RemoveExclusionResult.Skip.Instance;
		}

		var matchedEntry = source.Content is null
			? null
			: effectiveEntries.FirstOrDefault(entry => BundleAmendMerger.EntryMatchesExclusion(entry, strictExclusion));

		if (matchedEntry == null)
		{
			var nameOnlyExclusion = new BundledEntry { File = new BundledFile { Name = fileName, Checksum = string.Empty } };

			var nameMatches = effectiveEntries.Where(entry => BundleAmendMerger.EntryMatchesExclusion(entry, nameOnlyExclusion)).ToList();

			if (nameMatches.Count == 0)
			{
				collector.EmitError(
					source.DisplayPath,
					$"Changelog '{fileName}' was not found in the effective bundle (parent plus existing amend files)."
				);
				return null;
			}

			if (!force)
			{
				collector.EmitError(
					source.DisplayPath,
					$"Bundle contains '{fileName}' but with a different checksum than the sourced changelog. " +
						"Re-create the bundle or use --force to remove by file name only."
				);
				return null;
			}

			matchedEntry = nameMatches[0];
		}

		var exclusionChecksum = matchedEntry.File?.Checksum ?? fileChecksum;
		var appliedKey = BundleAmendMerger.BuildExclusionKey(new BundledEntry
		{
			File = new BundledFile { Name = fileName, Checksum = exclusionChecksum }
		});
		if (appliedExclusionKeys.Contains(appliedKey))
		{
			collector.EmitWarning(source.DisplayPath, $"Changelog '{fileName}' is already excluded by a prior amend file; skipping.");
			return RemoveExclusionResult.Skip.Instance;
		}

		return new RemoveExclusionResult.Add(new BundledEntry { File = new BundledFile { Name = fileName, Checksum = exclusionChecksum } });
	}

	private abstract record RemoveExclusionResult
	{
		public sealed record Add(BundledEntry Entry) : RemoveExclusionResult;

		public sealed record Skip : RemoveExclusionResult
		{
			public static readonly Skip Instance = new();
			private Skip() { }
		}
	}

	private async Task<(bool Ok, Bundle? Bundle)> TryDeserializeParentBundleAsync(
		string bundlePath,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		try
		{
			var text = await _fileSystem.File.ReadAllTextAsync(bundlePath, ctx);
			var bundle = ReleaseNotesSerialization.DeserializeBundle(text);
			return (true, bundle);
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			collector.EmitError(bundlePath, $"Failed to parse parent bundle YAML: {ex.Message}", ex);
			return (false, null);
		}
	}

	/// <summary>
	/// Confirms that the parent is released and returns it with every amend sidecar that is already published for it, in every
	/// product tree the amend will be uploaded to (each product of the parent bundle). The registry response that proves the release
	/// also lists the sidecars, so the two can never disagree. The sidecars count for the duplicate check and for the next amend number,
	/// so a checkout that holds only the parent cannot repeat an entry, or reuse a number that another product's tree already has.
	/// A CDN parent comes with the sidecars of its own tree; the other products of the parent are checked here.
	/// </summary>
	private async Task<ResolvedParent?> EnsureParentReleasedAsync(
		ResolvedParent parent,
		string bundlePath,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		var products = parent
			.Bundle
			.Products
			.Select(p => p.ProductId)
			.Where(id => !string.IsNullOrWhiteSpace(id))
			.Distinct(StringComparer.Ordinal)
			.ToList();
		var toCheck = parent.IsCdn
			? products.Where(p => !string.Equals(p, parent.CdnProduct, StringComparison.Ordinal)).ToList()
			: products;
		if (parent.IsCdn && toCheck.Count == 0)
			return parent;

		if (products.Count == 0)
		{
			collector.EmitError(bundlePath, "The parent bundle declares no products, so its release status cannot be checked.");
			return null;
		}

		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
		{
			collector.EmitError(
				string.Empty,
				$"No valid changelog CDN base URL is configured. Set the {ChangelogCdn.BaseUrlEnvironmentVariable} environment variable to an absolute http(s) URL."
			);
			return null;
		}

		var lookup = await LookUpProductsAsync(parent.FileName, toCheck, baseUri, ctx);
		if (!ReportReleaseLookup(parent, bundlePath, lookup, collector))
			return null;

		return await WithPublishedAmendsAsync(parent, new PublishedAmendsRequest(baseUri, lookup.Published, bundlePath), collector, ctx);
	}

	private sealed record ProductLookup(List<Published> Published, List<string> NotPublished, List<RegistryUnavailable> Unavailable);

	private async Task<ProductLookup> LookUpProductsAsync(string parentFileName, IReadOnlyList<string> products, Uri baseUri, Cancel ctx)
	{
		var lookup = new ProductLookup([], [], []);
		foreach (var product in products)
		{
			switch (await _bundleFetcher.GetBundleStatusAsync(baseUri, product, parentFileName, ctx).ConfigureAwait(false))
			{
				case Published published:
					lookup.Published.Add(published);
					break;
				case RegistryUnavailable registryUnavailable:
					lookup.Unavailable.Add(registryUnavailable);
					break;
				case NotPublished:
					lookup.NotPublished.Add(product);
					break;
			}
		}

		return lookup;
	}

	private static bool ReportReleaseLookup(ResolvedParent parent, string bundlePath, ProductLookup lookup, IDiagnosticsCollector collector)
	{
		// A local parent must be released in at least one product tree.
		if (!parent.IsCdn && lookup.Published.Count == 0)
		{
			if (lookup.Unavailable.Count > 0)
			{
				collector.EmitError(
					bundlePath,
					$"Cannot confirm that '{parent.FileName}' was released: {string.Join(" ", lookup.Unavailable.Select(u => u.Reason))}"
				);
			}
			else
			{
				collector.EmitError(
					bundlePath,
					$"'{parent.FileName}' has not been released: it is not listed in the published bundle registry for {string.Join(", ", lookup.NotPublished)}. " +
						"A bundle can only be amended after its release is published. To change an unreleased version, add or edit its changelog files; the release bundle picks them up."
				);
			}

			return false;
		}

		// The amend is uploaded to every product tree: one that cannot be read may hold an amend whose number would be reused.
		if (lookup.Unavailable.Count > 0)
		{
			collector.EmitError(
				bundlePath,
				$"Cannot read the published amends of '{parent.FileName}' in every product tree it is uploaded to: {string.Join(" ", lookup.Unavailable.Select(u => $"{u.Product}: {u.Reason}"))}"
			);
			return false;
		}

		if (lookup.NotPublished.Count > 0)
		{
			collector.EmitWarning(
				bundlePath,
				$"'{parent.FileName}' is not listed in the published bundle registry for {string.Join(", ", lookup.NotPublished)}. The amend is uploaded to those products without a published parent."
			);
		}

		return true;
	}

	private IReadOnlySet<string>? KnownProductIds() =>
		configurationContext?.ProductsConfiguration.Products is { Count: > 0 } products
			? products.Keys.Select(k => k.Replace('_', '-')).ToHashSet(StringComparer.OrdinalIgnoreCase)
			: null;

	private readonly record struct PublishedAmendsRequest(Uri BaseUri, IReadOnlyList<Published> Published, string BundlePath);

	/// <summary>
	/// Downloads the published amends listed for the parent in every product tree and merges them with the CDN parent's own. An amend
	/// that exists in two trees under one name must be the same amend: a different one would be overwritten by the upload.
	/// </summary>
	private async Task<ResolvedParent?> WithPublishedAmendsAsync(
		ResolvedParent parent,
		PublishedAmendsRequest request,
		IDiagnosticsCollector collector,
		Cancel ctx
	)
	{
		var collected = new Dictionary<string, PublishedAmend>(StringComparer.OrdinalIgnoreCase);
		foreach (var (fileName, content) in parent.CdnAmends)
		{
			if (
				!TryAddPublishedAmend(
					collected,
					new PublishedAmend(fileName, content, parent.CdnProduct ?? string.Empty),
					request.BundlePath,
					collector
				)
			)
				return null;
		}

		foreach (var published in request.Published)
		{
			foreach (var file in published.Amends)
			{
				var errors = new List<string>();
				var fetched = await _bundleFetcher.FetchPublishedFileAsync(
					request.BaseUri,
					published.Product,
					file,
					errors.Add,
					ctx
				).ConfigureAwait(false);
				if (fetched is null)
				{
					collector.EmitError(
						request.BundlePath,
						$"Cannot read the published amend '{file.File}' of '{parent.FileName}' in the {published.Product} tree: {string.Join(" ", errors)}"
					);
					return null;
				}

				if (
					!TryAddPublishedAmend(
						collected,
						new PublishedAmend(fetched.Value.FileName, fetched.Value.Content, published.Product),
						request.BundlePath,
						collector
					)
				)
					return null;
			}
		}

		return parent with
		{
			CdnAmends =
			[
				.. collected.Values.OrderBy(a => BundleAmendMerger.GetAmendMergeOrder(a.FileName)).Select(a => (a.FileName, a.Content))
			]
		};
	}

	private readonly record struct PublishedAmend(string FileName, string Content, string Product);

	private static bool TryAddPublishedAmend(
		Dictionary<string, PublishedAmend> collected,
		PublishedAmend amend,
		string bundlePath,
		IDiagnosticsCollector collector
	)
	{
		string fingerprint;
		try
		{
			fingerprint = AmendFingerprint.Compute(ReleaseNotesSerialization.DeserializeBundle(amend.Content));
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))
		{
			collector.EmitError(
				bundlePath,
				$"Failed to deserialize the published amend '{amend.FileName}' ({amend.Product}): {ex.Message}",
				ex
			);
			return false;
		}

		if (!collected.TryGetValue(amend.FileName, out var existing))
		{
			collected[amend.FileName] = amend;
			return true;
		}

		if (AmendFingerprint.Compute(ReleaseNotesSerialization.DeserializeBundle(existing.Content)) == fingerprint)
			return true;

		collector.EmitError(
			bundlePath,
			$"The published amend '{amend.FileName}' differs between the {existing.Product} and {amend.Product} trees. Upload would overwrite one of them; resolve the difference before amending this bundle."
		);
		return false;
	}

	private readonly record struct AddedEntryContext(
		Bundle ParentBundle,
		IReadOnlyList<BundledEntry> EffectiveEntries,
		IReadOnlyList<BundledEntry> AlreadyAdded,
		ChangelogConfiguration? Config,
		IReadOnlySet<string>? KnownProducts
	);

	private static bool ValidateAddedEntry(
		IDiagnosticsCollector collector,
		SourcedChangelog source,
		BundledEntry entry,
		AddedEntryContext context
	)
	{
		var valid = ValidateEntryFields(collector, source, context);

		var parentProducts = context.ParentBundle.Products.Select(p => p.ProductId).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var entryProducts = (entry.Products ?? []).Select(p => p.ProductId).ToList();
		if (parentProducts.Count > 0 && !entryProducts.Any(parentProducts.Contains))
		{
			collector.EmitError(
				source.DisplayPath,
				$"The changelog lists products [{string.Join(", ", entryProducts)}] but the bundle is for [{string.Join(", ", parentProducts)}]."
			);
			valid = false;
		}

		var checksum = entry.File?.Checksum;
		var duplicateOf = string.IsNullOrWhiteSpace(checksum)
			? null
			: context
				.EffectiveEntries
				.Concat(context.AlreadyAdded)
				.FirstOrDefault(e => string.Equals(e.File?.Checksum, checksum, StringComparison.OrdinalIgnoreCase));
		if (duplicateOf is not null)
		{
			collector.EmitError(
				source.DisplayPath,
				string.Equals(duplicateOf.File?.Name, source.FileName, StringComparison.OrdinalIgnoreCase)
					? $"'{source.FileName}' is already in the bundle with identical content."
					: $"'{source.FileName}' has identical content to '{duplicateOf.File?.Name}', which is already in the bundle."
			);
			valid = false;
		}

		return valid;
	}

	private static bool ValidateEntryFields(IDiagnosticsCollector collector, SourcedChangelog source, AddedEntryContext context)
	{
		if (context.Config is null || source.Content is null)
			return true;

		// A note has no PR number in its name and lists versions; an entry file starts with its PR number.
		var isNote = source.FileName.StartsWith("note-", StringComparison.OrdinalIgnoreCase);
		int? filenamePrNumber = !isNote && ChangelogEntryValidator.TryParseFilenameAsPrNumber(source.FileName, out var prNumber)
			? prNumber
			: null;

		var dto = SharpYaml.YamlSerializer.Deserialize<ChangelogEntryDto>(
			ReleaseNotesSerialization.NormalizeYaml(source.Content),
			ReleaseNotesSerialization.GetEntryDeserializerOptions(source.DisplayPath)
		);
		if (dto is null)
			return true;

		var valid = true;
		foreach (var finding in ChangelogEntryValidator.Validate(
			source.DisplayPath,
			dto,
			context.Config,
			labelDerivedType: null,
			knownProducts: context.KnownProducts,
			filenamePrNumber: filenamePrNumber,
			isNote: isNote
		))
		{
			if (finding.Severity == FindingSeverity.Error)
			{
				collector.EmitError(source.DisplayPath, finding.Message);
				valid = false;
			}
			else
				collector.EmitWarning(source.DisplayPath, finding.Message);
		}

		return valid;
	}

	private BundledEntry? LoadChangelogContent(IDiagnosticsCollector collector, SourcedChangelog source)
	{
		try
		{
			if (source.Content is null)
			{
				collector.EmitError(source.DisplayPath, "Cannot add a changelog without sourced YAML content.");
				return null;
			}

			var checksum = ChangelogBundlingService.ComputeSha1(source.Content);
			var normalizedYaml = ReleaseNotesSerialization.NormalizeYaml(source.Content);
			var entry = ReleaseNotesSerialization.DeserializeEntry(normalizedYaml);

			return new BundledEntry
			{
				File = new BundledFile { Name = source.FileName, Checksum = checksum },
				Type = entry.Type,
				Title = entry.Title,
				Products = entry.Products,
				Description = entry.Description,
				Impact = entry.Impact,
				Action = entry.Action,
				FeatureId = entry.FeatureId,
				Highlight = entry.Highlight,
				Subtype = entry.Subtype,
				Areas = entry.Areas,
				Prs = entry.Prs,
				Issues = entry.Issues
			};
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			collector.EmitError(source.DisplayPath, $"Failed to load changelog file: {ex.Message}", ex);
			return null;
		}
	}

	private readonly record struct SourcedChangelog(string FileName, string? Content, string DisplayPath);

	/// <summary>
	/// Discovers amend files for a bundle. Only sidecars sharing the parent's exact <c>.yaml</c>/<c>.yml</c>
	/// extension are returned, per the <c>{parent}.amend-N</c> naming convention — a sibling amend file
	/// with the opposite extension belongs to a different (same-stem) bundle and must not be merged in.
	/// </summary>
	public static IReadOnlyList<string> DiscoverAmendFiles(IFileSystem fileSystem, string bundlePath)
	{
		var directory = fileSystem.Path.GetDirectoryName(bundlePath) ?? string.Empty;
		var baseName = fileSystem.Path.GetFileNameWithoutExtension(bundlePath);
		var extension = fileSystem.Path.GetExtension(bundlePath);
		var bundleFileName = fileSystem.Path.GetFileName(bundlePath);

		if (!fileSystem.Directory.Exists(directory))
			return [];

		var amendFiles = fileSystem
			.Directory
			.GetFiles(directory, $"{baseName}.amend-*.y*ml")
			.Where(file => string.Equals(fileSystem.Path.GetExtension(file), extension, StringComparison.OrdinalIgnoreCase))
			// Same naming rule as BundleLoader: only .amend-{N} and .amend-notes sidecars of exactly this bundle.
			// The glob alone also matches e.g. .amend-draft and the sidecars of another bundle (bundle.amend-draft.amend-1).
			.Where(
				file => string.Equals(
					BundleAmendMerger.GetParentBundlePath(fileSystem.Path.GetFileName(file)),
					bundleFileName,
					StringComparison.OrdinalIgnoreCase
				)
			)
			.OrderBy(BundleAmendMerger.GetAmendMergeOrder)
			.ToList();

		return amendFiles;
	}
}
