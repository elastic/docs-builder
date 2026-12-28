// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.IO.Abstractions;
using System.Text.Json;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Serialization;
using Microsoft.Extensions.Logging;
using Nullean.ScopedFileSystem;

namespace Elastic.Documentation.Links.CrossLinks;

/// <summary>Why a repository's link index could not be loaded.</summary>
public closed record CrossLinkFetchFailure(string Reason);

/// <summary>The link index registry itself could not be fetched, so no repository on that registry loaded.</summary>
public sealed record RegistryUnavailable(string Reason) : CrossLinkFetchFailure(Reason);

/// <summary>The registry loaded, but this repository has no entry in it or its <c>links.json</c> could not be read.</summary>
public sealed record RepositoryUnavailable(string Reason) : CrossLinkFetchFailure(Reason);

public record FetchedCrossLinks
{
	public required FrozenDictionary<string, LinkManifest> LinkReferences { get; init; }

	public required HashSet<string> DeclaredRepositories { get; init; }

	public required FrozenDictionary<string, LinkRegistryEntry> LinkIndexEntries { get; init; }

	/// <summary>
	/// What the rules found in the manifests and registries that were read, as hints (one per rule per file). They belong to other repositories, so a
	/// consumer reports them with <see cref="CrossLinkFetchDiagnostics.EmitLinkHints"/> and never fails on them.
	/// </summary>
	public IReadOnlyList<Diagnostic> LinkHints { get; init; } = [];

	/// <summary>
	/// Optional map of repository name to link index registry URL for error messages.
	/// When null or missing, falls back to the public S3 URL.
	/// </summary>
	public FrozenDictionary<string, string>? RegistryUrlsByRepository { get; init; }

	/// <summary>
	/// Optional map of repository name to the declared <see cref="DocSetRegistry"/> for that cross-link entry.
	/// Used to pick the correct links.json path shape in error messages when the index could not be fetched.
	/// </summary>
	public FrozenDictionary<string, DocSetRegistry>? RegistryByRepository { get; init; }

	/// <summary>
	/// Set of repository names that belong to a codex (non-public) registry.
	/// Used by the URI resolver to generate codex URLs instead of public preview URLs.
	/// </summary>
	public FrozenSet<string>? CodexRepositories { get; init; }

	/// <summary>
	/// True when all declared repositories resolved without falling back to placeholder data.
	/// When false, callers should avoid caching so a subsequent reload retries the fetch.
	/// </summary>
	public bool IsComplete => FetchFailures.Count == 0;

	/// <summary>
	/// Repositories whose link index could not be fetched, mapped to the failure.
	/// Callers emit one summary diagnostic and suppress per-link path errors for these repositories.
	/// </summary>
	public FrozenDictionary<string, CrossLinkFetchFailure> FetchFailures { get; init; } = [];

	/// <summary>True when the link index of <paramref name="repository"/> could not be fetched, so its links are not validated.</summary>
	public bool IsFetchFailed(string repository) => FetchFailures.ContainsKey(repository);

	public static FetchedCrossLinks Empty { get; } = new()
	{
		DeclaredRepositories = [],
		LinkReferences = new Dictionary<string, LinkManifest>().ToFrozenDictionary(),
		LinkIndexEntries = new Dictionary<string, LinkRegistryEntry>().ToFrozenDictionary(),
		RegistryUrlsByRepository = null,
		RegistryByRepository = null,
		CodexRepositories = null,
		FetchFailures = []
	};
}

