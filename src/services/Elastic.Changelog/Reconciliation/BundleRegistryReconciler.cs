// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Elastic.Changelog.Uploading;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Versions;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Reconciliation;

/// <summary>How a group reconcile converged.</summary>
public enum GroupReconcileOutcome
{
	/// <summary>No public objects and no manifest — nothing to do.</summary>
	NoOp,

	/// <summary>The existing manifest already describes the listing exactly; no write issued.</summary>
	Unchanged,

	/// <summary>The manifest was (re)written from the public listing.</summary>
	Written,

	/// <summary>The group is empty; its manifest was conditionally deleted.</summary>
	Deleted,

	/// <summary>The existing manifest declares a newer schema than this producer understands; left untouched.</summary>
	RefusedNewerSchema
}

/// <summary>The target read for a listed bundle: computed (possibly null), gone, or isolated because something it needs is unreadable.</summary>
internal sealed record TargetComputed(string? Target);

/// <summary>A listed bundle that no longer exists when it is read.</summary>
internal sealed record BundleVanished;

/// <summary>A bundle (or the parent an amend inherits its target from) that cannot be read: no target is computed for it.</summary>
internal sealed record BundleIsolated(UnreadableObject Problem);

internal readonly union TargetOutcome(TargetComputed, BundleVanished, BundleIsolated);

/// <summary>A conditional registry write kept losing races after every retry; the SQS message should be redelivered.</summary>
public sealed class ReconcileConflictException(string message) : Exception(message);

