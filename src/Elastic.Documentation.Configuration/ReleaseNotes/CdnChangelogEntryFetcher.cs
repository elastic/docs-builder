// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.Json;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Http;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>
/// One downloaded changelog entry: the registry file name and its raw YAML content.
/// </summary>
public readonly record struct CdnChangelogEntry(string FileName, string Content);

/// <summary>
/// Fetches the individual (scrubbed) changelog entries for a single authoring org/repo/branch pool from
/// the public CDN, for the <c>changelog bundle</c> command when sourcing entries from S3 rather than a
/// local folder. It reads <c>{base}/changelog/{org}/{repo}/{branch}/registry.json</c> to enumerate entries
/// and downloads each <c>{base}/changelog/{org}/{repo}/{branch}/{file}</c> as raw YAML; the bundle command
/// then applies its usual filter (products / prs / issues) to the downloaded set.
/// </summary>
/// <remarks>
/// <para>
/// A registry that cannot be fetched or parsed is a hard error (the caller gets an empty list and an
/// emitted error). An individual entry that the registry lists but the CDN does not yet serve is
/// retried a few times with short backoff (and cache-busting, to defeat any CloudFront negative-cache)
/// to ride out the brief upload→scrub→propagate window. If it still cannot be fetched after the retry
/// budget it is escalated to an error, not skipped: the registry asserts the entry exists (uploads
/// never prune) and scrubbing is sub-second, so a persistent miss is a real pipeline problem and
/// silently shipping an incomplete release bundle is worse than failing the run.
/// </para>
/// </remarks>
public sealed class CdnChangelogEntryFetcher : IDisposable
{
	private const int MaxParallelEntryFetches = 32;

	private const int SupportedSchemaVersion = 1;

	/// <summary>Total GET attempts per entry (1 initial + retries). ~3.5s budget at the default backoff.</summary>
	private const int DefaultMaxAttempts = 4;
	private const int BaseRetryDelayMs = 500;
	private const int MaxRetryDelayMs = 2000;

	/// <summary>
	/// Bounds an individual registry/entry HTTP request so a stalled CDN connection cannot hang a bundle run.
	/// </summary>
	private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(30);

