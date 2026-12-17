// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Net;
using System.Text.Json;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Http;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>
/// One named parent bundle plus its amend sidecars, fetched from the product bundle tree
/// (<c>bundle/{product}/</c>) without downloading the rest of the catalog.
/// </summary>
public readonly record struct CdnNamedBundle(string FileName, string Content, IReadOnlyList<CdnChangelogEntry> AmendSidecars);

/// <summary>
/// Fetches changelog bundles for a single product from the public CDN. It reads
/// <c>{base}/bundle/{product}/registry.json</c> to enumerate bundles, downloads each
/// <c>{base}/bundle/{product}/{file}</c>, and parses them via
/// <see cref="BundleLoader.LoadBundlesFromContent"/>.
/// </summary>
/// <remarks>
/// <para>
/// Individual bundle files are cached locally keyed by <c>{product}-{fileName}-{etag}</c> so that
/// repeated builds (and dev-server reloads) do not re-download unchanged content from the CDN.
/// The per-product registry is normally fetched every run (it's small and provides fresh ETags),
/// with one opt-out: the scrubber maintains a shallow per-tree map at <c>bundle/registry.json</c>
/// mapping each product folder to an opaque change token. The map is fetched once per fetcher run;
/// when a product's token equals the token the local cache last saw, the cached registry is reused
/// and the per-product registry fetch is skipped entirely. Tokens are opaque — compared for string
/// equality only, never parsed — and a map that is absent (pre-cutover CDNs), unparseable, or
/// unreachable degrades to exactly the pre-map behavior: every product registry is fetched.
/// </para>
/// <para>
/// Resilience follows the manifest's consistency model: a registry that cannot be fetched or parsed
/// is a hard error (an empty list is returned and the caller's emit-error callback is invoked), while
/// an individual bundle that 404s or fails to parse is a warning and is skipped — the index can
/// legitimately list a bundle whose scrubbed copy is not yet on the public bucket.
/// </para>
/// </remarks>
public sealed class CdnChangelogFetcher : IDisposable
{
	private const int SupportedSchemaVersion = 1;

	/// <summary>
	/// Bounds an individual registry/bundle HTTP request so a stalled CDN connection cannot hang a build.
	/// </summary>
	private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(30);

