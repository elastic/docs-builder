// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Evaluation;

/// <summary>An amend file's findings, and its summary when the file could be read.</summary>
public sealed record AmendValidationResult(IReadOnlyList<EntryFileFinding> Findings, AmendSummary? Summary);

/// <summary>
/// Checks a numbered amend file (<c>{parent}.amend-{N}.yaml</c>) that a PR adds or changes: the shape of the file,
/// and, when a <see cref="CdnChangelogFetcher"/> is given, that the parent bundle is published in the product trees the amend is
/// uploaded to, that a published amend of the same name is not rewritten, and that its exclusions name entries the bundle has.
/// Without a fetcher the registry checks are skipped.
/// </summary>
public class ChangelogAmendValidator(CdnChangelogFetcher? fetcher)
{
	public async Task<AmendValidationResult> ValidateAsync(string filePath, string content, Cancel ctx)
	{
		var fileName = Path.GetFileName(filePath);
		if (BundleAmendMerger.IsNotesAmendFile(fileName))
			return Failed(filePath, "the .amend-notes sidecar is written by the changelog scrubber; do not create or edit it");

		var number = BundleAmendMerger.GetAmendFileNumber(fileName);
		var parentFile = BundleAmendMerger.GetParentBundlePath(fileName);
		if (number <= 0 || parentFile is null)
			return Failed(filePath, $"amend file name '{fileName}' must be {{parent}}.amend-{{N}}.yaml with N of 1 or more");

		Bundle amend;
		try
		{
			amend = ReleaseNotesSerialization.DeserializeBundle(content);
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			return Failed(filePath, $"YAML parse error: {ex.Message}");
		}

		var findings = ValidateShape(filePath, amend);
		var summary = new AmendSummary
		{
			File = filePath,
			Parent = parentFile,
			Added = amend.Entries.Count,
			Removed = amend.ExcludeEntries.Count,
			RemovalsUnchecked = amend.ExcludeEntries.Count > 0,
			IntroReplaced = amend.Description is not null
		};

		if (findings.Any(f => f.Severity == FindingSeverity.Error) || fetcher is null)
			return new AmendValidationResult(findings, summary);

		var registry = await CheckRegistryAsync(new AmendUnderCheck(filePath, content, amend, parentFile), ctx);
		findings.AddRange(registry.Findings);
		if (registry.Published is null || findings.Any(f => f.Severity == FindingSeverity.Error) || amend.ExcludeEntries.Count == 0)
			return new AmendValidationResult(findings, summary);

		var exclusions = await CheckExclusionsAsync(
			new AmendUnderCheck(filePath, content, amend, parentFile),
			number,
			registry.Published,
			ctx
		);
		findings.AddRange(exclusions.Findings);
		return new AmendValidationResult(
			findings,
			exclusions.Checked
				? summary with { Removed = exclusions.Matched, Unmatched = exclusions.Unmatched, RemovalsUnchecked = false }
				: summary
		);
	}

	private static AmendValidationResult Failed(string filePath, string message) =>
		new([new EntryFileFinding(filePath, FindingSeverity.Error, message)], null);

	private static List<EntryFileFinding> ValidateShape(string filePath, Bundle amend)
	{
		var findings = new List<EntryFileFinding>();
		if (amend.Products.Count == 0)
		{
			findings.Add(
				Error(
					filePath,
					"the amend lists no products; create it again with changelog bundle-amend so it carries the parent's products"
				)
			);
			return findings;
		}

		if (amend.Entries.Count == 0 && amend.ExcludeEntries.Count == 0 && amend.Description is null)
			findings.Add(
				new EntryFileFinding(
					filePath,
					FindingSeverity.Warning,
					"the amend adds no entries, removes none and sets no description, so it changes nothing"
				)
			);

		var products = amend.Products.Select(p => p.ProductId).ToHashSet(StringComparer.OrdinalIgnoreCase);
		for (var i = 0; i < amend.Entries.Count; i++)
			findings.AddRange(ValidateAddedEntry(filePath, i, amend.Entries[i], products));

		for (var i = 0; i < amend.ExcludeEntries.Count; i++)
		{
			if (string.IsNullOrWhiteSpace(amend.ExcludeEntries[i].File?.Name))
				findings.Add(Error(filePath, $"exclude-entries[{i}].file.name is required"));
		}

		return findings;
	}

