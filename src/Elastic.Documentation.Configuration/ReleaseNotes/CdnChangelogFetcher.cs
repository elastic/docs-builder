// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Net;
using System.Text.Json;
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
/// unreachable degrades to exactly the pre-map behavior: every product registry is fetched. A loaded map that does
/// not list a best-effort (inferred) product ends that product's fetch without a request, since it only returned 404.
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
	private readonly ConcurrentDictionary<string, Lazy<Task<Dictionary<string, string>?>>> _shallowMaps = new(StringComparer.Ordinal);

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
	/// Returns an empty list on a registry-level failure.
	/// </summary>
	public async Task<IReadOnlyList<LoadedBundle>> FetchAsync(
		Uri baseUri,
		string product,
		string? version,
		Action<string> emitError,
		Action<string> emitWarning,
		Cancel ctx,
		Action<string>? emitNotFound = null,
		bool trustShallowMapForAbsence = false
	)
	{
		emitNotFound ??= emitError;

		// Defense-in-depth mirroring the entry fetcher's pool validation: reject anything the producer
		// would have refused to upload before building the URI, so normalization (e.g. a ".." product)
		// cannot redirect the fetch outside the bundle layout.
		if (!ChangelogKeys.IsValidProduct(product))
		{
			emitError($"Invalid changelog product '{product}': must be non-empty ASCII letters, digits, '_' or '-'.");
			return [];
		}

		var registryUri = Combine(baseUri, [.. ChangelogKeys.BundleSegments(product), ChangelogKeys.RegistryFileName]);
		var shallow = await TryGetShallowTokenAsync(baseUri, product, ctx).ConfigureAwait(false);
		var shallowToken = shallow.Token;

		// A best-effort product the map does not list has no folder to fetch: skip the request that would only return 404.
		if (trustShallowMapForAbsence && shallow.MapLoadedWithoutProduct)
		{
			emitNotFound($"No CDN registry found for product '{product}' at {registryUri} (not in the shallow map).");
			return [];
		}

		var registry = TryGetCachedRegistry(product, shallowToken);
		if (registry is null)
		{
			try
			{
				_logger.LogInformation("Fetching changelog registry {RegistryUri}", registryUri);
				var registryText = await FetchTextAsync(registryUri, ctx).ConfigureAwait(false);
				registry = JsonSerializer.Deserialize(registryText, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
				if (registry is not null && shallowToken is not null)
					WriteCachedText(RegistryCacheKey(product, shallowToken), registryText);
			}
			catch (Exception ex) when (ex is not OperationCanceledException || !ctx.IsCancellationRequested)
			{
				// True caller cancellation (IsCancellationRequested == true) is re-thrown by the filter above.
				// HttpClient.Timeout fires TaskCanceledException with IsCancellationRequested == false — treat
				// it as a non-fatal fetch error so inferred-product builds don't fault on CDN timeouts.
				if (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound })
					emitNotFound($"No CDN registry found for product '{product}' at {registryUri} (404).");
				else
					emitError($"Could not fetch changelog registry for product '{product}' from {registryUri}: {ex.Message}");
				return [];
			}

			if (registry is null)
			{
				emitError($"Changelog registry for product '{product}' at {registryUri} was empty or unparseable.");
				return [];
			}
		}

		if (registry.SchemaVersion > SupportedSchemaVersion)
		{
			emitError(
				$"Changelog registry for product '{product}' uses schema version {registry.SchemaVersion}, but this build only understands version {SupportedSchemaVersion}. Update docs-builder."
			);
			return [];
		}

		var contents = await DownloadBundlesAsync(baseUri, product, version, registry, emitWarning, ctx).ConfigureAwait(false);
		if (contents.Count == 0)
		{
			_logger.LogInformation("No usable changelog bundles fetched for {Product} from {BaseUri}", product, baseUri);
			return [];
		}

		return _bundleLoader.LoadBundlesFromContent(contents, emitWarning);
	}

	/// <summary>
	/// Fetches a single parent bundle and its listed <c>{name}.amend-N</c> sidecars from the
	/// product tree. Reads <c>bundle/{product}/registry.json</c> (the scrubber-maintained bundle
	/// index, not the changelog-entry pool) so sibling amends can be enumerated without downloading
	/// the rest of the catalog. Returns <c>null</c> after emitting an error when the registry cannot
	/// be read, the file is not listed, or a listed parent/amend cannot be fetched.
	/// </summary>
	public async Task<CdnNamedBundle?> FetchNamedBundleAsync(
		Uri baseUri,
		string product,
		string fileName,
		Action<string> emitError,
		Cancel ctx
	)
	{
		if (!ChangelogKeys.IsValidProduct(product))
		{
			_logger.LogDebug("Invalid changelog product '{Product}': must be non-empty ASCII letters, digits, '_' or '-'", product);
			emitError($"'{product}' isn't a valid product name.");
			return null;
		}

		if (!ChangelogKeys.IsSafeFileName(fileName))
		{
			_logger.LogDebug("Invalid changelog bundle file name '{FileName}'", fileName);
			emitError($"'{fileName}' isn't a valid release notes file name.");
			return null;
		}

		var registryUri = Combine(baseUri, [.. ChangelogKeys.BundleSegments(product), ChangelogKeys.RegistryFileName]);

		ChangelogRegistry? registry;
		try
		{
			_logger.LogInformation("Fetching changelog registry {RegistryUri}", registryUri);
			var registryText = await FetchTextAsync(registryUri, ctx).ConfigureAwait(false);
			registry = JsonSerializer.Deserialize(registryText, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
		}
		catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			_logger.LogDebug(ex, "No changelog registry is published for product '{Product}' at {RegistryUri}", product, registryUri);
			emitError($"Nothing is published for '{product}' yet. Check the product name.");
			return null;
		}
		catch (JsonException ex)
		{
			_logger.LogDebug(ex, "The changelog registry for product '{Product}' at {RegistryUri} is not valid JSON", product, registryUri);
			emitError("The release notes service returned unexpected data. Try again later; if it keeps happening, tell the docs team.");
			return null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogDebug(ex, "Could not fetch the changelog registry for product '{Product}' from {RegistryUri}", product, registryUri);
			emitError(
				$"Couldn't get the published release notes for {product} because the release notes service didn't respond. Try again in a few minutes."
			);
			return null;
		}

		if (registry is null)
		{
			_logger.LogDebug(
				"The changelog registry for product '{Product}' at {RegistryUri} was empty or unparseable",
				product,
				registryUri
			);
			emitError("The release notes service returned unexpected data. Try again later; if it keeps happening, tell the docs team.");
			return null;
		}

		if (registry.SchemaVersion > SupportedSchemaVersion)
		{
			_logger.LogDebug(
				"The changelog registry for product '{Product}' uses schema version {SchemaVersion}, but this build only understands version {Supported}",
				product,
				registry.SchemaVersion,
				SupportedSchemaVersion
			);
			emitError("This version of docs-builder is too old to read the release notes service. Update docs-builder and try again.");
			return null;
		}

		var listed = registry.Bundles.Where(b => ChangelogKeys.IsSafeFileName(b.File)).ToList();

		var parentEntry = listed.Find(b => string.Equals(b.File, fileName, StringComparison.OrdinalIgnoreCase));
		if (parentEntry?.File is null)
		{
			emitError($"'{fileName}' isn't published for {product}. Check the file name.");
			return null;
		}

		var parent = await DownloadOrCacheBundleAsync(baseUri, product, parentEntry.File, parentEntry.ETag, emitError, ctx).ConfigureAwait(
			false
		);
		if (parent is null)
			return null;

		var amendEntries = listed
			.Where(
				b => b.File is not null && BundleAmendMerger.IsAmendFile(b.File) && string.Equals(
					BundleAmendMerger.GetParentBundlePath(b.File),
					parent.Value.FileName,
					StringComparison.OrdinalIgnoreCase
				)
			)
			.OrderBy(b => BundleAmendMerger.GetAmendFileNumber(b.File!))
			.ToList();

		var amends = new List<CdnChangelogEntry>(amendEntries.Count);
		foreach (var amend in amendEntries)
		{
			ctx.ThrowIfCancellationRequested();
			var fetched = await DownloadOrCacheBundleAsync(baseUri, product, amend.File!, amend.ETag, emitError, ctx).ConfigureAwait(false);
			if (fetched is null)
				return null;
			amends.Add(new CdnChangelogEntry(fetched.Value.FileName, fetched.Value.Content));
		}

		return new CdnNamedBundle(parent.Value.FileName, parent.Value.Content, amends);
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
	/// Returns <c>null</c> after emitting an error when it cannot be read, including when the request times out.
	/// </summary>
	public async Task<CdnChangelogEntry?> FetchPublishedFileAsync(
		Uri baseUri,
		string product,
		PublishedFile file,
		Action<string> emitError,
		Cancel ctx
	)
	{
		var fetched = await DownloadOrCacheBundleAsync(baseUri, product, file.File, file.ETag, emitError, ctx).ConfigureAwait(false);
		return fetched is null ? null : new CdnChangelogEntry(fetched.Value.FileName, fetched.Value.Content);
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
		ChangelogRegistry? registry;
		try
		{
			_logger.LogInformation("Fetching changelog registry {RegistryUri}", registryUri);
			var registryText = await FetchTextAsync(registryUri, ctx).ConfigureAwait(false);
			registry = JsonSerializer.Deserialize(registryText, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
			if (!HasBundleList(registryText))
			{
				_logger.LogDebug("The changelog registry at {RegistryUri} has a missing or invalid bundle list", registryUri);
				return new RegistryUnreadable(ServiceReturnedBadData);
			}
		}
		catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			return new RegistryMissing();
		}
		catch (JsonException ex)
		{
			_logger.LogDebug(ex, "The changelog registry at {RegistryUri} is not valid JSON", registryUri);
			return new RegistryUnreadable(ServiceReturnedBadData);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !ctx.IsCancellationRequested)
		{
			_logger.LogDebug(ex, "Could not fetch the changelog registry from {RegistryUri}", registryUri);
			return new RegistryUnreadable(ServiceDidNotRespond);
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
	private readonly record struct ShallowLookup(string? Token, bool MapLoadedWithoutProduct);

	private async Task<ShallowLookup> TryGetShallowTokenAsync(Uri baseUri, string product, Cancel ctx)
	{
		var lazyMap = _shallowMaps.GetOrAdd(
			baseUri.AbsoluteUri,
			_ => new Lazy<Task<Dictionary<string, string>?>>(() => FetchShallowMapAsync(baseUri, ctx))
		);
		Dictionary<string, string>? map;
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
		if (map is null)
			return new ShallowLookup(null, false);
		if (!map.TryGetValue(product, out var token))
			return new ShallowLookup(null, map.Count > 0);

		// The token is opaque but becomes part of a local cache file name; anything that is not a
		// plain path segment is ignored rather than joined into a path.
		return new ShallowLookup(ChangelogKeys.IsSafeFileName(token) ? token : null, false);
	}

	/// <summary>
	/// Fetches the tree's shallow map (<c>bundle/registry.json</c>) mapping each product folder to an
	/// opaque change token. Every failure — absent on pre-cutover CDNs, unparseable, transport — degrades
	/// to null so the run behaves exactly as it did before the map existed.
	/// </summary>
	private async Task<Dictionary<string, string>?> FetchShallowMapAsync(Uri baseUri, Cancel ctx)
	{
		var mapUri = Combine(baseUri, ["bundle", ChangelogKeys.RegistryFileName]);
		try
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, mapUri);
			using var response = await _httpClient.SendAsync(request, ctx).ConfigureAwait(false);
			_ = response.EnsureSuccessStatusCode();
			await using var stream = await response.Content.ReadAsStreamAsync(ctx).ConfigureAwait(false);
			return await JsonSerializer.DeserializeAsync(
				stream,
				ChangelogRegistryJsonContext.Default.DictionaryStringString,
				ctx
			).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!ctx.IsCancellationRequested)
		{
			// HttpClient surfaces its own request timeout as a TaskCanceledException even when the
			// caller's token was never signaled — that must degrade like any other transport failure,
			// not fault the shared lazy and take every subsequent product fetch down with it.
			_logger.LogDebug("Shallow changelog map at {MapUri} timed out; fetching every product registry as usual", mapUri);
			return null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogDebug(
				"Shallow changelog map at {MapUri} is unavailable ({Message}); fetching every product registry as usual",
				mapUri,
				ex.Message
			);
			return null;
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

			tasks.Add(DownloadOrCacheBundleAsync(baseUri, product, fileName, bundle.ETag, emitWarning, ctx));
		}

		var results = await Task.WhenAll(tasks).ConfigureAwait(false);
		return results.Where(r => r is not null).Select(r => r!.Value).ToList();
	}

	private async Task<(string FileName, string Content)?> DownloadOrCacheBundleAsync(
		Uri baseUri,
		string product,
		string fileName,
		string? etag,
		Action<string> emitWarning,
		Cancel ctx
	)
	{
		var cached = TryGetCachedBundle(product, fileName, etag);
		if (cached is not null)
		{
			_logger.LogInformation("Using locally cached bundle '{FileName}' for '{Product}'", fileName, product);
			return (fileName, cached);
		}

		var bundleUri = Combine(baseUri, [.. ChangelogKeys.BundleSegments(product), fileName]);
		try
		{
			var content = await FetchTextAsync(bundleUri, ctx).ConfigureAwait(false);
			WriteCachedBundle(product, fileName, etag, content);
			return (fileName, content);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !ctx.IsCancellationRequested)
		{
			// HttpClient.Timeout surfaces as a TaskCanceledException while the caller has not cancelled: a failed download, not a cancellation.
			emitWarning($"Could not fetch changelog bundle '{fileName}' for '{product}' from {bundleUri}: {ex.Message}");
			return null;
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

	private async Task<string> FetchTextAsync(Uri uri, Cancel ctx)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, uri);
		using var response = await _httpClient.SendAsync(request, ctx).ConfigureAwait(false);
		_ = response.EnsureSuccessStatusCode();
		return await response.Content.ReadAsStringAsync(ctx).ConfigureAwait(false);
	}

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