	/// <summary>
	/// Process-wide client shared by every fetcher built for the production (no injected handler) path.
	/// <see cref="HttpClient"/> is thread-safe and intended to be long-lived; a single static instance avoids
	/// leaking a socket handle per fetch, and <see cref="SocketsHttpHandler.PooledConnectionLifetime"/>
	/// bounds DNS staleness. It is intentionally never disposed — it lives for the lifetime of the process.
	/// </summary>
	private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
	{
		AutomaticDecompression = DecompressionMethods.All,
		PooledConnectionLifetime = TimeSpan.FromMinutes(5)
	})
	{ Timeout = FetchTimeout };

	private readonly ILogger _logger;
	private readonly HttpClient _httpClient;
	private readonly int _maxAttempts;
	private readonly Func<TimeSpan, Cancel, Task> _sleep;

	/// <summary>
	/// Non-null only when a caller injects its own <see cref="HttpMessageHandler"/> (tests): in that case we
	/// own a per-instance client and must dispose it. On the production path <see cref="_httpClient"/> points
	/// at <see cref="SharedHttpClient"/>, which is never disposed.
	/// </summary>
	private readonly HttpClient? _ownedHttpClient;

	public CdnChangelogEntryFetcher(
		ILoggerFactory logFactory,
		HttpMessageHandler? handler = null,
		int maxAttempts = DefaultMaxAttempts,
		Func<TimeSpan, Cancel, Task>? sleep = null
	)
	{
		_logger = logFactory.CreateLogger<CdnChangelogEntryFetcher>();
		_maxAttempts = maxAttempts < 1 ? DefaultMaxAttempts : maxAttempts;
		_sleep = sleep ?? DefaultSleepAsync;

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
	/// Downloads the changelog entries for the authoring <paramref name="org"/>/<paramref name="repo"/>/<paramref name="branch"/>
	/// pool from the CDN at <paramref name="baseUri"/>. Returns an empty list after emitting an error when
	/// the registry cannot be read or when a registry-listed entry cannot be fetched within the retry budget.
	/// A registry that answers 404 goes to <paramref name="emitRegistryNotFound"/> instead of <paramref name="emitError"/> when it is given.
	/// Entries are returned in registry order; the caller owns filtering and de-duplication.
	/// </summary>
	public async Task<IReadOnlyList<CdnChangelogEntry>> FetchAsync(
		Uri baseUri,
		string org,
		string repo,
		string branch,
		Action<string> emitError,
		Action<string> emitWarning,
		Cancel ctx,
		Action<string>? emitRegistryNotFound = null
	)
	{
		var poolLabel = $"{org}/{repo}/{branch}";

		// Defense-in-depth: org/repo come from config and branch from config or CLI on the consumer side.
		// Reject anything the producer would have refused to upload before building the URI, so it cannot
		// normalize a "../" into a different changelog pool than intended.
		if (!ChangelogKeys.IsValidOrg(org) || !ChangelogKeys.IsValidRepo(repo) || !ChangelogKeys.IsValidBranch(branch))
		{
			emitError(
				$"Invalid changelog pool '{poolLabel}': the org, repo, and each '/'-delimited branch segment must be non-empty ASCII letters, digits, '.', '_' or '-' (org allows only letters, digits and '-') and must not be '.' or '..'."
			);
			return [];
		}

		var poolSegments = ChangelogKeys.PoolSegments(org, repo, branch);
		var registryUri = CombineSegments(baseUri, [.. poolSegments, ChangelogKeys.RegistryFileName]);

		ChangelogRegistry? registry;
		switch (await FetchRegistryTextAsync(registryUri, ctx).ConfigureAwait(false))
		{
			case NotFound when emitRegistryNotFound is not null:
				emitRegistryNotFound(
					$"No changelog entry registry for '{poolLabel}' exists at {registryUri}: the repository publishes no entry pool."
				);
				return [];
			case NotFound notFound:
				emitError($"Could not fetch changelog entry registry for '{poolLabel}' from {registryUri}: {notFound.Description}");
				return [];
			case Failed failed:
				emitError($"Could not fetch changelog entry registry for '{poolLabel}' from {registryUri}: {failed.Reason}");
				return [];
			case Fetched<string> { Value: var registryText }:
				try
				{
					registry = JsonSerializer.Deserialize(registryText, ChangelogRegistryJsonContext.Default.ChangelogRegistry);
				}
				catch (JsonException ex)
				{
					emitError($"Could not fetch changelog entry registry for '{poolLabel}' from {registryUri}: {ex.Message}");
					return [];
				}
				break;
			default:
				throw new InvalidOperationException("FetchResult has no value");
		}

		if (registry is null)
		{
			emitError($"Changelog entry registry for '{poolLabel}' at {registryUri} was empty or unparseable.");
			return [];
		}

		if (registry.SchemaVersion > SupportedSchemaVersion)
		{
			emitError(
				$"Changelog entry registry for '{poolLabel}' uses schema version {registry.SchemaVersion}, but this build only understands version {SupportedSchemaVersion}. Update docs-builder."
			);
			return [];
		}

		var fileNames = new List<string>(registry.Bundles.Count);
		foreach (var entry in registry.Bundles)
		{
			if (ChangelogKeys.IsSafeFileName(entry.File))
				fileNames.Add(entry.File);
			else
				emitWarning($"Changelog entry registry for '{poolLabel}' lists an invalid file name '{entry.File}'; skipping.");
		}

		// A pool holds hundreds of entries and each is one round trip, so they are fetched in parallel. The results
		// keep the registry order, and the first entry in that order that cannot be fetched is the one reported.
		var results = new FetchResult<string>[fileNames.Count];
		using var gate = new SemaphoreSlim(MaxParallelEntryFetches);
		await Task.WhenAll(fileNames.Select(async (fileName, index) =>
		{
			await gate.WaitAsync(ctx).ConfigureAwait(false);
			try
			{
				var entryUri = CombineSegments(baseUri, [.. poolSegments, fileName]);
				results[index] = await TryFetchEntryAsync(entryUri, fileName, poolLabel, ctx).ConfigureAwait(false);
			}
			finally
			{
				_ = gate.Release();
			}
		})).ConfigureAwait(false);

		var entries = new List<CdnChangelogEntry>(fileNames.Count);
		for (var i = 0; i < fileNames.Count; i++)
		{
			if (results[i] is Fetched<string> { Value: var content })
			{
				entries.Add(new CdnChangelogEntry(fileNames[i], content));
				continue;
			}

			// The registry lists this entry, so it exists in the private bucket and should have been
			// scrubbed to the public one within milliseconds. Still missing after the retry budget means
			// a genuine propagation/scrub failure — fail rather than ship a bundle missing this entry.
			// A 404 here contradicts the registry, so it is a failed fetch of an entry that must exist, not an absent one.
			var entryUri = CombineSegments(baseUri, [.. poolSegments, fileNames[i]]);
			emitError(
				$"Changelog entry '{fileNames[i]}' for '{poolLabel}' is listed in the registry but could not be fetched from {entryUri} after {_maxAttempts} attempt(s): {CauseOf(results[i])}. " +
					"The scrubbed copy may not have propagated to the CDN yet; retry shortly, and if it persists check the changelog scrubber pipeline."
			);
			return [];
		}

		_logger.LogInformation("Fetched {Count} changelog entry(ies) for {Pool} from {BaseUri}", entries.Count, poolLabel, baseUri);
		return entries;
	}

	/// <summary>
	/// Fetches one changelog entry directly from the CDN by its key (<c>{base}/changelog/{org}/{repo}/{branch}/{fileName}</c>)
	/// without consulting the pool registry. The caller explicitly requested it, so a 404 is <see cref="NotFound"/> (reported at once, not
	/// retried), a permanent client error is <see cref="Failed"/> at once, and 5xx / transport errors use the normal retry budget before they
	/// are <see cref="Failed"/>. An invalid pool or file name is <see cref="Failed"/> without a request. The description or reason is the message
	/// for the author.
	/// </summary>
	public async Task<FetchResult<CdnChangelogEntry>> FetchNamedEntryAsync(
		Uri baseUri,
		string org,
		string repo,
		string branch,
		string fileName,
		Cancel ctx
	)
	{
		var poolLabel = $"{org}/{repo}/{branch}";

		if (!ChangelogKeys.IsValidOrg(org) || !ChangelogKeys.IsValidRepo(repo) || !ChangelogKeys.IsValidBranch(branch))
		{
			return new Failed(
				$"Invalid changelog pool '{poolLabel}': the org, repo, and each '/'-delimited branch segment must be non-empty ASCII letters, digits, '.', '_' or '-' (org allows only letters, digits and '-') and must not be '.' or '..'."
			);
		}

		if (!ChangelogKeys.IsSafeFileName(fileName))
			return new Failed($"Requested changelog entry '{fileName}' is not a valid file name for pool '{poolLabel}'.");

		var entryUri = CombineSegments(baseUri, [.. ChangelogKeys.PoolSegments(org, repo, branch), fileName]);
		var fetch = await TryFetchNamedEntryAsync(entryUri, fileName, poolLabel, ctx).ConfigureAwait(false);

		// Explicit path-list request: a miss is a pipeline error (wrong name, not uploaded, or renamed).
		var message = fetch switch
		{
			Fetched<string> => null,
			_ =>
				$"Changelog entry '{fileName}' for '{poolLabel}' could not be fetched from {entryUri}: {CauseOf(fetch)}. "
					+ "Ensure the entry was uploaded (changelog ci upload), or pass --force-local / --directory to bundle local files instead."
		};
		return fetch switch
		{
			Fetched<string> { Value: var content } => new Fetched<CdnChangelogEntry>(new CdnChangelogEntry(fileName, content)),
			NotFound => new NotFound(message!),
			Failed failed => new Failed(message!) { Status = failed.Status },
			_ => throw new InvalidOperationException("FetchResult has no value")
		};
	}

	/// <summary>
	/// Fetches a single explicitly-requested entry. A 404 is surfaced immediately (not retried) because the
	/// caller knows the entry should exist; 5xx and transport errors use the normal retry budget.
	/// Permanent client errors (4xx other than 404) also fail immediately without retry.
	/// </summary>
	private async Task<FetchResult<string>> TryFetchNamedEntryAsync(Uri uri, string fileName, string poolLabel, Cancel ctx)
	{
		FetchResult<string> last = new Failed("No attempt was made.");

		for (var attempt = 1; attempt <= _maxAttempts; attempt++)
		{
			ctx.ThrowIfCancellationRequested();
			last = await FetchEntryOnceAsync(uri, attempt, ctx).ConfigureAwait(false);
			switch (last)
			{
				case Fetched<string>:
					if (attempt > 1)
						_logger.LogInformation(
							"Fetched changelog entry '{File}' for {Pool} on attempt {Attempt}/{Max}",
							fileName,
							poolLabel,
							attempt,
							_maxAttempts
						);
					return last;
				case NotFound:
					return new NotFound("404 Not Found — entry does not exist in the pool");
				case Failed { Status: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError }:
					// Permanent client errors (4xx — 404 is handled above as not found) must not be retried.
					return last;
			}

			if (attempt >= _maxAttempts)
				break;

			var delay = RetryDelay(attempt);
			_logger.LogDebug(
				"Changelog entry '{File}' for {Pool} not yet available (attempt {Attempt}/{Max}: {Error}); retrying in {Delay}",
				fileName,
				poolLabel,
				attempt,
				_maxAttempts,
				CauseOf(last),
				delay
			);
			await _sleep(delay, ctx).ConfigureAwait(false);
		}

		return last;
	}

	/// <summary>One GET of an entry. A retry (attempt above 1) is cache-busted so a CloudFront-cached 404 cannot pin the result for the whole window.</summary>
	private async Task<FetchResult<string>> FetchEntryOnceAsync(Uri uri, int attempt, Cancel ctx)
	{
		// Only bust the cache on retries: the first hit should use the CDN cache normally (the common,
		// already-propagated case); retries explicitly want to bypass any cached 404.
		var requestUri = attempt > 1 ? WithCacheBuster(uri) : uri;
		using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
		if (attempt > 1)
			_ = request.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
		return await HttpFetch.GetStringAsync(_httpClient, request, ctx).ConfigureAwait(false);
	}

	private static string CauseOf(FetchResult<string> result) => result switch
	{
		NotFound notFound => notFound.Description,
		Failed failed => failed.Reason,
		_ => throw new InvalidOperationException("Only a NotFound or a Failed result has a cause")
	};

	/// <summary>
	/// Probes for a PR's changelog entry by number. <see cref="NotFound"/> when the entry does not exist (404);
	/// this is the normal "no changelog for this PR" case and is not an error. Transient failures
	/// (5xx, timeouts, transport errors) are retried with the same budget as other fetches and are <see cref="Failed"/>
	/// when it runs out: an entry that could not be probed is not an entry that does not exist.
	/// </summary>
	public async Task<FetchResult<CdnChangelogEntry>> FetchPrEntryAsync(
		Uri baseUri,
		string org,
		string repo,
		string branch,
		int prNumber,
		Cancel ctx
	)
	{
		var fileName = ChangelogFileName.Canonical(prNumber);
		var poolSegments = ChangelogKeys.PoolSegments(org, repo, branch);
		var uri = CombineSegments(baseUri, [.. poolSegments, fileName]);
		var poolLabel = $"{org}/{repo}/{branch}";
		return await TryProbeEntryAsync(uri, fileName, poolLabel, ctx).ConfigureAwait(false) switch
		{
			Fetched<string> { Value: var content } => new Fetched<CdnChangelogEntry>(new CdnChangelogEntry(fileName, content)),
			NotFound => new NotFound($"No changelog entry '{fileName}' exists for {poolLabel} at {uri}."),
			Failed failed =>
				new Failed($"Transient failure probing changelog entry '{fileName}' for {poolLabel}: {failed.Reason}")
				{
					Status = failed.Status
				},
			_ => throw new InvalidOperationException("FetchResult has no value")
		};
	}

	private async Task<FetchResult<string>> TryProbeEntryAsync(Uri uri, string fileName, string poolLabel, Cancel ctx)
	{
		FetchResult<string> last = new Failed("No attempt was made.");
		for (var attempt = 1; attempt <= _maxAttempts; attempt++)
		{
			ctx.ThrowIfCancellationRequested();
			last = await FetchEntryOnceAsync(uri, attempt, ctx).ConfigureAwait(false);
			switch (last)
			{
				case Fetched<string>:
					if (attempt > 1)
						_logger.LogInformation(
							"Probed changelog entry '{File}' for {Pool} on attempt {Attempt}/{Max}",
							fileName,
							poolLabel,
							attempt,
							_maxAttempts
						);
					return last; // 404 below is a probe miss, not an error
				case NotFound:
					return last;
				case Failed { Status: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError }:
					return last;
			}

			if (attempt >= _maxAttempts)
				break;
			var delay = RetryDelay(attempt);
			_logger.LogDebug(
				"Probe for changelog entry '{File}' for {Pool} failed (attempt {Attempt}/{Max}: {Error}); retrying in {Delay}",
				fileName,
				poolLabel,
				attempt,
				_maxAttempts,
				CauseOf(last),
				delay
			);
			await _sleep(delay, ctx).ConfigureAwait(false);
		}
		return last;
	}

	/// <summary>
	/// Fetches a single entry, retrying transient failures (most importantly a not-yet-propagated 404)
	/// up to <see cref="_maxAttempts"/> times with exponential backoff. Retry requests are cache-busted
	/// so a CloudFront-cached 404 cannot pin the result for the whole window. When the budget runs out the last
	/// answer is returned, a 404 included.
	/// </summary>
	private async Task<FetchResult<string>> TryFetchEntryAsync(Uri uri, string fileName, string poolLabel, Cancel ctx)
	{
		FetchResult<string> last = new Failed("No attempt was made.");

		for (var attempt = 1; attempt <= _maxAttempts; attempt++)
		{
			ctx.ThrowIfCancellationRequested();
			last = await FetchEntryOnceAsync(uri, attempt, ctx).ConfigureAwait(false);
			if (last is Fetched<string>)
			{
				if (attempt > 1)
					_logger.LogInformation(
						"Fetched changelog entry '{File}' for {Pool} on attempt {Attempt}/{Max}",
						fileName,
						poolLabel,
						attempt,
						_maxAttempts
					);
				return last;
			}

			if (attempt >= _maxAttempts)
				break;

			var delay = RetryDelay(attempt);
			_logger.LogDebug(
				"Changelog entry '{File}' for {Pool} not yet available (attempt {Attempt}/{Max}: {Error}); retrying in {Delay}",
				fileName,
				poolLabel,
				attempt,
				_maxAttempts,
				CauseOf(last),
				delay
			);
			await _sleep(delay, ctx).ConfigureAwait(false);
		}

		return last;
	}

	private async Task<FetchResult<string>> FetchRegistryTextAsync(Uri registryUri, Cancel ctx)
	{
		_logger.LogInformation("Fetching changelog entry registry {RegistryUri}", registryUri);
		using var request = new HttpRequestMessage(HttpMethod.Get, registryUri);
		return await HttpFetch.GetStringAsync(_httpClient, request, ctx).ConfigureAwait(false);
	}

	private static TimeSpan RetryDelay(int attempt)
	{
		// attempt is 1-based; first retry waits BaseRetryDelayMs, doubling up to the cap.
		var ms = Math.Min(BaseRetryDelayMs * (1L << (attempt - 1)), MaxRetryDelayMs);
		return TimeSpan.FromMilliseconds(ms);
	}

	private static async Task DefaultSleepAsync(TimeSpan delay, Cancel ctx)
	{
		if (delay > TimeSpan.Zero)
			await Task.Delay(delay, ctx).ConfigureAwait(false);
	}

	private static Uri WithCacheBuster(Uri uri)
	{
		var separator = string.IsNullOrEmpty(uri.Query) ? "?" : "&";
		return new Uri($"{uri.AbsoluteUri}{separator}_={DateTimeOffset.UtcNow.Ticks:x}");
	}

	private static Uri CombineSegments(Uri baseUri, IReadOnlyList<string> segments)
	{
		var basePath = baseUri.AbsoluteUri.TrimEnd('/');
		var suffix = string.Join('/', segments.Select(Uri.EscapeDataString));
		return new Uri($"{basePath}/{suffix}");
	}

	/// <summary>
	/// Fetches all <c>note-*.yml</c> entries for <paramref name="org"/>/<paramref name="repo"/> and
	/// <paramref name="product"/> at <paramref name="version"/> from the CDN. Reads
	/// <c>notes-{product}-{version}.json</c> first; on HTTP 404 only, falls back to the legacy
	/// <c>notes-{version}.json</c>. A missing index (both 404) means no notes (not an error).
	/// An empty product-scoped index does not fall back. A listed note that cannot be fetched
	/// is a hard error — the index is an authoritative promise that the note exists.
	/// </summary>
	public async Task<IReadOnlyList<CdnChangelogEntry>> FetchNotesAsync(
		Uri baseUri,
		string org,
		string repo,
		string product,
		string version,
		Action<string> emitError,
		Cancel ctx
	)
	{
		if (!ChangelogKeys.IsValidOrg(org) || !ChangelogKeys.IsValidRepo(repo))
		{
			emitError($"Invalid org/repo '{org}/{repo}' for notes fetch: must be non-empty ASCII letters, digits, '.', '_' or '-'.");
			return [];
		}

		if (!ChangelogKeys.IsValidProduct(product))
		{
			emitError($"Invalid product '{product}' for notes fetch: must be a non-empty ASCII product segment.");
			return [];
		}

		var productIndexUri = CombineSegments(baseUri, ["changelog", org, repo, $"notes-{product}-{version}.json"]);
		var productIndex = await TryLoadNotesIndexAsync(productIndexUri, org, repo, version, emitError, ctx).ConfigureAwait(false);
		if (productIndex is Fetched<NotesIndex> { Value: var productNotes })
			return await FetchListedNotesAsync(baseUri, org, repo, version, productNotes, emitError, ctx).ConfigureAwait(false);
		if (productIndex is not NotFound)
			return [];

		var legacyIndexUri = CombineSegments(baseUri, ["changelog", org, repo, $"notes-{version}.json"]);
		var legacyIndex = await TryLoadNotesIndexAsync(legacyIndexUri, org, repo, version, emitError, ctx).ConfigureAwait(false);
		if (legacyIndex is Fetched<NotesIndex> { Value: var legacyNotes })
			return await FetchListedNotesAsync(baseUri, org, repo, version, legacyNotes, emitError, ctx).ConfigureAwait(false);
		if (legacyIndex is NotFound)
		{
			_logger.LogDebug(
				"Notes index for {Org}/{Repo}/{Product}@{Version} not found at {ProductUri} or {LegacyUri}; no notes to bundle",
				org,
				repo,
				product,
				version,
				productIndexUri,
				legacyIndexUri
			);
		}
		return [];
	}

	/// <summary>
	/// Loads a notes index. <see cref="NotFound"/> only on HTTP 404, the one case the caller falls back from. Anything else that goes wrong is
	/// reported through <paramref name="emitError"/> and is <see cref="Failed"/>, so callers do not fall back. A body that is the JSON <c>null</c> is an
	/// empty index, as it always was.
	/// </summary>
	private async Task<FetchResult<NotesIndex>> TryLoadNotesIndexAsync(
		Uri indexUri,
		string org,
		string repo,
		string version,
		Action<string> emitError,
		Cancel ctx
	)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, indexUri);
		var fetch = await HttpFetch.GetStringAsync(_httpClient, request, ctx).ConfigureAwait(false);
		if (fetch is Fetched<string> { Value: var content })
		{
			try
			{
				return new Fetched<NotesIndex>(
					JsonSerializer.Deserialize(content, NotesIndexJsonContext.Default.NotesIndex) ?? new NotesIndex { Notes = [] }
				);
			}
			catch (JsonException ex)
			{
				return Report(ex.Message);
			}
		}

		return fetch is NotFound ? new NotFound($"No notes index at {indexUri}.") : Report(CauseOf(fetch));

		Failed Report(string cause)
		{
			var reason = $"Could not fetch notes index for {org}/{repo}@{version} from {indexUri}: {cause}";
			emitError(reason);
			return new Failed(reason);
		}
	}

	private async Task<IReadOnlyList<CdnChangelogEntry>> FetchListedNotesAsync(
		Uri baseUri,
		string org,
		string repo,
		string version,
		NotesIndex index,
		Action<string> emitError,
		Cancel ctx
	)
	{
		if (index.Notes is not { Count: > 0 })
			return [];

		var repoLabel = $"{org}/{repo}";
		var entries = new List<CdnChangelogEntry>(index.Notes.Count);
		foreach (var noteEntry in index.Notes)
		{
			ctx.ThrowIfCancellationRequested();

			var poolRelativePath = noteEntry.Path;
			var slash = poolRelativePath.IndexOf('/', StringComparison.Ordinal);
			if (slash <= 0 || slash == poolRelativePath.Length - 1)
			{
				emitError(
					$"Notes index for {repoLabel}@{version} lists an invalid pool-relative path '{poolRelativePath}'; expected {{branch}}/{{file}}."
				);
				return [];
			}
			var branch = poolRelativePath[..slash];
			var noteFileName = poolRelativePath[(slash + 1)..];

			if (!ChangelogKeys.IsValidBranch(branch))
			{
				emitError($"Notes index for {repoLabel}@{version} lists path '{poolRelativePath}' with an invalid branch segment.");
				return [];
			}

			var poolSegments = ChangelogKeys.PoolSegments(org, repo, branch);
			var noteUri = CombineSegments(baseUri, [.. poolSegments, noteFileName]);
			var poolLabel = $"{repoLabel}/{branch}";

			var note = await TryFetchNamedEntryAsync(noteUri, noteFileName, poolLabel, ctx).ConfigureAwait(false);
			if (note is Fetched<string> { Value: var content })
			{
				entries.Add(new CdnChangelogEntry(poolRelativePath, content));
				continue;
			}

			emitError(
				$"Note '{poolRelativePath}' for {repoLabel}@{version} is listed in the notes index but could not be fetched from {noteUri}: {CauseOf(note)}. " +
					"Ensure the note was uploaded and scrubbed; if it persists check the changelog scrubber pipeline."
			);
			return [];
		}

		_logger.LogInformation("Fetched {Count} note(s) for {Repo}@{Version} from {BaseUri}", entries.Count, repoLabel, version, baseUri);
		return entries;
	}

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
