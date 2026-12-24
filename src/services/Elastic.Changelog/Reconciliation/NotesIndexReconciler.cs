// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.ReleaseNotes;
using System.Net;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Reconciliation;

/// <summary>
/// Rebuilds notes indexes for one repository by listing all <c>note-*.yml</c> objects under
/// <c>changelog/{org}/{repo}/</c>, reading each to extract <c>(product, version)</c> pairs
/// from <c>products[]</c> (<c>versions</c>, then legacy <c>target</c>), and writing both
/// product-scoped <c>notes-{product}-{version}.json</c> keys and the legacy
/// <c>notes-{version}.json</c> union keys with conditional S3 writes.
/// </summary>
/// <remarks>
/// A note may declare multiple versions, so one note can appear in several indexes. The index
/// stores pool-relative paths (<c>{branch}/note-{name}.yml</c>) so the same filename on two
/// branches yields two distinct entries in the same index. The <c>bundle_seq</c> field on each
/// entry is filled by <see cref="NoteAmendReconciler"/> in a subsequent pass; this reconciler
/// sets it to 0 for all entries (no bundle awareness here, keeping concerns separated).
/// </remarks>
public sealed class NotesIndexReconciler(
	ILoggerFactory logFactory,
	IAmazonS3 s3Client,
	string publicBucketName,
	string? sourceBucketName = null,
	TimeSpan? retryBaseDelay = null,
	ReconcileMetrics? metrics = null
)
{
	private const int MaxWriteAttempts = 5;
	private const int MaxParallelReads = 8;

	private readonly ILogger _logger = logFactory.CreateLogger<NotesIndexReconciler>();
	private readonly TimeSpan _retryBaseDelay = retryBaseDelay ?? TimeSpan.FromMilliseconds(200);
	private readonly ReconcileMetrics _metrics = metrics ?? new ReconcileMetrics();
	private readonly string _sourceBucketName = sourceBucketName ?? publicBucketName;

	/// <summary>
	/// Rebuilds product-scoped and legacy version-union notes indexes for the given repository scope.
	/// All currently published <c>note-*.yml</c> files across every branch are listed and
	/// read to derive the grouping; every affected index is then (re)written.
	/// </summary>
	/// <returns>
	/// A map of <c>version → list of NoteIndexEntry</c> (the version-union, same shape NoteAmend
	/// consumes today). Returns an empty dictionary when no notes exist.
	/// </returns>
	public async Task<IReadOnlyDictionary<string, IReadOnlyList<NoteIndexEntry>>> ReconcileRepoAsync(ChangelogScope notesScope, Cancel ctx)
	{
		if (notesScope.Kind != ChangelogScopeKind.Notes)
			throw new ArgumentException($"Notes reconcile requires a Notes scope; got '{notesScope}'.", nameof(notesScope));

		_logger.LogInformation("Reconciling notes indexes for repo {Repo}", notesScope.Group);

		var noteObjects = await ListNoteFiles(notesScope, ctx);
		_logger.LogDebug("Found {Count} note file(s) for {Repo}", noteObjects.Count, notesScope.Group);

		var byProductVersion = new Dictionary<string, List<NoteIndexEntry>>(StringComparer.Ordinal);
		var byVersion = new Dictionary<string, List<NoteIndexEntry>>(StringComparer.Ordinal);
		foreach (var obj in noteObjects)
		{
			ctx.ThrowIfCancellationRequested();
			var poolRelativePath = obj.Key[notesScope.Prefix.Length..];

			var pairs = await ExtractProductVersionsAsync(obj.Key, ctx);
			foreach (var (product, version) in pairs)
			{
				AddIndexEntry(byProductVersion, ProductVersionGroupKey(product, version), poolRelativePath);
				AddIndexEntry(byVersion, version, poolRelativePath);
			}
		}

		var groupParts = notesScope.Group.Split('/');
		var (org, repo) = (groupParts[0], groupParts[1]);

		var existingIndexKeys = await ListExistingNotesIndexes(notesScope, ctx);
		var intendedKeys = IntendedIndexKeys(org, repo, byProductVersion.Keys, byVersion.Keys);

		if (byVersion.Count == 0)
		{
			_logger.LogDebug("No versions found for repo {Repo}; removing any stale indexes", notesScope.Group);
			await DeleteStaleIndexes(existingIndexKeys, intendedKeys, ctx);
			return new Dictionary<string, IReadOnlyList<NoteIndexEntry>>();
		}

		var writes = await CarryForwardBundleSeqAsync(BuildIndexWrites(org, repo, byProductVersion, byVersion), ctx);
		var written = new Dictionary<string, IReadOnlyList<NoteIndexEntry>>(StringComparer.Ordinal);
		try
		{
			await Parallel.ForEachAsync(writes, new ParallelOptions
			{
				MaxDegreeOfParallelism = MaxParallelReads,
				CancellationToken = ctx
			}, async (write, ct) =>
			{
				await WriteIndexAsync(
					write.Key,
					write.Entries,
					ct,
					write.Product is null ? null : new NotesIndexMetadata(write.Product, write.Version!)
				);
				if (write.Product is not null)
					return;
				lock (written)
					written[write.Version!] = write.Entries;
			});
		}
		finally
		{
			await DeleteStaleIndexes(existingIndexKeys, intendedKeys, ctx);
		}

		return written;
	}

	// An existing index keeps the bundle_seq it holds for notes that are still listed. The amend reconcile restamps every item it can
	// read; an item it has to isolate (an unreadable bundle) would otherwise be reset to 0 here and stay wrong.
	private async Task<List<NotesIndexWrite>> CarryForwardBundleSeqAsync(List<NotesIndexWrite> writes, Cancel ctx)
	{
		var carried = new List<NotesIndexWrite>(writes.Count);
		foreach (var write in writes)
		{
			var read = await ReadIndexAsync(write.Key, ctx);
			var prior = read switch
			{
				Loaded<IndexRead> loaded => loaded.Value.Index.Notes.ToDictionary(n => n.Path, n => n.BundleSeq, StringComparer.Ordinal),
				// Absent or unreadable: the index is rebuilt from the notes alone, which is what repairs it.
				Missing => [],
				Unreadable<IndexRead> => []
			};
			carried.Add(write with
			{
				Entries = [.. write.Entries.Select(e => prior.TryGetValue(e.Path, out var seq) ? e with { BundleSeq = seq } : e)]
			});
		}
		return carried;
	}

	private static void AddIndexEntry(Dictionary<string, List<NoteIndexEntry>> map, string groupKey, string poolRelativePath)
	{
		if (!map.TryGetValue(groupKey, out var entries))
			map[groupKey] = entries = [];

		if (!entries.Any(e => e.Path == poolRelativePath))
			entries.Add(new NoteIndexEntry { Path = poolRelativePath, BundleSeq = 0 });
	}

	private static string ProductVersionGroupKey(string product, string version) => $"{product}/{version}";

	private static HashSet<string> IntendedIndexKeys(
		string org,
		string repo,
		IEnumerable<string> productVersionKeys,
		IEnumerable<string> versions
	)
	{
		var intended = new HashSet<string>(StringComparer.Ordinal);
		foreach (var groupKey in productVersionKeys)
		{
			var slash = groupKey.IndexOf('/', StringComparison.Ordinal);
			_ = intended.Add(ChangelogKeys.NotesIndexKey(org, repo, groupKey[..slash], groupKey[(slash + 1)..]));
		}
		foreach (var version in versions)
			_ = intended.Add(ChangelogKeys.NotesIndexKey(org, repo, version));
		return intended;
	}

	private static List<NotesIndexWrite> BuildIndexWrites(
		string org,
		string repo,
		Dictionary<string, List<NoteIndexEntry>> byProductVersion,
		Dictionary<string, List<NoteIndexEntry>> byVersion
	)
	{
		var writes = new List<NotesIndexWrite>(byProductVersion.Count + byVersion.Count);
		foreach (var (groupKey, entries) in byProductVersion)
		{
			var slash = groupKey.IndexOf('/', StringComparison.Ordinal);
			var product = groupKey[..slash];
			var version = groupKey[(slash + 1)..];
			writes.Add(
				new NotesIndexWrite(ChangelogKeys.NotesIndexKey(org, repo, product, version), SortEntries(entries), product, version)
			);
		}
		foreach (var (version, entries) in byVersion)
		{
			writes.Add(new NotesIndexWrite(ChangelogKeys.NotesIndexKey(org, repo, version), SortEntries(entries), Product: null, version));
		}
		return writes;
	}

	private static List<NoteIndexEntry> SortEntries(IReadOnlyList<NoteIndexEntry> entries) =>
		entries.DistinctBy(e => e.Path, StringComparer.Ordinal).OrderBy(e => e.Path, StringComparer.Ordinal).ToList();

	private async Task<IReadOnlyList<string>> ListExistingNotesIndexes(ChangelogScope notesScope, Cancel ctx)
	{
		var request = new ListObjectsV2Request { BucketName = publicBucketName, Prefix = notesScope.Prefix };

		var keys = new List<string>();
		ListObjectsV2Response response;
		do
		{
			response = await s3Client.ListObjectsV2Async(request, ctx);
			foreach (var obj in response.S3Objects ?? [])
			{
				if (ChangelogKeys.IsNotesIndex(obj.Key))
					keys.Add(obj.Key);
			}
			request.ContinuationToken = response.NextContinuationToken;
		}
		while (response.IsTruncated == true);

		return keys;
	}

	private async Task DeleteStaleIndexes(IReadOnlyList<string> existingKeys, HashSet<string> intendedKeys, Cancel ctx)
	{
		foreach (var key in existingKeys)
		{
			if (intendedKeys.Contains(key))
				continue;

			try
			{
				_ = await s3Client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = publicBucketName, Key = key }, ctx);
				_logger.LogInformation("Removed stale notes index {Key}", key);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				_logger.LogWarning(ex, "Failed to delete stale notes index {Key}", key);
			}
		}
	}

	private async Task<IReadOnlyList<S3Object>> ListNoteFiles(ChangelogScope notesScope, Cancel ctx)
	{
		var request = new ListObjectsV2Request
		{
			BucketName = publicBucketName,
			Prefix = notesScope.Prefix
			// No delimiter: list all branches recursively.
		};

		var files = new List<S3Object>();
		ListObjectsV2Response response;
		do
		{
			response = await s3Client.ListObjectsV2Async(request, ctx);
			foreach (var obj in response.S3Objects ?? [])
			{
				var relativePath = obj.Key[notesScope.Prefix.Length..];
				// Use LastIndexOf so branch names containing '/' (e.g. feature/foo) are handled correctly.
				var slash = relativePath.LastIndexOf('/');
				if (slash <= 0)
					continue;
				var fileName = relativePath[(slash + 1)..];
				if (!IsNoteFileName(fileName))
					continue;
				files.Add(obj);
				_metrics.IncrementObjectsListed();
			}
			request.ContinuationToken = response.NextContinuationToken;
		}
		while (response.IsTruncated == true);

		return files;
	}

	private static bool IsNoteFileName(string fileName) =>
		ChangelogFileName.Parse(fileName) is NoteFile { HasYamlExtension: true } && !fileName.Contains('/', StringComparison.Ordinal);

	/// <summary>
	/// Reads a note file and returns every valid <c>(product, version)</c> pair it should be
	/// indexed under. Prefers <c>products[].versions</c>; falls back to the legacy
	/// <c>products[].target</c> for already-published notes that pre-date the <c>versions:</c> field.
	/// </summary>
	private async Task<IReadOnlyList<(string Product, string Version)>> ExtractProductVersionsAsync(string key, Cancel ctx)
	{
		try
		{
			using var response = await s3Client.GetObjectAsync(new GetObjectRequest { BucketName = _sourceBucketName, Key = key }, ctx);

			await using var stream = response.ResponseStream;
			using var reader = new StreamReader(stream);
			var yaml = await reader.ReadToEndAsync(ctx);

			var normalized = ReleaseNotesSerialization.NormalizeYaml(yaml);
			var dto = SharpYaml.YamlSerializer.Deserialize<ChangelogEntryDto>(
				normalized,
				ReleaseNotesSerialization.GetEntryDeserializerOptions(key)
			)
				?? throw new InvalidOperationException("Failed to deserialize changelog entry YAML.");

			// An ignored note counts as absent: it is not listed for any version.
			if (dto.Ignore is true || dto.Products is not { Count: > 0 })
				return [];

			var valid = new List<(string Product, string Version)>();
			foreach (var productInfo in dto.Products)
			{
				var productId = productInfo.Product?.Trim();
				if (
					string.IsNullOrEmpty(productId)
					|| productId.Contains('/', StringComparison.Ordinal)
					|| !ChangelogKeys.IsValidProduct(productId)
				)
				{
					if (!string.IsNullOrEmpty(productId))
					{
						_logger.LogWarning(
							"Note {Key} has product '{Product}' that is not a valid product segment; skipping",
							key,
							productId
						);
					}
					continue;
				}

				// Prefer the new `versions` list; fall back to the legacy `target` field for compat.
#pragma warning disable CS0618 // reading obsolete Target for backward compat
				IEnumerable<string?> rawVersions = productInfo.Versions is { Count: > 0 }
					? productInfo.Versions
					: productInfo.Target is not null ? [productInfo.Target] : [];
#pragma warning restore CS0618

				foreach (var raw in rawVersions.Where(v => !string.IsNullOrWhiteSpace(v)))
				{
					var v = raw!.Trim();
					if (v.Contains('/', StringComparison.Ordinal) || !ChangelogKeys.IsValidRepo(v))
					{
						_logger.LogWarning("Note {Key} has version '{Version}' that is not a valid single path segment; skipping", key, v);
						continue;
					}
					if (!valid.Any(p => p.Product == productId && p.Version == v))
						valid.Add((productId, v));
				}
			}
			return valid;
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			// Note was deleted between the list and the read; skip it.
			return [];
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(ex, "Could not read versions from note {Key}; skipping", key);
			return [];
		}
	}

	/// <summary>
	/// The note paths an existing index lists, <see cref="NoNotesIndex"/> when the index does not exist, or
	/// <see cref="UnreadableNotesIndex"/> when it exists but holds no usable body (an unparsable one, or the JSON literal <c>null</c>).
	/// Reading that as absent would make the caller treat the repo as legacy and not filter anything.
	/// </summary>
	public async Task<NotesIndexPaths> ReadIndexPathsAsync(string key, Cancel ctx)
	{
		var read = await ReadIndexAsync(key, ctx);
		return read switch
		{
			Loaded<IndexRead> loaded =>
				new IndexedNotePaths(loaded.Value.Index.Notes.Select(n => n.Path).ToHashSet(StringComparer.Ordinal)),
			Missing => new NoNotesIndex(),
			Unreadable<IndexRead> unreadable => new UnreadableNotesIndex(UnreadableObject.From(publicBucketName, key, unreadable.Findings))
		};
	}

	/// <summary>
	/// Sets <c>bundle_seq</c> on the entries of an existing index. The write is conditional on the
	/// ETag of the body the new one is derived from and starts over when another reconcile got
	/// there first, so a note added or removed in the meantime is never undone. An index that exists
	/// but is unreadable is reported as <see cref="StampSkipped"/> and left untouched; other read failures
	/// propagate so the event is redelivered.
	/// </summary>
	public async Task<StampOutcome> StampBundleSeqAsync(
		string key,
		NotesIndexMetadata metadata,
		IReadOnlyDictionary<string, int> seqByPath,
		Cancel ctx
	)
	{
		for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
		{
			ctx.ThrowIfCancellationRequested();
			var read = await ReadIndexAsync(key, ctx);
			// Isolated: the index stays exactly as it is.
			if (read.Value is Unreadable<IndexRead> bad)
				return new StampSkipped(UnreadableObject.From(publicBucketName, key, bad.Findings));
			var current = read switch
			{
				Loaded<IndexRead> loaded => loaded.Value,
				// Nothing to stamp: the index is not there (yet).
				Missing => default,
				Unreadable<IndexRead> => default
			};
			if (current is null)
				return new StampDone();
			var (index, etag) = current;

			var stamped = index with
			{
				Notes = [.. index.Notes.Select(n => n with { BundleSeq = seqByPath.TryGetValue(n.Path, out var seq) ? seq : n.BundleSeq })]
			};
			if (stamped.Notes.SequenceEqual(index.Notes))
				return new StampDone();

			var put = new PutObjectRequest
			{
				BucketName = publicBucketName,
				Key = key,
				ContentBody = JsonSerializer.Serialize(
					stamped with { Product = metadata.Product, Version = metadata.Version },
					NotesIndexJsonContext.Default.NotesIndex
				),
				ContentType = "application/json",
				IfMatch = etag.Trim('"')
			};
			try
			{
				_ = await s3Client.PutObjectAsync(put, ctx);
				_metrics.IncrementRegistryWrites();
				return new StampDone();
			}
			catch (AmazonS3Exception ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed || (int)ex.StatusCode == 409)
			{
				if (attempt >= MaxWriteAttempts)
					throw;
				await Task.Delay((_retryBaseDelay * attempt) + TimeSpan.FromMilliseconds(Random.Shared.NextDouble() * 100), ctx);
			}
		}

		return new StampDone();
	}

	private sealed record IndexRead(NotesIndex Index, string ETag);

	private async Task<ReadResult<IndexRead>> ReadIndexAsync(string key, Cancel ctx)
	{
		try
		{
			using var response = await s3Client.GetObjectAsync(new GetObjectRequest { BucketName = publicBucketName, Key = key }, ctx);
			await using var stream = response.ResponseStream;
			var index = await JsonSerializer.DeserializeAsync(stream, NotesIndexJsonContext.Default.NotesIndex, ctx);
			// The JSON literal null deserializes to no value: the object exists but holds no index.
			return index is null
				? new Unreadable<IndexRead>([
					new Diagnostic { Severity = Severity.Error, File = key, Message = "the index body is the JSON literal null" }
				])
				: new Loaded<IndexRead>(new IndexRead(index, response.ETag), []);
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			return new Missing();
		}
		catch (JsonException ex)
		{
			return new Unreadable<IndexRead>([new Diagnostic { Severity = Severity.Error, File = key, Message = ex.Message }]);
		}
	}

	/// <summary>
	/// Writes the notes index with conditional S3 writes (If-Match / If-None-Match) to guard against
	/// concurrent reconcile races, mirroring the pattern used by <see cref="BundleRegistryReconciler"/>.
	/// </summary>
	/// <remarks>
	/// <paramref name="entries"/> have their <c>bundle_seq</c> already set by the caller
	/// (0 from this reconciler; updated values from <see cref="NoteAmendReconciler"/>).
	/// Pass <paramref name="metadata"/> only for product-scoped keys; omit it for the legacy
	/// version-union body so older deserializers keep seeing <c>notes</c> only.
	/// </remarks>
	public async Task WriteIndexAsync(string key, IReadOnlyList<NoteIndexEntry> entries, Cancel ctx, NotesIndexMetadata? metadata = null)
	{
		var index = new NotesIndex
		{
			SchemaVersion = NotesIndex.CurrentSchemaVersion,
			Product = metadata?.Product,
			Version = metadata?.Version,
			Notes = entries
		};
		var newJson = JsonSerializer.Serialize(index, NotesIndexJsonContext.Default.NotesIndex);

		for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
		{
			ctx.ThrowIfCancellationRequested();
			try
			{
				// Read current ETag so we can do a conditional PUT.
				string? currentETag = null;
				try
				{
					var head = await s3Client.GetObjectMetadataAsync(
						new GetObjectMetadataRequest { BucketName = publicBucketName, Key = key },
						ctx
					);
					currentETag = head.ETag;
				}
				catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
				{
					// Key does not exist yet — conditional create.
				}

				// Skip write when content is unchanged (content equality, not ETag).
				if (currentETag != null)
				{
					try
					{
						var existing = await s3Client.GetObjectAsync(
							new GetObjectRequest { BucketName = publicBucketName, Key = key },
							ctx
						);
						await using var existStream = existing.ResponseStream;
						using var existReader = new StreamReader(existStream);
						var existingJson = await existReader.ReadToEndAsync(ctx);
						if (existingJson == newJson)
						{
							_logger.LogDebug("Notes index {Key} is unchanged; skipping write", key);
							return;
						}
					}
					catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
					{
						currentETag = null; // lost a race — treat as not-found
					}
				}

				var putRequest = new PutObjectRequest
				{
					BucketName = publicBucketName,
					Key = key,
					ContentBody = newJson,
					ContentType = "application/json"
				};

				// Conditional write: update matches ETag; create uses If-None-Match.
				if (currentETag != null)
					putRequest.Headers["If-Match"] = currentETag;
				else
					putRequest.Headers["If-None-Match"] = "*";

				_ = await s3Client.PutObjectAsync(putRequest, ctx);

				_metrics.IncrementRegistryWrites();
				_logger.LogInformation("Wrote notes index {Key} with {Count} entry(ies)", key, entries.Count);
				return;
			}
			catch (AmazonS3Exception ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed || (int)ex.StatusCode == 409)
			{
				// Conditional write lost — another reconciler won the race. Retry after jittered delay.
				if (attempt >= MaxWriteAttempts)
				{
					_logger.LogError("Notes index write {Key} failed after {Max} conditional-write conflicts", key, MaxWriteAttempts);
					throw;
				}
				var jitter = TimeSpan.FromMilliseconds(Random.Shared.NextDouble() * 100);
				var delay = (_retryBaseDelay * attempt) + jitter;
				_logger.LogDebug(
					"Notes index {Key} conditional write conflict (attempt {A}/{Max}); retrying in {Delay}",
					key,
					attempt,
					MaxWriteAttempts,
					delay
				);
				await Task.Delay(delay, ctx);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				if (attempt >= MaxWriteAttempts)
					throw;

				var delay = _retryBaseDelay * attempt;
				_logger.LogDebug(
					ex,
					"Notes index write {Key} failed (attempt {A}/{Max}); retrying in {Delay}",
					key,
					attempt,
					MaxWriteAttempts,
					delay
				);
				await Task.Delay(delay, ctx);
			}
		}
	}

	private readonly record struct NotesIndexWrite(string Key, IReadOnlyList<NoteIndexEntry> Entries, string? Product, string? Version);
}

/// <summary>Optional product and version written onto a product-scoped notes index body.</summary>
public sealed record NotesIndexMetadata(string Product, string Version);