public abstract class CrossLinkFetcher(
	ILoggerFactory logFactory,
	ILinkIndexReader linkIndexProvider,
	ApplicationDataFileSystem? fileSystem = null
) : IDisposable
{
	/// <summary>Where the registry of this fetcher's own reader lives.</summary>
	protected string RegistryUrl => linkIndexProvider.RegistryUrl;

	protected ILogger Logger { get; } = logFactory.CreateLogger(nameof(CrossLinkFetcher));
	private readonly IFileSystem _fileSystem = fileSystem ?? new ApplicationDataFileSystem();
	private LinkRegistry? _linkIndex;
	private readonly ConcurrentDictionary<string, IReadOnlyList<Diagnostic>> _linkHints = new(StringComparer.Ordinal);

	/// <summary>The hints of every manifest and registry read so far, in a stable order, once per file.</summary>
	protected IReadOnlyList<Diagnostic> CollectedLinkHints =>
		[.. _linkHints.OrderBy(h => h.Key, StringComparer.Ordinal).SelectMany(h => h.Value)];

	/// <summary>
	/// Records the registry's hints for the <paramref name="repositories"/> a build uses only: the registry holds every repository, and an entry
	/// of one this build never reads is not its business.
	/// </summary>
	protected void RecordRegistryHints(LinkRegistry? registry, string registryUrl, IReadOnlyCollection<string> repositories)
	{
		if (registry is null)
			return;
		var used = new LinkRegistry { Repositories = registry.Repositories.Where(r => repositories.Contains(r.Key)).ToDictionary() };
		_ = _linkHints.GetOrAdd(registryUrl, file => LinkLoader.RegistryHints(used, file));
	}

	public abstract Task<FetchedCrossLinks> FetchCrossLinks(Cancel ctx);

	private int _logOnce;
	public async Task<LinkRegistry> FetchLinkRegistry(Cancel ctx)
	{
		var result = Interlocked.Increment(ref _logOnce);
		if (_linkIndex is not null)
		{
			if (result == 1)
				Logger.LogTrace("Using cached link index registry (link-index.json)");
			return _linkIndex;
		}

		Logger.LogInformation("Fetching link index registry (link-index.json)");
		_linkIndex = await linkIndexProvider.GetRegistry(ctx);
		return _linkIndex;
	}

	protected async Task<LinkRegistryEntry> GetLinkIndexEntry(string repository, Cancel ctx)
	{
		var linkIndex = await FetchLinkRegistry(ctx);
		if (!linkIndex.Repositories.TryGetValue(repository, out var repositoryLinks))
			throw new Exception($"Repository {repository} not found in link index");
		return GetNextContentSourceLinkIndexEntry(repositoryLinks, repository);
	}

	protected static LinkRegistryEntry GetNextContentSourceLinkIndexEntry(
		IDictionary<string, LinkRegistryEntry> repositoryLinks,
		string repository
	)
	{
		var linkIndexEntry = (repositoryLinks.TryGetValue("main", out var link)
			? link
			: repositoryLinks.TryGetValue("master", out link) ? link : null)
			?? throw new Exception($"Repository {repository} found in link index, but no main or master branch found");
		return linkIndexEntry;
	}

	protected async Task<LinkManifest> FetchCrossLinks(string repository, string[] keys, Cancel ctx)
	{
		var linkIndex = await FetchLinkRegistry(ctx);
		if (!linkIndex.Repositories.TryGetValue(repository, out var repositoryLinks))
			throw new Exception($"Repository {repository} not found in link index");

		foreach (var key in keys)
		{
			if (repositoryLinks.TryGetValue(key, out var linkIndexEntry))
				return await FetchLinkIndexEntry(repository, linkIndexEntry, ctx);
		}

		throw new Exception($"Repository found in link index however none of: '{string.Join(", ", keys)}' branches found");
	}

	protected Task<LinkManifest> FetchLinkIndexEntry(string repository, LinkRegistryEntry linkRegistryEntry, Cancel ctx) =>
		FetchLinkIndexEntryFromReader(linkIndexProvider, repository, linkRegistryEntry, ctx);

	/// <summary>
	/// Fetches repository links from a specific reader. Used for dual-registry (public + codex) fetching.
	/// </summary>
	protected async Task<LinkManifest> FetchLinkIndexEntryFromReader(
		ILinkIndexReader reader,
		string repository,
		LinkRegistryEntry linkRegistryEntry,
		Cancel ctx
	)
	{
		var linkReference = await TryGetCachedLinkReference(repository, linkRegistryEntry);
		if (linkReference is not null)
		{
			Logger.LogInformation("Using locally cached links.json for '{Repository}' from {RegistryUrl}", repository, reader.RegistryUrl);
			RecordManifestHints(linkReference, linkRegistryEntry);
			return linkReference;
		}

		Logger.LogInformation("Fetching links.json for '{Repository}' from {RegistryUrl}", repository, reader.RegistryUrl);
		linkReference = await reader.GetRepositoryLinks(linkRegistryEntry.Path, ctx);
		WriteLinksJsonCachedFile(repository, linkRegistryEntry, linkReference);
		RecordManifestHints(linkReference, linkRegistryEntry);
		return linkReference;
	}

	/// <summary>
	/// Fetches cross-links for a repository from a specific reader. Used for dual-registry fetching.
	/// </summary>
	protected static async Task<LinkManifest> FetchCrossLinksFromReader(
		ILinkIndexReader reader,
		string repository,
		CrossLinkFetcher fetcher,
		Cancel ctx
	)
	{
		var linkIndex = await reader.GetRegistry(ctx);
		if (!linkIndex.Repositories.TryGetValue(repository, out var repositoryLinks))
			throw new Exception($"Repository {repository} not found in link index");
		var entry = GetNextContentSourceLinkIndexEntry(repositoryLinks, repository);
		return await fetcher.FetchLinkIndexEntryFromReader(reader, repository, entry, ctx);
	}

	private void RecordManifestHints(LinkManifest? manifest, LinkRegistryEntry entry)
	{
		if (manifest is not null)
			_ = _linkHints.GetOrAdd(entry.Path, file => LinkLoader.ManifestHints(manifest, file));
	}

	private void WriteLinksJsonCachedFile(string repository, LinkRegistryEntry linkRegistryEntry, LinkManifest linkReference)
	{
		var cachedFileName = $"links-elastic-{repository}-{linkRegistryEntry.Branch}-{linkRegistryEntry.ETag}.json";
		var cachedPath = Path.Join(Paths.ApplicationData.FullName, "links", cachedFileName);
		// Documentation sets that load together can fetch the same repository, so one writes the file and the others find it.
		lock (CacheWriteLock)
		{
			if (_fileSystem.File.Exists(cachedPath))
				return;
			try
			{
				_ = _fileSystem.Directory.CreateDirectory(Path.GetDirectoryName(cachedPath)!);
				_fileSystem.File.WriteAllText(cachedPath, LinkJson.Serialize(linkReference));
			}
			catch (Exception e)
			{
				Logger.LogError(e, "Failed to write cached link reference {CachedPath}", cachedPath);
			}
		}
	}

	private static readonly Lock CacheWriteLock = new();

	private readonly ConcurrentDictionary<string, LinkManifest> _cachedLinkReferences = new();

	private async Task<LinkManifest?> TryGetCachedLinkReference(string repository, LinkRegistryEntry linkRegistryEntry)
	{
		var cachedFileName = $"links-elastic-{repository}-{linkRegistryEntry.Branch}-{linkRegistryEntry.ETag}.json";
		var cachedPath = Path.Join(Paths.ApplicationData.FullName, "links", cachedFileName);
		if (_cachedLinkReferences.TryGetValue(cachedFileName, out var cachedLinkReference))
			return cachedLinkReference;

		if (_fileSystem.File.Exists(cachedPath))
		{
			try
			{
				var json = await _fileSystem.File.ReadAllTextAsync(cachedPath);
				var linkReference = LinkLoader.ReadManifest(json, cachedPath);
				_ = _cachedLinkReferences.TryAdd(cachedFileName, linkReference);
				return linkReference;
			}
			catch (Exception e)
			{
				Logger.LogError(e, "Failed to read cached link reference {CachedPath}", cachedPath);
				return null;
			}
		}
		return null;
	}

	public void Dispose()
	{
		logFactory.Dispose();
		GC.SuppressFinalize(this);
	}
}