/// <summary>
/// Rebuilds one bundle group's public <c>registry.json</c> from the <em>current public bucket
/// state</em> (<c>registry = f(state)</c>, never <c>f(event)</c> — see elastic/docs-eng-team#688).
/// Lists the group's prefix, reuses entries whose recorded ETag still matches, recomputes the rest
/// from the scrubbed public YAMLs, and writes the manifest back with optimistic concurrency. Any
/// successful reconcile therefore repairs <em>all</em> accumulated drift in the group, not just
/// the change that triggered it.
/// </summary>
/// <remarks>
/// Scoped to the <c>bundle/{product}/</c> tree only: the <c>{changelog}</c> directive and external
/// CDN consumers need to enumerate bundles, and dates (serverless) are not derivable client-side.
/// The <c>changelog/…</c> pool manifests are deliberately <em>not</em> reconciled — release-note
/// discovery starts from PR lists, so those manifests stay client-authored pass-through until
/// Phase 3 retires them entirely.
/// </remarks>
public sealed class BundleRegistryReconciler(
	ILoggerFactory logFactory,
	IAmazonS3 s3Client,
	string publicBucketName,
	TimeProvider? timeProvider = null,
	TimeSpan? retryBaseDelay = null,
	ReconcileMetrics? metrics = null
)
{
	/// <summary>
	/// Identifies this reconciliation algorithm version in written manifests. Bump on any change to
	/// how entries are computed: a mismatch forces a full recompute (and a write even when the
	/// entries come out identical), which is how metadata-logic fixes roll out to every group.
	/// </summary>
	public const string Producer = "changelog-scrubber-reconcile/1";

	// Bounds the optimistic-concurrency retry loop; each attempt re-lists and re-reads before retrying.
	private const int MaxWriteAttempts = 5;

	// First-heal of a large group GETs every unlisted YAML; keep those reads bounded.
	private const int MaxParallelReads = 4;

	private readonly ILogger _logger = logFactory.CreateLogger<BundleRegistryReconciler>();
	private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
	private readonly TimeSpan _retryBaseDelay = retryBaseDelay ?? TimeSpan.FromMilliseconds(200);
	private readonly ReconcileMetrics _metrics = metrics ?? new ReconcileMetrics();

	/// <summary>
	/// Converges the group's public manifest to its public listing. Throws
	/// <see cref="ReconcileConflictException"/> when concurrent conditional writers win every
	/// bounded retry — the caller fails the SQS message so redelivery retries later.
	/// </summary>
	public async Task<GroupReconcileOutcome> ReconcileGroupAsync(ChangelogScope scope, Cancel ctx)
	{
		if (scope.Kind != ChangelogScopeKind.Bundle)
			throw new ArgumentException($"Group reconcile applies to the bundle tree only; got '{scope}'.", nameof(scope));

		_metrics.IncrementGroupReconciles();

		for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
		{
			ctx.ThrowIfCancellationRequested();

			var listing = await ListGroupFiles(scope, ctx);
			var existing = await FetchManifest(scope.RegistryKey, ctx);

			// Empty group: conditionally delete before any equality check, so a stale empty
			// observation cannot destroy a concurrent reconciler's fresh manifest, and a manifest
			// whose bundles are already [] is still removed rather than short-circuited. Absent ≠
			// empty for consumers: deleting restores "unpublished" (404) semantics for the group.
			if (listing.Count == 0)
			{
				if (!existing.Exists)
					return GroupReconcileOutcome.NoOp;

				if (await TryDeleteManifest(scope, existing.ETag!, attempt, ctx))
					return GroupReconcileOutcome.Deleted;
				await BackOff(attempt, ctx);
				continue;
			}

			// Never rewrite (and implicitly downgrade) a manifest produced by a newer schema.
			if (existing.Manifest is { } newer && newer.SchemaVersion > Registry.CurrentSchemaVersion)
			{
				_logger.LogWarning(
					"Public manifest {Key} declares schema_version {Found} > supported {Supported}; leaving it untouched",
					scope.RegistryKey,
					newer.SchemaVersion,
					Registry.CurrentSchemaVersion
				);
				return GroupReconcileOutcome.RefusedNewerSchema;
			}

			// Entries are only reusable — and the write only skippable — when the whole manifest
			// is trustworthy: parsed cleanly and produced by this algorithm for this group. A
			// corrupt manifest or a producer/schema/product mismatch forces a full recompute and
			// a write even when the entries come out identical, otherwise the producer version
			// would never be adopted and every future reconcile would keep recomputing.
			var trusted = existing is { Manifest: not null, Corrupt: false }
				&& existing.Manifest.SchemaVersion == Registry.CurrentSchemaVersion
				&& string.Equals(existing.Manifest.Producer, Producer, StringComparison.Ordinal)
				&& string.Equals(existing.Manifest.Product, scope.Group, StringComparison.Ordinal);

			var (entries, reused, unreadable) = await BuildEntries(
				scope,
				listing,
				new HeldEntries(trusted ? existing.Manifest!.Bundles : [], existing.Manifest?.Bundles ?? []),
				ctx
			);

			// Everything listed is isolated and the registry holds nothing for it: an empty manifest would be a placeholder, and it would
			// turn "unpublished" (404) into "published, empty".
			if (entries.Count == 0 && unreadable.Count > 0)
				return Finish(scope, unreadable, GroupReconcileOutcome.NoOp);

			if (trusted && BundlesEqual(existing.Manifest!.Bundles, entries))
			{
				_metrics.IncrementRegistryUnchanged();
				_logger.LogDebug("Public manifest {Key} already matches the listing; skipping write", scope.RegistryKey);
				return Finish(scope, unreadable, GroupReconcileOutcome.Unchanged);
			}

			var manifest = new Registry { Product = scope.Group, Producer = Producer, GeneratedAt = _time.GetUtcNow(), Bundles = entries };
			var json = JsonSerializer.Serialize(manifest, RegistryJsonContext.Default.Registry);

			if (await TryPutManifest(scope, json, existing.ETag, attempt, ctx))
			{
				_metrics.IncrementRegistryWrites();
				_logger.LogInformation(
					"Wrote public manifest {Key} with {Count} entrie(s) ({Reused} reused, {Recomputed} recomputed)",
					scope.RegistryKey,
					entries.Count,
					reused,
					entries.Count - reused
				);
				return Finish(scope, unreadable, GroupReconcileOutcome.Written);
			}
			await BackOff(attempt, ctx);
		}

		throw new ReconcileConflictException(
			$"Public manifest {scope.RegistryKey} kept changing concurrently after {MaxWriteAttempts} attempts; failing the message for redelivery."
		);
	}

	// The manifest (if any) is already written: report what stayed untouched so the message is redelivered.
	private static GroupReconcileOutcome Finish(
		ChangelogScope scope,
		IReadOnlyList<UnreadableObject> unreadable,
		GroupReconcileOutcome outcome
	) => unreadable.Count == 0 ? outcome : throw new ReconcileIncompleteException(scope.RegistryKey, unreadable);

	/// <summary>
	/// The group's immediate <c>.yaml</c>/<c>.yml</c> children in the public bucket. The
	/// <c>/</c> delimiter matters: branches are stored verbatim, so without it
	/// <c>changelog/{org}/{repo}/main/</c> would also sweep in the <c>main/feature/…</c> pool.
	/// </summary>
	private async Task<IReadOnlyList<S3Object>> ListGroupFiles(ChangelogScope scope, Cancel ctx)
	{
		var request = new ListObjectsV2Request { BucketName = publicBucketName, Prefix = scope.Prefix, Delimiter = "/" };

		var files = new List<S3Object>();
		ListObjectsV2Response response;
		do
		{
			response = await s3Client.ListObjectsV2Async(request, ctx);
			foreach (var obj in response.S3Objects ?? [])
			{
				var file = obj.Key[scope.Prefix.Length..];
				if (!IsYamlFileName(file) || string.Equals(file, ChangelogKeys.RegistryFileName, StringComparison.Ordinal))
					continue;
				files.Add(obj);
				_metrics.IncrementObjectsListed();
			}
			request.ContinuationToken = response.NextContinuationToken;
		}
		while (response.IsTruncated == true);

		return files;
	}

	private static bool IsYamlFileName(string file) =>
		file.Length > 0
			&& (file.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".yml", StringComparison.OrdinalIgnoreCase));

	private sealed record ManifestState(Registry? Manifest, string? ETag, bool Exists, bool Corrupt);

	/// <summary>Reads the manifest, distinguishing absent (no ETag) from corrupt (live ETag, no parse).</summary>
	private async Task<ManifestState> FetchManifest(string key, Cancel ctx)
	{
		string? etag = null;
		try
		{
			using var response = await s3Client.GetObjectAsync(new GetObjectRequest { BucketName = publicBucketName, Key = key }, ctx);

			etag = response.ETag;
			await using var stream = response.ResponseStream;
			var manifest = await JsonSerializer.DeserializeAsync(stream, RegistryJsonContext.Default.Registry, ctx);
			return new ManifestState(manifest, etag, Exists: true, Corrupt: manifest is null);
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			return new ManifestState(null, null, Exists: false, Corrupt: false);
		}
		catch (JsonException ex)
		{
			// A corrupt manifest is rebuilt from the listing; its live ETag lets the conditional
			// write replace it safely. Transient S3/IO errors bubble up instead — they must not be
			// mistaken for corruption.
			_logger.LogWarning(ex, "Public manifest {Key} could not be parsed; rebuilding from the listing", key);
			return new ManifestState(null, etag, Exists: true, Corrupt: true);
		}
	}

	/// <summary>The registry's current entries: <see cref="Reusable"/> when the manifest is trusted, <see cref="Held"/> always (what an isolated bundle keeps).</summary>
	private sealed record HeldEntries(IReadOnlyList<RegistryBundle> Reusable, IReadOnlyList<RegistryBundle> Held);

	private async Task<(List<RegistryBundle> Entries, int Reused, IReadOnlyList<UnreadableObject> Unreadable)> BuildEntries(
		ChangelogScope scope,
		IReadOnlyList<S3Object> listing,
		HeldEntries current,
		Cancel ctx
	)
	{
		var byFile = current.Reusable.ToDictionary(b => b.File, b => b, StringComparer.Ordinal);
		var heldByFile = current
			.Held
			.GroupBy(b => b.File, StringComparer.Ordinal)
			.ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
		var built = new RegistryBundle?[listing.Count];
		var unreadable = new ConcurrentDictionary<string, UnreadableObject>(StringComparer.Ordinal);
		var reused = 0;

		await Parallel.ForEachAsync(Enumerable.Range(0, listing.Count), new ParallelOptions
		{
			MaxDegreeOfParallelism = MaxParallelReads,
			CancellationToken = ctx
		}, async (i, ct) =>
		{
			var obj = listing[i];
			var file = obj.Key[scope.Prefix.Length..];
			var etag = NormalizeETag(obj.ETag);

			// Amends are never ETag-skipped: their target depends on the parent bundle too,
			// and a parent appearing or changing does not touch the amend's own ETag.
			// A null target is never trusted either: it is what an older version recorded for a bundle it could not
			// read, and a legitimately null target is cheap to recompute.
			if (
				!BundleAmendMerger.IsAmendFile(file)
				&& byFile.TryGetValue(file, out var previous)
				&& previous.Target is not null
				&& string.Equals(previous.ETag, etag, StringComparison.Ordinal)
			)
			{
				built[i] = previous;
				_ = Interlocked.Increment(ref reused);
				return;
			}

			var computed = await ComputeTarget(scope, file, ct);
			_metrics.IncrementEntriesRecomputed();
			built[i] = computed switch
			{
				TargetComputed c => new RegistryBundle { File = file, Target = c.Target, ETag = etag },
				BundleVanished => null,
				// Isolated: no target or placeholder is recorded. Whatever the registry already holds for the file stays.
				BundleIsolated isolated => Isolate(unreadable, isolated.Problem, heldByFile.GetValueOrDefault(file))
			};
		});

		// A null slot means the object vanished between the listing and the read, or is isolated with nothing held;
		// the delete's own event (or the next reconcile) covers it.
		return (Sort(built.Where(b => b is not null)!), reused, [.. unreadable.Values.OrderBy(u => u.Key, StringComparer.Ordinal)]);
	}

	private RegistryBundle? Isolate(
		ConcurrentDictionary<string, UnreadableObject> unreadable,
		UnreadableObject problem,
		RegistryBundle? held
	)
	{
		if (unreadable.TryAdd(problem.Key, problem))
			_logger.LogError("Could not read {Object}; it is left out of this reconcile and its registry entry stays as it was", problem);
		return held;
	}

	/// <summary>
	/// Reads the scrubbed public YAML and extracts the target for the group's product — matching
	/// the product id, never blindly the first product. Amends without products inherit the parent
	/// bundle's target; an absent parent yields a null target and a warning, self-correcting once
	/// the parent lands (never a permanent error, which would block the whole group). A bundle that exists but cannot be read
	/// (or whose parent cannot, for an amend) is <see cref="BundleIsolated"/>: no target is recorded for it and the rest of the group
	/// is reconciled.
	/// </summary>
	private async Task<TargetOutcome> ComputeTarget(ChangelogScope scope, string file, Cancel ctx)
	{
		var read = await TryReadBundle(scope, file, ctx);
		return read switch
		{
			Loaded<Bundle> loaded => await TargetOfBundle(scope, file, loaded.Value, ctx),
			// Listed a moment ago and gone now: the delete's own event covers it, so no entry is recorded.
			Missing => new BundleVanished(),
			Unreadable<Bundle> unreadable =>
				new BundleIsolated(UnreadableObject.From(publicBucketName, scope.Prefix + file, unreadable.Findings))
		};
	}

	private async Task<TargetOutcome> TargetOfBundle(ChangelogScope scope, string file, Bundle bundle, Cancel ctx)
	{
		if (bundle.Products.Count > 0)
			return new TargetComputed(TargetForProduct(bundle, scope.Group));

		var parentFile = BundleAmendMerger.GetParentBundlePath(file);
		if (parentFile is null)
			return new TargetComputed(null);

		var parent = await TryReadBundle(scope, parentFile, ctx);
		return parent switch
		{
			Loaded<Bundle> { Value.Products.Count: > 0 } loaded => new TargetComputed(TargetForProduct(loaded.Value, scope.Group)),
			Loaded<Bundle> => new TargetComputed(NoParentTarget(scope, file, parentFile)),
			Missing => new TargetComputed(NoParentTarget(scope, file, parentFile)),
			// The amend's target is the parent's, so only this amend is isolated; its siblings are not.
			Unreadable<Bundle> unreadable =>
				new BundleIsolated(UnreadableObject.From(publicBucketName, scope.Prefix + parentFile, unreadable.Findings))
		};
	}

	private string? NoParentTarget(ChangelogScope scope, string file, string parentFile)
	{
		_logger.LogWarning(
			"Amend {Prefix}{File} has no parent bundle {Parent} in the public bucket yet; recording a null target",
			scope.Prefix,
			file,
			parentFile
		);
		return null;
	}

	private async Task<ReadResult<Bundle>> TryReadBundle(ChangelogScope scope, string file, Cancel ctx)
	{
		try
		{
			using var response = await s3Client.GetObjectAsync(
				new GetObjectRequest { BucketName = publicBucketName, Key = scope.Prefix + file },
				ctx
			);

			await using var stream = response.ResponseStream;
			using var reader = new StreamReader(stream);
			var content = await reader.ReadToEndAsync(ctx);
			return new Loaded<Bundle>(ReleaseNotesSerialization.DeserializeBundle(content), []);
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			return new Missing();
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(ex, "Could not read bundle {Prefix}{File}", scope.Prefix, file);
			return new Unreadable<Bundle>([
				new Diagnostic { Severity = Severity.Warning, File = scope.Prefix + file, Message = ex.Message }
			]);
		}
	}

	private static string? TargetForProduct(Bundle bundle, string product)
	{
		var match = bundle.Products.FirstOrDefault(p => string.Equals(p.ProductId, product, StringComparison.Ordinal));
		return (match ?? bundle.Products[0]).Target;
	}

	private async Task<bool> TryDeleteManifest(ChangelogScope scope, string etag, int attempt, Cancel ctx)
	{
		try
		{
			_ = await s3Client.DeleteObjectAsync(
				new DeleteObjectRequest { BucketName = publicBucketName, Key = scope.RegistryKey, IfMatch = etag },
				ctx
			);
			_metrics.IncrementRegistryDeletes();
			_logger.LogInformation("Deleted public manifest {Key}: the group is empty", scope.RegistryKey);
			return true;
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			// Another reconciler removed it first; converged all the same.
			return true;
		}
		catch (AmazonS3Exception ex) when (IsConditionalWriteConflict(ex))
		{
			_metrics.IncrementWriteConflicts();
			_logger.LogInformation(
				"Public manifest {Key} changed concurrently during delete (attempt {Attempt}/{Max}); re-listing and retrying",
				scope.RegistryKey,
				attempt,
				MaxWriteAttempts
			);
			return false;
		}
	}

	private async Task<bool> TryPutManifest(ChangelogScope scope, string json, string? etag, int attempt, Cancel ctx)
	{
		var request = new PutObjectRequest
		{
			BucketName = publicBucketName,
			Key = scope.RegistryKey,
			ContentBody = json,
			ContentType = "application/json"
		};

		// Optimistic concurrency: update only if unchanged, create only if still absent.
		if (etag is null)
			request.IfNoneMatch = "*";
		else
			request.IfMatch = etag;

		try
		{
			_ = await s3Client.PutObjectAsync(request, ctx);
			return true;
		}
		catch (AmazonS3Exception ex) when (IsConditionalWriteConflict(ex))
		{
			_metrics.IncrementWriteConflicts();
			_logger.LogInformation(
				"Public manifest {Key} changed concurrently (attempt {Attempt}/{Max}); re-listing and retrying",
				scope.RegistryKey,
				attempt,
				MaxWriteAttempts
			);
			return false;
		}
	}

	// 412 = a plain conditional-request loss; 409 = ConditionalRequestConflict, S3's signal for
	// concurrent conditional writers on the same key. Both mean: re-read state and retry.
	private static bool IsConditionalWriteConflict(AmazonS3Exception ex) =>
		ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict;

	private async Task BackOff(int attempt, Cancel ctx)
	{
		if (_retryBaseDelay <= TimeSpan.Zero)
			return;
		var jitter = TimeSpan.FromMilliseconds(Random.Shared.NextDouble() * _retryBaseDelay.TotalMilliseconds);
		await Task.Delay((_retryBaseDelay * attempt) + jitter, ctx);
	}

	private static List<RegistryBundle> Sort(IEnumerable<RegistryBundle> entries) =>
		[.. entries.OrderByDescending(b => VersionOrDate.Parse(b.Target ?? string.Empty)).ThenBy(b => b.File, StringComparer.Ordinal)];

	private static string NormalizeETag(string? etag) => etag?.Trim('"') ?? string.Empty;

	private static bool BundlesEqual(IReadOnlyList<RegistryBundle> a, IReadOnlyList<RegistryBundle> b)
	{
		if (a.Count != b.Count)
			return false;

		for (var i = 0; i < a.Count; i++)
		{
			if (
				!string.Equals(a[i].File, b[i].File, StringComparison.Ordinal)
				|| !string.Equals(a[i].Target, b[i].Target, StringComparison.Ordinal)
				|| !string.Equals(a[i].ETag, b[i].ETag, StringComparison.Ordinal)
			)
				return false;
		}

		return true;
	}
}