	private static IEnumerable<EntryFileFinding> ValidateAddedEntry(
		string filePath,
		int index,
		BundledEntry entry,
		HashSet<string> amendProducts
	)
	{
		if (string.IsNullOrWhiteSpace(entry.Title))
			yield return Error(filePath, $"entries[{index}].title is required");
		if (entry.Type is null)
			yield return Error(filePath, $"entries[{index}].type is required");

		var entryProducts = entry.Products ?? [];
		if (entryProducts.Count == 0)
			yield return Error(filePath, $"entries[{index}].products is required");
		else if (!entryProducts.Any(p => amendProducts.Contains(p.ProductId)))
			yield return Error(
				filePath,
				$"entries[{index}] lists products [{string.Join(", ", entryProducts.Select(p => p.ProductId))}] but the amend is for [{string.Join(", ", amendProducts)}]"
			);
	}

	private readonly record struct AmendUnderCheck(string FilePath, string Content, Bundle Amend, string ParentFile);

	/// <summary>The findings of the registry checks, and the first product tree that lists the parent (null when none does).</summary>
	private sealed record RegistryCheck(IReadOnlyList<EntryFileFinding> Findings, Published? Published, Uri? BaseUri);

	/// <summary>
	/// Reads the registry of every product the amend is uploaded to. The parent must be published in at least one of them; a tree that
	/// cannot be read is an error, because it may hold an amend of the same name. In each tree that lists an amend of this name, the
	/// published amend must be the same amend. Only that amend is downloaded, and only when the registry lists it.
	/// </summary>
	private async Task<RegistryCheck> CheckRegistryAsync(AmendUnderCheck amend, Cancel ctx)
	{
		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
			return new RegistryCheck(
				[
					Error(
						amend.FilePath,
						$"No valid changelog CDN base URL is configured. Set the {ChangelogCdn.BaseUrlEnvironmentVariable} environment variable to an absolute http(s) URL."
					)
				],
				null,
				null
			);

		var products = amend
			.Amend
			.Products
			.Select(p => p.ProductId)
			.Where(id => !string.IsNullOrWhiteSpace(id))
			.Distinct(StringComparer.Ordinal)
			.ToList();
		var published = new List<Published>();
		var notPublished = new List<string>();
		var unavailable = new List<RegistryUnavailable>();
		foreach (var product in products)
		{
			switch (await fetcher!.GetBundleStatusAsync(baseUri, product, amend.ParentFile, ctx).ConfigureAwait(false))
			{
				case Published listed:
					published.Add(listed);
					break;
				case RegistryUnavailable registryUnavailable:
					unavailable.Add(registryUnavailable);
					break;
				case NotPublished:
					notPublished.Add(product);
					break;
			}
		}

		if (published.Count == 0)
			return new RegistryCheck([NotReleased(amend, products, unavailable)], null, baseUri);

		if (unavailable.Count > 0)
			return new RegistryCheck(
				[
					Error(
						amend.FilePath,
						$"cannot read the published amends of '{amend.ParentFile}' in every product tree the amend is uploaded to: {string.Join(" ", unavailable.Select(u => $"{u.Product}: {u.Reason}"))}"
					)
				],
				null,
				baseUri
			);

		var findings = new List<EntryFileFinding>();
		if (notPublished.Count > 0)
			findings.Add(
				new EntryFileFinding(
					amend.FilePath,
					FindingSeverity.Warning,
					$"'{amend.ParentFile}' is not in the published bundle registry for {string.Join(", ", notPublished)}. The amend is uploaded there without a published parent."
				)
			);

		foreach (var tree in published)
			findings.AddRange(
				await CheckPublishedAmendUnchangedAsync(amend, new PublishedTree(baseUri, tree, published), ctx).ConfigureAwait(false)
			);

		return new RegistryCheck(findings, published[0], baseUri);
	}

	private static EntryFileFinding NotReleased(
		AmendUnderCheck amend,
		IReadOnlyList<string> products,
		IReadOnlyList<RegistryUnavailable> unavailable
	) =>
		unavailable.Count > 0
			? Error(
				amend.FilePath,
				$"cannot confirm that '{amend.ParentFile}' was released: {string.Join(" ", unavailable.Select(u => u.Reason))}"
			)
			: Error(
				amend.FilePath,
				$"'{amend.ParentFile}' has not been released: it is not in the published bundle registry for {string.Join(", ", products)}. " +
					"Only a released bundle can be amended. To change an unreleased version, add or edit its changelog files."
			);

	private readonly record struct PublishedTree(Uri BaseUri, Published Tree, IReadOnlyList<Published> AllTrees);