	/// <summary>
	/// Process-wide client shared by every fetcher built for the production (no injected handler) path.
	/// <see cref="HttpClient"/> is thread-safe and intended to be long-lived; a single static instance avoids
	/// leaking a socket handle per fetch, and <see cref="SocketsHttpHandler.PooledConnectionLifetime"/>
	/// bounds DNS staleness in long-lived <c>serve</c>/watch runs. It is intentionally never disposed — it
	/// lives for the lifetime of the process.
	/// </summary>
	private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
	{
		AutomaticDecompression = DecompressionMethods.All,
		PooledConnectionLifetime = TimeSpan.FromMinutes(5)
	})
	{ Timeout = FetchTimeout };

	private readonly ILogger _logger;
	private readonly HttpClient _httpClient;
	private readonly BundleLoader _bundleLoader;
	private readonly IFileSystem _fileSystem;
	private readonly ConcurrentDictionary<string, string> _memoryCache = new(StringComparer.Ordinal);

	/// <summary>
	/// Shallow-map fetches memoized per base URI, so one run consults the CDN once no matter how many
	/// products it fetches. The map is intentionally never cached to disk: it is the freshness signal
	/// itself, and a stale copy would defeat its purpose.
	/// </summary>
	private readonly ConcurrentDictionary<string, Lazy<Task<FetchResult<Dictionary<string, string>>>>> _shallowMaps = new(
		StringComparer.Ordinal
	);

	/// <summary>
	/// Non-null only when a caller injects its own <see cref="HttpMessageHandler"/> (tests): in that case we
	/// own a per-instance client and must dispose it. On the production path <see cref="_httpClient"/> points
	/// at <see cref="SharedHttpClient"/>, which is never disposed.
	/// </summary>
	private readonly HttpClient? _ownedHttpClient;

	public CdnChangelogFetcher(ILoggerFactory logFactory, IFileSystem fileSystem, HttpMessageHandler? handler = null)
	{
		_logger = logFactory.CreateLogger<CdnChangelogFetcher>();
		_fileSystem = fileSystem;
		_bundleLoader = new BundleLoader(fileSystem);

		if (handler is null)
			_httpClient = SharedHttpClient;
		else
		{
			// disposeHandler: false — the injected handler is owned by the caller (tests), not by us.
			_ownedHttpClient = new HttpClient(handler, disposeHandler: false) { Timeout = FetchTimeout };
			_httpClient = _ownedHttpClient;
		}
	}

	/// <summary>
	/// Returns the loaded bundles for <paramref name="product"/> from the CDN at <paramref name="baseUri"/>.
	/// Bundles are merged-by-amend but not yet merged-by-target or sorted (the caller owns presentation).
	/// When <paramref name="version"/> is set, only matching registry entries (and their amend sidecars)
	/// are downloaded.
	/// A registry-level failure is reported through <paramref name="emitError"/> (a registry that answers 404 through
	/// <paramref name="emitNotFound"/> when it is given) and gives an empty list: use <see cref="FetchBundlesAsync"/> to tell
	/// failure, a missing product and a product without bundles apart.
	/// </summary>
	public async Task<IReadOnlyList<LoadedBundle>> FetchAsync(
		Uri baseUri,
		string product,
		string? version,
		Action<string> emitError,
		Action<string> emitWarning,
		Cancel ctx,
		Action<string>? emitNotFound = null
	)
	{
		emitNotFound ??= emitError;
		switch (await FetchBundlesAsync(baseUri, product, version, emitWarning, ctx).ConfigureAwait(false))
		{
			case Fetched<IReadOnlyList<LoadedBundle>> fetched:
				return fetched.Value;
			case NotFound notFound:
				emitNotFound(notFound.Description);
				return [];
			case Failed failed:
				emitError(failed.Reason);
				return [];
			default:
				throw new InvalidOperationException("FetchResult has no value");
		}
	}

	/// <summary>
	/// Fetches the loaded bundles for <paramref name="product"/>: <see cref="Fetched{T}"/> (empty when the registry lists no usable bundle),
	/// <see cref="NotFound"/> when the product has no registry on the CDN, <see cref="Failed"/> when the registry cannot be fetched, parsed or
	/// understood. An individual bundle that 404s, fails to download or fails to parse is a warning (<paramref name="emitWarning"/>) and is skipped,
	/// so one bad bundle never stops the others.
	/// </summary>
	public async Task<FetchResult<IReadOnlyList<LoadedBundle>>> FetchBundlesAsync(
		Uri baseUri,
		string product,
		string? version,
		Action<string> emitWarning,
		Cancel ctx
	)
	{
		// Defense-in-depth mirroring the entry fetcher's pool validation: reject anything the producer
		// would have refused to upload before building the URI, so normalization (e.g. a ".." product)
		// cannot redirect the fetch outside the bundle layout.
		if (!ChangelogKeys.IsValidProduct(product))
			return new Failed($"Invalid changelog product '{product}': must be non-empty ASCII letters, digits, '_' or '-'.");

		var registryUri = Combine(baseUri, [.. ChangelogKeys.BundleSegments(product), ChangelogKeys.RegistryFileName]);
		var shallowToken = await TryGetShallowTokenAsync(baseUri, product, ctx).ConfigureAwait(false);

		var registry = TryGetCachedRegistry(product, shallowToken);
		if (registry is null)
		{
			_logger.LogInformation("Fetching changelog registry {RegistryUri}", registryUri);
			switch (await FetchTextAsync(registryUri, ctx).ConfigureAwait(false))
			{
				case NotFound:
					return new NotFound($"No CDN registry found for product '{product}' at {registryUri} (404).");
				case Failed failed:
					return new Failed($"Could not fetch changelog registry for product '{product}' from {registryUri}: {failed.Reason}");
				case Fetched<string> { Value: var registryText }:
					try
					{
						registry = JsonSerializer.Deserialize(registryText, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
					}
					catch (JsonException ex)
					{
						return new Failed($"Could not fetch changelog registry for product '{product}' from {registryUri}: {ex.Message}");
					}
					if (registry is not null && shallowToken is not null)
						WriteCachedText(RegistryCacheKey(product, shallowToken), registryText);
					break;
			}

			if (registry is null)
				return new Failed($"Changelog registry for product '{product}' at {registryUri} was empty or unparseable.");
		}

		if (registry.SchemaVersion > SupportedSchemaVersion)
		{
			return new Failed(
				$"Changelog registry for product '{product}' uses schema version {registry.SchemaVersion}, but this build only understands version {SupportedSchemaVersion}. Update docs-builder."
			);
		}

		var contents = await DownloadBundlesAsync(baseUri, product, version, registry, emitWarning, ctx).ConfigureAwait(false);
		if (contents.Count == 0)
		{
			_logger.LogInformation("No usable changelog bundles fetched for {Product} from {BaseUri}", product, baseUri);
			return new Fetched<IReadOnlyList<LoadedBundle>>([]);
		}

		return new Fetched<IReadOnlyList<LoadedBundle>>(_bundleLoader.LoadBundlesFromContent(contents, emitWarning));
	}

	/// <summary>
	/// Fetches a single parent bundle and its listed <c>{name}.amend-N</c> sidecars from the
	/// product tree. Reads <c>bundle/{product}/registry.json</c> (the scrubber-maintained bundle
	/// index, not the changelog-entry pool) so sibling amends can be enumerated without downloading
	/// the rest of the catalog. <see cref="NotFound"/> when the product has no registry or the file is not listed;
	/// <see cref="Failed"/> when the registry cannot be read or a listed parent/amend cannot be fetched. Both carry the
	/// message for the author.
	/// </summary>
	public async Task<FetchResult<CdnNamedBundle>> FetchNamedBundleAsync(Uri baseUri, string product, string fileName, Cancel ctx)
	{
		if (!ChangelogKeys.IsValidProduct(product))
		{
			_logger.LogDebug("Invalid changelog product '{Product}': must be non-empty ASCII letters, digits, '_' or '-'", product);
			return new Failed($"'{product}' isn't a valid product name.");
		}

		if (!ChangelogKeys.IsSafeFileName(fileName))
		{
			_logger.LogDebug("Invalid changelog bundle file name '{FileName}'", fileName);
			return new Failed($"'{fileName}' isn't a valid release notes file name.");
		}

		var registryUri = Combine(baseUri, [.. ChangelogKeys.BundleSegments(product), ChangelogKeys.RegistryFileName]);

		_logger.LogInformation("Fetching changelog registry {RegistryUri}", registryUri);
		string registryText;
		switch (await FetchTextAsync(registryUri, ctx).ConfigureAwait(false))
		{
			case NotFound notFound:
				_logger.LogDebug(
					"No changelog registry is published for product '{Product}' at {RegistryUri}: {Cause}",
					product,
					registryUri,
					notFound.Description
				);
				return new NotFound($"Nothing is published for '{product}' yet. Check the product name.");
			case Failed failed:
				_logger.LogDebug(
					"Could not fetch the changelog registry for product '{Product}' from {RegistryUri}: {Cause}",
					product,
					registryUri,
					failed.Reason
				);
				return new Failed(
					$"Couldn't get the published release notes for {product} because the release notes service didn't respond. Try again in a few minutes."
				);
			case Fetched<string> fetchedText:
				registryText = fetchedText.Value;
				break;
			default:
				throw new InvalidOperationException("FetchResult has no value");
		}

		ChangelogRegistry? registry;
		try
		{
			registry = JsonSerializer.Deserialize(registryText, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
		}
		catch (JsonException ex)
		{
			_logger.LogDebug(ex, "The changelog registry for product '{Product}' at {RegistryUri} is not valid JSON", product, registryUri);
			return new Failed(
				"The release notes service returned unexpected data. Try again later; if it keeps happening, tell the docs team."
			);
		}

		if (registry is null)
		{
			_logger.LogDebug(
				"The changelog registry for product '{Product}' at {RegistryUri} was empty or unparseable",
				product,
				registryUri
			);
			return new Failed(
				"The release notes service returned unexpected data. Try again later; if it keeps happening, tell the docs team."
			);
		}

		if (registry.SchemaVersion > SupportedSchemaVersion)
		{
			_logger.LogDebug(
				"The changelog registry for product '{Product}' uses schema version {SchemaVersion}, but this build only understands version {Supported}",
				product,
				registry.SchemaVersion,
				SupportedSchemaVersion
			);
			return new Failed(
				"This version of docs-builder is too old to read the release notes service. Update docs-builder and try again."
			);
		}

		var listed = registry.Bundles.Where(b => ChangelogKeys.IsSafeFileName(b.File)).ToList();

		var parentEntry = listed.Find(b => string.Equals(b.File, fileName, StringComparison.OrdinalIgnoreCase));
		if (parentEntry?.File is null)
			return new NotFound($"'{fileName}' isn't published for {product}. Check the file name.");

		var parentDownload = await DownloadOrCacheBundleAsync(baseUri, product, parentEntry.File, parentEntry.ETag, ctx).ConfigureAwait(
			false
		);
		if (parentDownload is not Fetched<(string FileName, string Content)> { Value: var parent })
			return Propagate<(string FileName, string Content), CdnNamedBundle>(parentDownload);

		var amendEntries = listed
			.Where(
				b => b.File is not null && BundleAmendMerger.IsAmendFile(b.File) && string.Equals(
					BundleAmendMerger.GetParentBundlePath(b.File),
					parent.FileName,
					StringComparison.OrdinalIgnoreCase
				)
			)
			.OrderBy(b => BundleAmendMerger.GetAmendFileNumber(b.File!))
			.ToList();

		var amends = new List<CdnChangelogEntry>(amendEntries.Count);
		foreach (var amend in amendEntries)
		{
			ctx.ThrowIfCancellationRequested();
			var amendDownload = await DownloadOrCacheBundleAsync(baseUri, product, amend.File!, amend.ETag, ctx).ConfigureAwait(false);
			if (amendDownload is not Fetched<(string FileName, string Content)> { Value: var fetched })
				return Propagate<(string FileName, string Content), CdnNamedBundle>(amendDownload);
			amends.Add(new CdnChangelogEntry(fetched.FileName, fetched.Content));
		}

		return new Fetched<CdnNamedBundle>(new CdnNamedBundle(parent.FileName, parent.Content, amends));
	}

	/// <summary>
	/// Whether <paramref name="fileName"/> is listed in the published bundle registry of <paramref name="product"/>.
	/// Reads <c>bundle/{product}/registry.json</c> directly, so the answer is never served from the local cache.
	/// The answer carries the amend sidecars that the same registry response lists for the bundle, also when the bundle itself is not
	/// listed (<see cref="NotPublished.Amends"/>), and the registry entry of the bundle (<see cref="Published.Parent"/>).
	/// </summary>
	public async Task<ReleaseStatus> GetBundleStatusAsync(Uri baseUri, string product, string fileName, Cancel ctx)
	{
		var read = await ReadRegistryAsync(baseUri, product, ctx).ConfigureAwait(false);
		if (read is not RegistryLoaded loaded)
			return StatusOf(product, read, _ => false);

		var bundles = loaded.Registry.Bundles;
		var amends = bundles
			.Where(
				b => b.File is not null && ChangelogKeys.IsSafeFileName(b.File) && BundleAmendMerger.IsAmendFile(b.File) && string.Equals(
					BundleAmendMerger.GetParentBundlePath(b.File),
					fileName,
					StringComparison.OrdinalIgnoreCase
				)
			)
			.OrderBy(b => BundleAmendMerger.GetAmendFileNumber(b.File!))
			.Select(b => new PublishedFile(b.File!, b.ETag))
			.ToList();

		var parent = bundles.FirstOrDefault(b => string.Equals(b.File, fileName, StringComparison.OrdinalIgnoreCase));
		return parent is null
			? new NotPublished(product) { Amends = amends }
			: new Published(product)
			{
				Parent = parent.File is not null && ChangelogKeys.IsSafeFileName(parent.File)
					? new PublishedFile(parent.File, parent.ETag)
					: null,
				Amends = amends
			};
	}

	/// <summary>
	/// Downloads one file that the registry listed (an amend sidecar from <see cref="Published.Amends"/>).
	/// <see cref="Failed"/> (or <see cref="NotFound"/> for a 404) when it cannot be read, including when the request times out.
	/// </summary>
	public async Task<FetchResult<CdnChangelogEntry>> FetchPublishedFileAsync(Uri baseUri, string product, PublishedFile file, Cancel ctx)
	{
		var download = await DownloadOrCacheBundleAsync(baseUri, product, file.File, file.ETag, ctx).ConfigureAwait(false);
		return download is Fetched<(string FileName, string Content)> { Value: var fetched }
			? new Fetched<CdnChangelogEntry>(new CdnChangelogEntry(fetched.FileName, fetched.Content))
			: Propagate<(string FileName, string Content), CdnChangelogEntry>(download);
	}

	/// <summary>
	/// Whether the published bundle registry of <paramref name="product"/> lists a bundle whose target is each of
	/// <paramref name="versions"/>. The registry is read once, however many versions are asked about.
	/// </summary>
	public async Task<IReadOnlyDictionary<string, ReleaseStatus>> GetVersionStatusesAsync(
		Uri baseUri,
		string product,
		IEnumerable<string> versions,
		Cancel ctx
	)
	{
		var read = await ReadRegistryAsync(baseUri, product, ctx).ConfigureAwait(false);
		return versions.Distinct(StringComparer.Ordinal).ToDictionary(
			version => version,
			version => StatusOf(
				product,
				read,
				registry => registry.Bundles.Any(
					b => b.File is not null && !BundleAmendMerger.IsAmendFile(b.File) && ChangelogVersionMatch.Matches(
						version,
						b.Target,
						b.File
					)
				)
			),
			StringComparer.Ordinal
		);
	}

	private static ReleaseStatus StatusOf(string product, RegistryRead read, Func<ChangelogRegistry, bool> isListed) => read switch
	{
		RegistryLoaded loaded => isListed(loaded.Registry) ? new Published(product) : new NotPublished(product),
		RegistryMissing => new NotPublished(product),
		RegistryUnreadable unreadable => new RegistryUnavailable(product, unreadable.Reason) { CanRetry = unreadable.CanRetry },
		_ => throw new InvalidOperationException("RegistryRead has no value")
	};

	/// <summary>
	/// Reads and checks <c>bundle/{product}/registry.json</c>. A 404 means the product has no published bundles.
	/// Anything unreadable, including a registry whose bundle list is missing or holds a null entry, is
	/// <see cref="RegistryUnreadable"/>, so callers never dereference a malformed payload.
	/// </summary>
	private async Task<RegistryRead> ReadRegistryAsync(Uri baseUri, string product, Cancel ctx)
	{
		if (!ChangelogKeys.IsValidProduct(product))
		{
			_logger.LogDebug("Invalid changelog product '{Product}': must be non-empty ASCII letters, digits, '_' or '-'", product);
			return new RegistryUnreadable($"'{product}' isn't a valid product name", CanRetry: false);
		}

		var registryUri = Combine(baseUri, [.. ChangelogKeys.BundleSegments(product), ChangelogKeys.RegistryFileName]);
		_logger.LogInformation("Fetching changelog registry {RegistryUri}", registryUri);
		string registryText;
		switch (await FetchTextAsync(registryUri, ctx).ConfigureAwait(false))
		{
			case NotFound:
				return new RegistryMissing();
			case Failed failed:
				_logger.LogDebug("Could not fetch the changelog registry from {RegistryUri}: {Cause}", registryUri, failed.Reason);
				return new RegistryUnreadable(ServiceDidNotRespond);
			case Fetched<string> fetchedText:
				registryText = fetchedText.Value;
				break;
			default:
				throw new InvalidOperationException("FetchResult has no value");
		}

		ChangelogRegistry? registry;
		try
		{
			registry = JsonSerializer.Deserialize(registryText, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
			if (!HasBundleList(registryText))
			{
				_logger.LogDebug("The changelog registry at {RegistryUri} has a missing or invalid bundle list", registryUri);
				return new RegistryUnreadable(ServiceReturnedBadData);
			}
		}
		catch (JsonException ex)
		{
			_logger.LogDebug(ex, "The changelog registry at {RegistryUri} is not valid JSON", registryUri);
			return new RegistryUnreadable(ServiceReturnedBadData);
		}

		if (registry is null)
		{
			_logger.LogDebug("The changelog registry at {RegistryUri} was empty or unparseable", registryUri);
			return new RegistryUnreadable(ServiceReturnedBadData);
		}

		if (registry.SchemaVersion > SupportedSchemaVersion)
		{
			_logger.LogDebug(
				"The changelog registry at {RegistryUri} uses schema version {SchemaVersion}, but this build only understands version {Supported}",
				registryUri,
				registry.SchemaVersion,
				SupportedSchemaVersion
			);
			return new RegistryUnreadable(
				"this version of docs-builder is too old to read the release notes service; update docs-builder",
				CanRetry: false
			);
		}

		// A JSON null deserializes into a non-nullable property, so the type system cannot be trusted here.
		if (registry.Bundles is null || registry.Bundles.Any(b => b is null))
		{
			_logger.LogDebug("The changelog registry at {RegistryUri} has a missing or invalid bundle list", registryUri);
			return new RegistryUnreadable(ServiceReturnedBadData);
		}

		return new RegistryLoaded(registry);
	}

	/// <summary>Why a release lookup failed, in the author's words. The URL and the error go to the log.</summary>
	private const string ServiceDidNotRespond = "the release notes service didn't respond";

	private const string ServiceReturnedBadData = "the release notes service returned unexpected data";

	/// <summary>
	/// Whether the registry JSON has a <c>bundles</c> array. The DTO defaults an omitted list to empty, which for a release decision would
	/// read as "nothing is published", so the payload itself is checked.
	/// </summary>
	private static bool HasBundleList(string registryText)
	{
		using var document = JsonDocument.Parse(registryText);
		return document.RootElement.ValueKind == JsonValueKind.Object
			&& document.RootElement.TryGetProperty("bundles", out var bundles)
			&& bundles.ValueKind == JsonValueKind.Array;
	}

	/// <summary>
	/// The product's opaque change token from the tree's shallow map, or null when the map is
	/// unavailable or does not list the product — in which case the caller fetches the per-product
	/// registry exactly as it did before the map existed.
	/// </summary>
	private async Task<string?> TryGetShallowTokenAsync(Uri baseUri, string product, Cancel ctx)
	{
		var lazyMap = _shallowMaps.GetOrAdd(
			baseUri.AbsoluteUri,
			_ => new Lazy<Task<FetchResult<Dictionary<string, string>>>>(() => FetchShallowMapAsync(baseUri, ctx))
		);
		FetchResult<Dictionary<string, string>> map;
		try
		{
			map = await lazyMap.Value.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// A genuinely canceled caller faults the cached Lazy for good (Lazy<Task<T>> caches the
			// faulted task forever), which would otherwise poison every later fetch for this base URI
			// within the same run. Evict it (only if it's still the same entry we faulted) so a future
			// call with a live token can retry.
			_ = _shallowMaps.TryRemove(new(baseUri.AbsoluteUri, lazyMap));
			throw;
		}
		// Not fetched (absent, failed) or not listing the product: the caller fetches the registry as it did before the map existed.
		if (map is not Fetched<Dictionary<string, string>> { Value: var tokens } || !tokens.TryGetValue(product, out var token))
			return null;

		// The token is opaque but becomes part of a local cache file name; anything that is not a
		// plain path segment is ignored rather than joined into a path.
		return ChangelogKeys.IsSafeFileName(token) ? token : null;
	}

	/// <summary>
	/// Fetches the tree's shallow map (<c>bundle/registry.json</c>) mapping each product folder to an
	/// opaque change token. Absent on pre-cutover CDNs (<see cref="NotFound"/>), unparseable or a transport error
	/// (<see cref="Failed"/>): the caller degrades to null so the run behaves exactly as it did before the map existed.
	/// </summary>
	private async Task<FetchResult<Dictionary<string, string>>> FetchShallowMapAsync(Uri baseUri, Cancel ctx)
	{
		var mapUri = Combine(baseUri, ["bundle", ChangelogKeys.RegistryFileName]);
		switch (await FetchTextAsync(mapUri, ctx).ConfigureAwait(false))
		{
			case NotFound notFound:
				_logger.LogDebug(
					"Shallow changelog map at {MapUri} is unavailable ({Message}); fetching every product registry as usual",
					mapUri,
					notFound.Description
				);
				return new NotFound($"No shallow changelog map at {mapUri}.");
			case Failed failed:
				// A client timeout is a failure like any other: it must not fault the shared lazy and take every subsequent product fetch down with it.
				_logger.LogDebug(
					"Shallow changelog map at {MapUri} is unavailable ({Message}); fetching every product registry as usual",
					mapUri,
					failed.Reason
				);
				return new Failed($"Could not fetch the shallow changelog map from {mapUri}: {failed.Reason}");
			case Fetched<string> { Value: var text }:
				try
				{
					var map = JsonSerializer.Deserialize(text, ChangelogRegistryJsonContext.Default.DictionaryStringString);
					return map is null
						? new Failed($"The shallow changelog map at {mapUri} was empty.")
						: new Fetched<Dictionary<string, string>>(map);
				}
				catch (JsonException ex)
				{
					_logger.LogDebug(
						"Shallow changelog map at {MapUri} is unavailable ({Message}); fetching every product registry as usual",
						mapUri,
						ex.Message
					);
					return new Failed($"The shallow changelog map at {mapUri} could not be parsed: {ex.Message}");
				}
			default:
				throw new InvalidOperationException("FetchResult has no value");
		}
	}

	/// <summary>
	/// The parsed registry from the token-keyed local cache, or null when there is no shallow token
	/// for the product, no cached copy for that token, or the cached copy no longer parses — every
	/// miss falls back to a normal registry fetch.
	/// </summary>
	private ChangelogRegistry? TryGetCachedRegistry(string product, string? shallowToken)
	{
		if (shallowToken is null)
			return null;

		var cached = TryGetCachedText(RegistryCacheKey(product, shallowToken));
		if (cached is null)
			return null;

		try
		{
			var registry = JsonSerializer.Deserialize(cached, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
			if (registry is not null)
				_logger.LogInformation(
					"Changelog folder 'bundle/{Product}' is unchanged per the shallow map; using the cached registry",
					product
				);
			return registry;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private async Task<List<(string FileName, string Content)>> DownloadBundlesAsync(
		Uri baseUri,
		string product,
		string? version,
		ChangelogRegistry registry,
		Action<string> emitWarning,
		Cancel ctx
	)
	{
		var selected = SelectBundles(version, registry.Bundles);
		var tasks = new List<Task<(string FileName, string Content)?>>(selected.Count);
		foreach (var bundle in selected)
		{
			var fileName = bundle.File;
			if (!ChangelogKeys.IsSafeFileName(fileName))
			{
				emitWarning($"Changelog registry for '{product}' lists an invalid bundle file name '{fileName}'; skipping.");
				continue;
			}

			tasks.Add(DownloadOrWarnAsync(baseUri, product, fileName, bundle.ETag, emitWarning, ctx));
		}

		var results = await Task.WhenAll(tasks).ConfigureAwait(false);
		return results.Where(r => r is not null).Select(r => r!.Value).ToList();
	}

	/// <summary>One bundle of many: a bundle that is missing or cannot be downloaded is a warning that names it and its URL, and the others carry on.</summary>
	private async Task<(string FileName, string Content)?> DownloadOrWarnAsync(
		Uri baseUri,
		string product,
		string fileName,
		string? etag,
		Action<string> emitWarning,
		Cancel ctx
	)
	{
		switch (await DownloadOrCacheBundleAsync(baseUri, product, fileName, etag, ctx).ConfigureAwait(false))
		{
			case Fetched<(string FileName, string Content)> fetched:
				return fetched.Value;
			case NotFound notFound:
				emitWarning(notFound.Description);
				return null;
			case Failed failed:
				emitWarning(failed.Reason);
				return null;
			default:
				throw new InvalidOperationException("FetchResult has no value");
		}
	}

	/// <summary>
	/// The bundle from the local cache, or downloaded. A bundle the CDN does not serve (404) is <see cref="NotFound"/> and any other failure
	/// (including a client timeout) is <see cref="Failed"/>; both carry the same message, which names the bundle, the product and the URL.
	/// </summary>
	private async Task<FetchResult<(string FileName, string Content)>> DownloadOrCacheBundleAsync(
		Uri baseUri,
		string product,
		string fileName,
		string? etag,
		Cancel ctx
	)
	{
		var cached = TryGetCachedBundle(product, fileName, etag);
		if (cached is not null)
		{
			_logger.LogInformation("Using locally cached bundle '{FileName}' for '{Product}'", fileName, product);
			return new Fetched<(string FileName, string Content)>((fileName, cached));
		}

		var bundleUri = Combine(baseUri, [.. ChangelogKeys.BundleSegments(product), fileName]);
		switch (await FetchTextAsync(bundleUri, ctx).ConfigureAwait(false))
		{
			case Fetched<string> { Value: var content }:
				WriteCachedBundle(product, fileName, etag, content);
				return new Fetched<(string FileName, string Content)>((fileName, content));
			case NotFound notFound:
				return new NotFound(
					$"Could not fetch changelog bundle '{fileName}' for '{product}' from {bundleUri}: {notFound.Description}"
				);
			case Failed failed:
				return new Failed($"Could not fetch changelog bundle '{fileName}' for '{product}' from {bundleUri}: {failed.Reason}");
			default:
				throw new InvalidOperationException("FetchResult has no value");
		}
	}

	/// <summary>
	/// Registry entries to download. When a single version is requested, only matching entries are
	/// selected; the directive re-applies the same match after load, so this is purely a fetch
	/// optimization. An amend sidecar is additionally selected when its parent bundle matches:
	/// amends published before products were copied from the parent carry a null registry
	/// <c>target</c> and a file name (<c>{name}.amend-{N}.yaml</c>) the version can never equal, and the
	/// post-load re-match cannot rescue an amend that was never fetched.
	/// </summary>
	private static List<ChangelogRegistryBundle> SelectBundles(string? version, IReadOnlyList<ChangelogRegistryBundle> bundles)
	{
		if (string.IsNullOrWhiteSpace(version))
			return [.. bundles];

		var selected = bundles.Where(b => ChangelogVersionMatch.Matches(version, b.Target, b.File)).ToList();

		var selectedFiles = new HashSet<string>(selected.Select(b => b.File).OfType<string>(), StringComparer.OrdinalIgnoreCase);

		foreach (var bundle in bundles)
		{
			if (bundle.File is null || selectedFiles.Contains(bundle.File) || !BundleAmendMerger.IsAmendFile(bundle.File))
				continue;

			var parentFile = BundleAmendMerger.GetParentBundlePath(bundle.File);
			if (parentFile is not null && selectedFiles.Contains(parentFile))
				selected.Add(bundle);
		}

		return selected;
	}

	private async Task<FetchResult<string>> FetchTextAsync(Uri uri, Cancel ctx)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, uri);
		return await HttpFetch.GetStringAsync(_httpClient, request, ctx).ConfigureAwait(false);
	}

	private static FetchResult<TOut> Propagate<TIn, TOut>(FetchResult<TIn> result) => result switch
	{
		NotFound notFound => notFound,
		Failed failed => failed,
		_ => throw new InvalidOperationException("Only a NotFound or a Failed result carries over to another payload")
	};

	private static Uri Combine(Uri baseUri, IReadOnlyList<string> segments)
	{
		var basePath = baseUri.AbsoluteUri.TrimEnd('/');
		var suffix = string.Join('/', segments.Select(Uri.EscapeDataString));
		return new Uri($"{basePath}/{suffix}");
	}

	private string? TryGetCachedBundle(string product, string fileName, string? etag) =>
		string.IsNullOrWhiteSpace(etag) ? null : TryGetCachedText(BundleCacheKey(product, fileName, etag));

	private void WriteCachedBundle(string product, string fileName, string? etag, string content)
	{
		if (!string.IsNullOrWhiteSpace(etag))
			WriteCachedText(BundleCacheKey(product, fileName, etag), content);
	}

	private string? TryGetCachedText(string cacheKey)
	{
		if (_memoryCache.TryGetValue(cacheKey, out var cached))
			return cached;

		var cachePath = CachePath(cacheKey);
		if (!_fileSystem.File.Exists(cachePath))
			return null;

		try
		{
			var content = _fileSystem.File.ReadAllText(cachePath);
			_ = _memoryCache.TryAdd(cacheKey, content);
			return content;
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Failed to read cached changelog file {CachePath}", cachePath);
			return null;
		}
	}

	private void WriteCachedText(string cacheKey, string content)
	{
		_ = _memoryCache.TryAdd(cacheKey, content);

		var cachePath = CachePath(cacheKey);
		if (_fileSystem.File.Exists(cachePath))
			return;

		try
		{
			_ = _fileSystem.Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
			_fileSystem.File.WriteAllText(cachePath, content);
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Failed to write cached changelog file {CachePath}", cachePath);
		}
	}

	private static string BundleCacheKey(string product, string fileName, string etag) => $"changelog-{product}-{fileName}-{etag}";

	/// <summary>
	/// Registry cache entries embed the shallow token in the key: a token mismatch is simply a cache
	/// miss under the new key, which re-fetches and records the fresh registry alongside it — the same
	/// convention the ETag-keyed bundle cache follows.
	/// </summary>
	private static string RegistryCacheKey(string product, string token) => $"registry-{product}-{token}";

	private static string CachePath(string cacheKey) => Path.Join(Paths.ApplicationData.FullName, "changelog-bundles", cacheKey);

	/// <summary>
	/// Disposes the per-instance <see cref="HttpClient"/> created for an injected handler. The shared
	/// production client (<see cref="SharedHttpClient"/>) is process-lived and intentionally not disposed.
	/// </summary>
	public void Dispose()
	{
		_ownedHttpClient?.Dispose();
		GC.SuppressFinalize(this);
	}
}
