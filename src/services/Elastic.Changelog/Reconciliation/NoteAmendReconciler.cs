// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Reconciliation;

/// <summary>
/// Compares each note in the per-version notes indexes against published bundles for the same
/// version, and either creates or deletes a reconciler-owned amend sidecar
/// (<c>{parent}.amend-notes.yaml</c>) that carries notes that arrived after the release shipped.
/// Also updates each <c>bundle_seq</c> in the notes index: 0 = no bundle yet, 1 = shipped in the
/// original bundle or a human amend, 2 = carried by the reconciler amend sidecar.
/// </summary>
/// <remarks>
/// <para>
/// This reconciler is <b>idempotent</b>: the sidecar is rebuilt from current state on every pass,
/// so a redelivered or out-of-order S3 event cannot produce a duplicate amend.
/// </para>
/// <para>
/// Matching notes against bundle entries uses the <b>leaf file name</b> (case-insensitive), not
/// the checksum. The checksum is unreliable for identity because the scrubber re-serializes content
/// when it strips private references, so a public pool object's hash differs from the one a
/// locally-bundled entry recorded. A missing <c>file:</c> block on an entry means the shipped
/// status is unknown (hand-authored bundles); those versions are skipped to avoid false positives.
/// </para>
/// </remarks>
public sealed class NoteAmendReconciler(
	ILoggerFactory logFactory,
	IAmazonS3 s3Client,
	string publicBucketName,
	NotesIndexReconciler notesIndexReconciler,
	TimeSpan? retryBaseDelay = null,
	ReconcileMetrics? metrics = null
)
{
	private const int MaxParallelWrites = 4;

	private readonly ILogger _logger = logFactory.CreateLogger<NoteAmendReconciler>();
	private readonly ReconcileMetrics _metrics = metrics ?? new ReconcileMetrics();
	private readonly TimeSpan _retryBaseDelay = retryBaseDelay ?? TimeSpan.FromMilliseconds(200);

	/// <summary>
	/// For the given repository scope, scans every product's bundle registry to determine which
	/// notes have shipped and which are late, writes or deletes the reconciler-owned amend sidecars,
	/// and re-writes the notes indexes with correct <c>bundle_seq</c> values.
	/// </summary>
	/// <param name="notesScope">The notes scope for this repo.</param>
	/// <param name="notesByVersion">Output of <see cref="NotesIndexReconciler.ReconcileRepoAsync"/>.</param>
	/// <param name="ctx">Cancellation token.</param>
	/// <exception cref="AmendReconcileAbortedException">An object could not be read after earlier products changed their sidecars.</exception>
	/// <returns>
	/// The products whose registry needs a rebuild: the amend-notes file was written or deleted, or it
	/// exists but the registry does not list it yet. Writing the file raises no event that would do it.
	/// </returns>
	public async Task<IReadOnlyCollection<string>> ReconcileAsync(
		ChangelogScope notesScope,
		IReadOnlyDictionary<string, IReadOnlyList<NoteIndexEntry>> notesByVersion,
		Cancel ctx
	)
	{
		if (notesByVersion.Count == 0)
			return [];

		var groupParts = notesScope.Group.Split('/');
		var (org, repo) = (groupParts[0], groupParts[1]);

		// Track bundle_seq for each (version → path → seq).  Default 0 = unreleased.
		var seqMap = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
		foreach (var (version, notes) in notesByVersion)
			seqMap[version] = notes.ToDictionary(n => n.Path, _ => 0, StringComparer.Ordinal);

		// An item that cannot be classified (an unreadable bundle) is isolated: its notes keep the bundle_seq the indexes
		// already hold, instead of being reset to 0 by the rewrite below.
		var run = new AmendRun();

		// List all product names from the bundle tree.
		var products = await ListBundleProductsAsync(ctx);
		_logger.LogDebug("NoteAmendReconciler: scanning {Count} bundle product(s) for repo {Org}/{Repo}", products.Count, org, repo);

		var changedProducts = new List<string>();
		foreach (var product in products)
		{
			ctx.ThrowIfCancellationRequested();
			if (await ProcessProductAsync(org, repo, product, notesByVersion, seqMap, run, ctx))
				changedProducts.Add(product);
		}

		// Re-write notes indexes with the updated bundle_seq values.
		await Parallel.ForEachAsync(notesByVersion, new ParallelOptions
		{
			MaxDegreeOfParallelism = MaxParallelWrites,
			CancellationToken = ctx
		}, async (kvp, ct) =>
		{
			var (version, notes) = kvp;
			var seqs = seqMap[version];
			var updatedEntries = notes
				.Select(n => n with { BundleSeq = ClassifiedOrCarried(n, seqs, run.IsolatedPaths(version)) })
				.OrderBy(n => n.Path, StringComparer.Ordinal)
				.ToList<NoteIndexEntry>();
			var indexKey = ChangelogKeys.NotesIndexKey(org, repo, version);
			await notesIndexReconciler.WriteIndexAsync(indexKey, updatedEntries, ct);
		});

		if (run.Problems.Count > 0)
			throw new ReconcileIncompleteException(notesScope.ToString(), [.. run.Problems.Values], changedProducts);

		return changedProducts;
	}

	// A note some product classified keeps that value; one that only isolated items could have classified keeps what the index held
	// (notesByVersion carries it from the previous reconcile); everything else is unreleased.
	private static int ClassifiedOrCarried(NoteIndexEntry note, Dictionary<string, int> classified, IReadOnlySet<string> isolated) =>
		classified.TryGetValue(note.Path, out var seq) && seq > 0 ? seq : isolated.Contains(note.Path) ? note.BundleSeq : 0;

	/// <summary>What one reconcile pass isolated: the unreadable objects, and per version the notes whose classification is unknown.</summary>
	private sealed class AmendRun
	{
		private readonly Dictionary<string, HashSet<string>> _isolated = [with(StringComparer.Ordinal)];
		private static readonly HashSet<string> None = [];

		public Dictionary<string, UnreadableObject> Problems { get; } = [with(StringComparer.Ordinal)];

		public IReadOnlySet<string> IsolatedPaths(string version) => _isolated.TryGetValue(version, out var set) ? set : None;

		public bool Isolate(UnreadableObject problem, string version, IEnumerable<string> paths)
		{
			_ = Problems.TryAdd(problem.Key, problem);
			if (!_isolated.TryGetValue(version, out var set))
				_isolated[version] = set = [with(StringComparer.Ordinal)];
			set.UnionWith(paths);
			return false;
		}
	}

	// -----------------------------------------------------------------------------------------
	// Product scanning
	// -----------------------------------------------------------------------------------------

	private async Task<IReadOnlyList<string>> ListBundleProductsAsync(Cancel ctx)
	{
		var products = new List<string>();
		var request = new ListObjectsV2Request { BucketName = publicBucketName, Prefix = ChangelogKeys.BundlePrefix, Delimiter = "/" };

		ListObjectsV2Response response;
		do
		{
			response = await s3Client.ListObjectsV2Async(request, ctx);
			foreach (var prefix in response.CommonPrefixes ?? [])
			{
				// CommonPrefix is like "bundle/elasticsearch/" — strip the outer segments.
				var inner = prefix[ChangelogKeys.BundlePrefix.Length..];
				var product = inner.TrimEnd('/');
				if (!string.IsNullOrEmpty(product))
					products.Add(product);
			}
			request.ContinuationToken = response.NextContinuationToken;
		}
		while (response.IsTruncated == true);

		return products;
	}

	private async Task<bool> ProcessProductAsync(
		string org,
		string repo,
		string product,
		IReadOnlyDictionary<string, IReadOnlyList<NoteIndexEntry>> notesByVersion,
		Dictionary<string, Dictionary<string, int>> seqMap,
		AmendRun run,
		Cancel ctx
	)
	{
		// Read this product's bundle registry.
		var registryKey = ChangelogKeys.BundleRegistryKey(product);
		ChangelogRegistry? registry;
		try
		{
			using var response = await s3Client.GetObjectAsync(
				new GetObjectRequest { BucketName = publicBucketName, Key = registryKey },
				ctx
			);
			await using var stream = response.ResponseStream;
			registry = await JsonSerializer.DeserializeAsync(stream, ChangelogRegistryJsonContext.Default.ChangelogRegistry, ctx);
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			return false;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// Isolated: no note can be classified against this product, so its notes keep the bundle_seq they hold.
			var problem = new UnreadableObject(publicBucketName, registryKey, ex.Message);
			_logger.LogError(ex, "Could not read {Object}; product {Product} is left out of this reconcile", problem, product);
			foreach (var (version, notes) in notesByVersion)
				_ = run.Isolate(problem, version, notes.Select(n => n.Path));
			return false;
		}

		if (registry is null || registry.Bundles.Count == 0)
			return false;

		var amendNotesChanged = false;

		// For each version that has notes, look for a matching parent bundle.
		foreach (var (version, notes) in notesByVersion)
		{
			ctx.ThrowIfCancellationRequested();

			var search = await FindParentAsync(product, version, repo, registry, ctx);
			if (search.Value is ParentUnreadable unreadableParent)
			{
				_ = IsolateVersion(run, unreadableParent.Problem, version, notes);
				continue;
			}
			if (search.Value is not ParentFound { Parent: var parent })
				continue; // No bundle for this repository yet → every note stays at bundle_seq 0.

			// A version shared by several products carries notes for only some of them; the
			// product-scoped index lists the ones that target this product.
			var forProduct = await NotesForProductAsync(org, repo, product, version, notes, ctx);
			if (forProduct.Value is UnreadableProductNotes unreadableIndex)
			{
				_ = IsolateVersion(run, unreadableIndex.Problem, version, notes);
				continue;
			}
			var productNotes = forProduct.Value is ProductNotes found ? found.Notes : [];
			var productSeqs = new Dictionary<string, int>(StringComparer.Ordinal);
			var outcome = await ProcessVersionBundleAsync(org, repo, product, parent, registry, version, productNotes, productSeqs, ctx);
			if (outcome.Value is VersionIsolated isolated)
			{
				_ = IsolateVersion(run, isolated.Problem, version, productNotes);
				continue;
			}
			amendNotesChanged |= outcome.Value is VersionReconciled { AmendNotesChanged: true };

			foreach (var (path, seq) in productSeqs)
				seqMap[version][path] = seq;
			var stamp = await notesIndexReconciler.StampBundleSeqAsync(
				ChangelogKeys.NotesIndexKey(org, repo, product, version),
				new NotesIndexMetadata(product, version),
				productSeqs,
				ctx
			);
			if (stamp.Value is StampSkipped skipped)
				_ = IsolateVersion(run, skipped.Problem, version, productNotes);
		}

		return amendNotesChanged;
	}

	private bool IsolateVersion(AmendRun run, UnreadableObject problem, string version, IEnumerable<NoteIndexEntry> notes)
	{
		_logger.LogError(
			"Could not read {Object}; the notes of version {Version} are not reconciled against it and keep their bundle_seq",
			problem,
			version
		);
		return run.Isolate(problem, version, notes.Select(n => n.Path));
	}

	private async Task<VersionBundleOutcome> ProcessVersionBundleAsync(
		string org,
		string repo,
		string product,
		ParentBundle found,
		ChangelogRegistry registry,
		string version,
		IReadOnlyList<NoteIndexEntry> notes,
		Dictionary<string, int> seqByPath,
		Cancel ctx
	)
	{
		var (parentFile, parent) = (found.File, found.Bundle);
		var parentKey = $"{ChangelogKeys.BundlePrefix}{product}/{parentFile}";

		// A bundle with no file-annotated entries (hand-authored / legacy) has no reliable
		// shipped set — skip to avoid false positives.
		var parentHasFileAnnotations = parent.Entries.Any(e => !string.IsNullOrEmpty(e.File?.Name));
		if (parent.Entries.Count > 0 && !parentHasFileAnnotations)
		{
			_logger.LogDebug(
				"Parent bundle {Key} has no file annotations; skipping amend-notes reconcile for version {Version}",
				parentKey,
				version
			);
			return new VersionReconciled(false);
		}

		// Read existing numeric amend bundles (in order) to compute the full merged set.
		var numericAmends = registry
			.Bundles
			.Where(
				b => !string.IsNullOrEmpty(b.File) && BundleAmendMerger.IsAmendFile(b.File) && BundleAmendMerger.GetAmendFileNumber(
					b.File
				) > 0 && string.Equals(BundleAmendMerger.GetParentBundlePath(b.File), parentFile, StringComparison.OrdinalIgnoreCase)
			)
			.OrderBy(b => BundleAmendMerger.GetAmendFileNumber(b.File!))
			.ToList();

		// An amend the registry does not list yet (the registry reconcile isolated it as unreadable, or has not run) is invisible above.
		// If it cannot be read it could be what shipped a note, so it isolates the version like a listed one.
		var unlisted = await FindUnreadableUnlistedAmendAsync(product, parentFile, numericAmends.Select(b => b.File!), ctx);
		if (unlisted is { } hidden)
			return new VersionIsolated(hidden);

		var amendBundles = new List<Bundle>(numericAmends.Count);
		foreach (var amend in numericAmends)
		{
			var amendKey = $"{ChangelogKeys.BundlePrefix}{product}/{amend.File}";
			var read = await TryReadBundleAsync(amendKey, ctx);
			// Without the amend, the notes it shipped would be classed late and rewritten into the amend-notes sidecar and the
			// bundle_seq values. This (product, version) is isolated: nothing is derived from it and what exists stays as it is.
			if (read.Value is Unreadable<Bundle> bad)
				return new VersionIsolated(UnreadableObject.From(publicBucketName, amendKey, bad.Findings));
			amendBundles.AddRange(read switch
			{
				Loaded<Bundle> loaded => [loaded.Value],
				Missing => [],
				Unreadable<Bundle> => []
			});
		}

		// Shipped set = parent entries merged with all numeric amends.
		var mergedEntries = BundleAmendMerger.MergeEntries(parent.Entries, amendBundles);
		var shippedLeaves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var entry in mergedEntries)
		{
			var leaf = LeafName(entry.File?.Name);
			if (!string.IsNullOrEmpty(leaf))
				_ = shippedLeaves.Add(leaf);
		}

		// Classify each note.
		var lateNotes = new List<NoteIndexEntry>();
		foreach (var note in notes)
		{
			var leaf = LeafName(note.Path);
			if (leaf is not null && shippedLeaves.Contains(leaf))
				seqByPath[note.Path] = 1; // shipped in original bundle or a human amend
			else
				lateNotes.Add(note);
		}

		// Amend-notes sidecar key.
		var parentStem = Path.GetFileNameWithoutExtension(parentFile);
		var parentExt = Path.GetExtension(parentFile);
		var amendNotesFile = BundleFileName.AmendNotesName(parentStem, parentExt);
		var amendNotesKey = $"{ChangelogKeys.BundlePrefix}{product}/{amendNotesFile}";

		var changed = false;
		if (lateNotes.Count > 0)
		{
			// Fetch each late note's content from the pool to build BundledEntry records.
			var lateEntries = await FetchLateNoteEntriesAsync(org, repo, lateNotes, ctx);
			if (lateEntries.Count > 0)
			{
				var amendBundle = AmendDocumentBuilder.Build(parent.Products, lateEntries, []);
				var newJson = ReleaseNotesSerialization.SerializeBundle(amendBundle);
				// Refresh the registry when the file changed, or exists but is not listed yet (a refresh
				// that failed after an earlier write); an already-listed file needs no rebuild.
				changed = await WriteAmendNotesAsync(amendNotesKey, newJson, ctx)
					|| !registry.Bundles.Any(b => string.Equals(b.File, amendNotesFile, StringComparison.OrdinalIgnoreCase));

				var written = lateEntries.Select(e => e.File!.Name).ToHashSet(StringComparer.Ordinal);
				foreach (var note in lateNotes.Where(n => written.Contains(n.Path)))
					seqByPath[note.Path] = 2; // carried by the reconciler amend
			}
		}
		else
		{
			// All notes are shipped — delete the sidecar if it exists.
			changed = await DeleteAmendNotesIfExistsAsync(amendNotesKey, ctx);
		}

		return new VersionReconciled(changed);
	}

	private async Task<UnreadableObject?> FindUnreadableUnlistedAmendAsync(
		string product,
		string parentFile,
		IEnumerable<string> listed,
		Cancel ctx
	)
	{
		var listedFiles = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
		var stem = Path.GetFileNameWithoutExtension(parentFile);
		var request = new ListObjectsV2Request
		{
			BucketName = publicBucketName,
			Prefix = $"{ChangelogKeys.BundlePrefix}{product}/{stem}.amend-",
			Delimiter = "/"
		};

		ListObjectsV2Response response;
		do
		{
			response = await s3Client.ListObjectsV2Async(request, ctx);
			foreach (var obj in response.S3Objects ?? [])
			{
				var file = obj.Key[$"{ChangelogKeys.BundlePrefix}{product}/".Length..];
				var isNumericAmendOfParent = BundleAmendMerger.IsAmendFile(file)
					&& BundleAmendMerger.GetAmendFileNumber(file) > 0
					&& string.Equals(BundleAmendMerger.GetParentBundlePath(file), parentFile, StringComparison.OrdinalIgnoreCase);
				if (!isNumericAmendOfParent || listedFiles.Contains(file))
					continue;
				if ((await TryReadBundleAsync(obj.Key, ctx)).Value is Unreadable<Bundle> bad)
					return UnreadableObject.From(publicBucketName, obj.Key, bad.Findings);
			}
			request.ContinuationToken = response.NextContinuationToken;
		}
		while (response.IsTruncated == true);

		return null;
	}

	private readonly record struct ParentBundle(string File, Bundle Bundle);

	// Two repos can ship the same product and version (cloud-serverless on one release date), so
	// the parent is the first matching bundle that was bundled from this repository.
	private async Task<ParentSearch> FindParentAsync(string product, string version, string repo, ChangelogRegistry registry, Cancel ctx)
	{
		var candidates = registry.Bundles.Where(
			b => !string.IsNullOrEmpty(b.File) && !BundleAmendMerger.IsAmendFile(b.File) && ChangelogVersionMatch.Matches(
				version,
				b.Target,
				b.File
			)
		);
		foreach (var candidate in candidates)
		{
			var key = $"{ChangelogKeys.BundlePrefix}{product}/{candidate.File}";
			var read = await TryReadBundleAsync(key, ctx);
			// A candidate that cannot be read might be the parent: the version is isolated rather than classed as having no bundle.
			if (read.Value is Unreadable<Bundle> bad)
				return new ParentUnreadable(UnreadableObject.From(publicBucketName, key, bad.Findings));
			var found = read switch
			{
				Loaded<Bundle> loaded when ParentBelongsToRepo(loaded.Value, repo) => new ParentBundle(candidate.File!, loaded.Value),
				Loaded<Bundle> => (ParentBundle?)null,
				Missing => null,
				Unreadable<Bundle> => null
			};
			if (found is { } parent)
				return new ParentFound(parent);
		}

		return new NoParent();
	}

	private sealed record ParentFound(ParentBundle Parent);

	private sealed record NoParent;

	private sealed record ParentUnreadable(UnreadableObject Problem);

	private readonly union ParentSearch(ParentFound, NoParent, ParentUnreadable);

	private sealed record VersionReconciled(bool AmendNotesChanged);

	private sealed record VersionIsolated(UnreadableObject Problem);

	private readonly union VersionBundleOutcome(VersionReconciled, VersionIsolated);

	private static bool ParentBelongsToRepo(Bundle parent, string repo)
	{
		// Legacy bundles record no repository; only an explicit, different one rules the parent out.
		var repos = parent.Products.Where(p => !string.IsNullOrEmpty(p.Repo)).ToList();
		return repos.Count == 0 || repos.Any(p => string.Equals(p.Repo, repo, StringComparison.OrdinalIgnoreCase));
	}

	private async Task<ProductNotesResult> NotesForProductAsync(
		string org,
		string repo,
		string product,
		string version,
		IReadOnlyList<NoteIndexEntry> versionNotes,
		Cancel ctx
	)
	{
		var paths = await notesIndexReconciler.ReadIndexPathsAsync(ChangelogKeys.NotesIndexKey(org, repo, product, version), ctx);
		return paths switch
		{
			IndexedNotePaths indexed => new ProductNotes([.. versionNotes.Where(n => indexed.Paths.Contains(n.Path))]),
			// No product index means a legacy repo that only has the version-union index.
			NoNotesIndex => new ProductNotes(versionNotes),
			// Not a legacy repo: the index exists, so its notes cannot be told apart. This (product, version) is isolated.
			UnreadableNotesIndex unreadable => new UnreadableProductNotes(unreadable.Problem)
		};
	}

	private sealed record ProductNotes(IReadOnlyList<NoteIndexEntry> Notes);

	private sealed record UnreadableProductNotes(UnreadableObject Problem);

	private readonly union ProductNotesResult(ProductNotes, UnreadableProductNotes);

	// -----------------------------------------------------------------------------------------
	// Note content fetching
	// -----------------------------------------------------------------------------------------

	private async Task<List<BundledEntry>> FetchLateNoteEntriesAsync(
		string org,
		string repo,
		IReadOnlyList<NoteIndexEntry> lateNotes,
		Cancel ctx
	)
	{
		var entries = new List<BundledEntry>(lateNotes.Count);
		foreach (var note in lateNotes)
		{
			ctx.ThrowIfCancellationRequested();
			var key = $"changelog/{org}/{repo}/{note.Path}";
			try
			{
				using var response = await s3Client.GetObjectAsync(new GetObjectRequest { BucketName = publicBucketName, Key = key }, ctx);

				await using var stream = response.ResponseStream;
				using var reader = new StreamReader(stream);
				var yaml = await reader.ReadToEndAsync(ctx);

				var normalized = ReleaseNotesSerialization.NormalizeYaml(yaml);
				var dto = SharpYaml.YamlSerializer.Deserialize<ChangelogEntryDto>(
					normalized,
					ReleaseNotesSerialization.GetEntryDeserializerOptions(key)
				)
					?? throw new InvalidOperationException("Failed to deserialize changelog entry YAML.");
				if (dto.Ignore is true)
				{
					_logger.LogInformation("Late note {Key} is marked ignore: true; skipping", key);
					continue;
				}

				var entry = ReleaseNotesSerialization.ConvertEntry(dto);
				var checksum = ChangelogBundlingService.ComputeSha1(yaml);

				entries.Add(entry.ToBundledEntry() with { File = new BundledFile { Name = note.Path, Checksum = checksum } });
			}
			catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
			{
				_logger.LogWarning("Late note {Key} not found in pool; skipping", key);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				_logger.LogWarning(ex, "Could not read late note {Key}; skipping", key);
			}
		}
		return entries;
	}

	// -----------------------------------------------------------------------------------------
	// Conditional S3 write / delete
	// -----------------------------------------------------------------------------------------

	private async Task<bool> WriteAmendNotesAsync(string key, string newJson, Cancel ctx)
	{
		const int maxAttempts = 5;
		for (var attempt = 1; attempt <= maxAttempts; attempt++)
		{
			ctx.ThrowIfCancellationRequested();
			try
			{
				// Read current ETag for conditional PUT.
				string? currentETag = null;
				try
				{
					var head = await s3Client.GetObjectMetadataAsync(
						new GetObjectMetadataRequest { BucketName = publicBucketName, Key = key },
						ctx
					);
					currentETag = head.ETag;
				}
				catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound) { }

				// Skip when content is unchanged.
				if (currentETag is not null)
				{
					try
					{
						using var existing = await s3Client.GetObjectAsync(
							new GetObjectRequest { BucketName = publicBucketName, Key = key },
							ctx
						);
						await using var existStream = existing.ResponseStream;
						using var existReader = new StreamReader(existStream);
						var existingJson = await existReader.ReadToEndAsync(ctx);
						if (existingJson == newJson)
						{
							_logger.LogDebug("Amend-notes {Key} is unchanged; skipping write", key);
							return false;
						}
					}
					catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
					{
						currentETag = null;
					}
				}

				var putRequest = new PutObjectRequest
				{
					BucketName = publicBucketName,
					Key = key,
					ContentBody = newJson,
					ContentType = "application/yaml"
				};
				if (currentETag is not null)
					putRequest.IfMatch = currentETag.Trim('"');
				else
					putRequest.IfNoneMatch = "*";

				_ = await s3Client.PutObjectAsync(putRequest, ctx);
				_metrics.IncrementRegistryWrites();
				_logger.LogInformation("Wrote amend-notes sidecar {Key}", key);
				return true;
			}
			catch (AmazonS3Exception ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed || (int)ex.StatusCode == 409)
			{
				if (attempt >= maxAttempts)
				{
					_logger.LogError("Amend-notes write {Key} failed after {Max} conditional conflicts", key, maxAttempts);
					throw;
				}
				var jitter = TimeSpan.FromMilliseconds(Random.Shared.NextDouble() * 100);
				var delay = (_retryBaseDelay * attempt) + jitter;
				await Task.Delay(delay, ctx);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				if (attempt >= maxAttempts)
					throw;
				await Task.Delay(_retryBaseDelay * attempt, ctx);
				_logger.LogDebug(ex, "Amend-notes write {Key} failed (attempt {A}/{Max}); retrying", key, attempt, maxAttempts);
			}
		}

		return false;
	}

	private async Task<bool> DeleteAmendNotesIfExistsAsync(string key, Cancel ctx)
	{
		try
		{
			var head = await s3Client.GetObjectMetadataAsync(
				new GetObjectMetadataRequest { BucketName = publicBucketName, Key = key },
				ctx
			);
			var etag = head.ETag;

			_ = await s3Client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = publicBucketName, Key = key, IfMatch = etag }, ctx);
			_logger.LogInformation("Deleted stale amend-notes sidecar {Key}", key);
			return true;
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			// Nothing to delete — this is the expected steady state when all notes are shipped.
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
		{
			// Another reconciler deleted or replaced it concurrently — safe to ignore.
			_logger.LogDebug("Amend-notes {Key} was updated concurrently; delete skipped", key);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(ex, "Could not delete stale amend-notes sidecar {Key}; will retry on next reconcile", key);
		}

		return false;
	}

	// -----------------------------------------------------------------------------------------
	// S3 bundle reading
	// -----------------------------------------------------------------------------------------

	private async Task<ReadResult<Bundle>> TryReadBundleAsync(string key, Cancel ctx)
	{
		try
		{
			using var response = await s3Client.GetObjectAsync(new GetObjectRequest { BucketName = publicBucketName, Key = key }, ctx);
			await using var stream = response.ResponseStream;
			using var reader = new StreamReader(stream);
			var yaml = await reader.ReadToEndAsync(ctx);
			return new Loaded<Bundle>(ReleaseNotesSerialization.DeserializeBundle(yaml), []);
		}
		catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			_logger.LogDebug("Bundle {Key} not found; skipping", key);
			return new Missing();
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(ex, "Could not read bundle {Key}", key);
			return new Unreadable<Bundle>([new Diagnostic { Severity = Severity.Warning, File = key, Message = ex.Message }]);
		}
	}

	// -----------------------------------------------------------------------------------------
	// Helpers
	// -----------------------------------------------------------------------------------------

	private static string? LeafName(string? path)
	{
		if (string.IsNullOrEmpty(path))
			return null;
		var normalized = path.Replace('\\', '/');
		var slash = normalized.LastIndexOf('/');
		return slash >= 0 ? normalized[(slash + 1)..] : normalized;
	}
}