	/// <summary>
	/// A published amend is immutable: the same amend is a re-upload, a different one needs the next number. The two are compared by
	/// <see cref="AmendFingerprint"/>, because the published copy is scrubbed and differs from the authored file in private references
	/// and text.
	/// </summary>
	private async Task<IReadOnlyList<EntryFileFinding>> CheckPublishedAmendUnchangedAsync(
		AmendUnderCheck amend,
		PublishedTree location,
		Cancel ctx
	)
	{
		var fileName = Path.GetFileName(amend.FilePath);
		var listed = location.Tree.Amends.FirstOrDefault(a => string.Equals(a.File, fileName, StringComparison.OrdinalIgnoreCase));
		if (listed is null)
			return [];

		var errors = new List<string>();
		var fetched = await fetcher!.FetchPublishedFileAsync(
			location.BaseUri,
			location.Tree.Product,
			listed,
			errors.Add,
			ctx
		).ConfigureAwait(false);
		if (fetched is null)
			return [
				Error(
					amend.FilePath,
					$"cannot read the published amend '{fileName}' in the {location.Tree.Product} tree: {string.Join(" ", errors)}"
				)
			];

		string publishedFingerprint;
		try
		{
			publishedFingerprint = AmendFingerprint.Compute(ReleaseNotesSerialization.DeserializeBundle(fetched.Value.Content));
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			return [
				Error(amend.FilePath, $"cannot parse the published amend '{fileName}' in the {location.Tree.Product} tree: {ex.Message}")
			];
		}

		if (publishedFingerprint == AmendFingerprint.Compute(amend.Amend))
			return [];

		var next = location
			.AllTrees
			.SelectMany(t => t.Amends)
			.Select(a => BundleAmendMerger.GetAmendFileNumber(a.File))
			.DefaultIfEmpty(0)
			.Max()
			+ 1;
		var nextName = $"{Path.GetFileNameWithoutExtension(amend.ParentFile)}.amend-{next}{Path.GetExtension(amend.ParentFile)}";
		return [
			Error(
				amend.FilePath,
				$"'{fileName}' is already published in the {location.Tree.Product} tree, and this file differs from it in its products, the entries and exclusions it names, or whether it sets the intro. " +
					$"A published amend cannot change; add your changes as '{nextName}'. (Private references and text are not compared, because the changelog scrubber rewrites them.)"
			)
		];
	}

	private sealed record ExclusionCheck(IReadOnlyList<EntryFileFinding> Findings, bool Checked, int Matched, int Unmatched);

	/// <summary>
	/// Checks the exclusions against the bundle as it is when the amend applies: the parent plus the numbered amends before this one.
	/// An exclusion that names no entry there (a typo or a stale checksum) removes nothing. When the published bundle cannot be read
	/// the exclusions stay unchecked, and the summary says so.
	/// </summary>
	private async Task<ExclusionCheck> CheckExclusionsAsync(AmendUnderCheck amend, int number, Published tree, Cancel ctx)
	{
		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
			return new ExclusionCheck([], false, 0, 0);

		var errors = new List<string>();
		var named = await fetcher!.FetchNamedBundleAsync(baseUri, tree.Product, amend.ParentFile, errors.Add, ctx).ConfigureAwait(false);
		if (named is null)
			return new ExclusionCheck([], false, 0, 0);

		IReadOnlyList<BundledEntry> effective;
		try
		{
			var prior = named
				.Value
				.AmendSidecars
				.Where(a => !BundleAmendMerger.IsNotesAmendFile(a.FileName) && BundleAmendMerger.GetAmendFileNumber(a.FileName) < number)
				.Select(a => ReleaseNotesSerialization.DeserializeBundle(a.Content))
				.ToList();
			effective = BundleAmendMerger.MergeEntries(ReleaseNotesSerialization.DeserializeBundle(named.Value.Content).Entries, prior);
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			return new ExclusionCheck([], false, 0, 0);
		}

		var findings = new List<EntryFileFinding>();
		var matched = 0;
		for (var i = 0; i < amend.Amend.ExcludeEntries.Count; i++)
		{
			var exclusion = amend.Amend.ExcludeEntries[i];
			if (effective.Any(e => BundleAmendMerger.EntryMatchesExclusion(e, exclusion)))
			{
				matched++;
				continue;
			}

			findings.Add(
				new EntryFileFinding(
					amend.FilePath,
					FindingSeverity.Warning,
					$"exclude-entries[{i}] ('{exclusion.File?.Name}') matches no entry in the bundle at that point, by file name or checksum, so it removes nothing"
				)
			);
		}

		return new ExclusionCheck(findings, true, matched, amend.Amend.ExcludeEntries.Count - matched);
	}

	private static EntryFileFinding Error(string filePath, string message) => new(filePath, FindingSeverity.Error, message);
}
