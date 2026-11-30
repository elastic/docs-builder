// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Evaluation;

/// <summary>An amend file's findings, and its summary when the file could be read.</summary>
public sealed record AmendValidationResult(IReadOnlyList<EntryFileFinding> Findings, AmendSummary? Summary);

/// <summary>An amend file that the PR adds or changes: its path and content.</summary>
public sealed record PrAmend(string Path, string Content);

/// <summary>
/// Checks a numbered amend file (<c>{parent}.amend-{N}.yaml</c>) that a PR adds or changes: the shape of the file,
/// and, when a <see cref="CdnChangelogFetcher"/> is given, that the parent bundle is published in the product trees the amend is
/// uploaded to, that a published amend of the same name is not rewritten, and that its exclusions name entries the bundle has.
/// Without a fetcher the registry checks are skipped.
/// </summary>
public class ChangelogAmendValidator(CdnChangelogFetcher? fetcher)
{
	/// <param name="filePath">Repo-relative path of the amend.</param>
	/// <param name="content">The content of the amend.</param>
	/// <param name="otherAmendsInPr">
	/// The other amend files of the same PR. A lower-numbered amend of the same parent counts as part of the bundle when the
	/// exclusions of this one are checked, so an entry added in <c>amend-1</c> can be excluded in <c>amend-2</c>.
	/// </param>
	/// <param name="ctx">Cancellation token.</param>
	public async Task<AmendValidationResult> ValidateAsync(
		string filePath,
		string content,
		IReadOnlyList<PrAmend> otherAmendsInPr,
		Cancel ctx
	)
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

		var under = new AmendUnderCheck(filePath, content, amend, parentFile);
		var registry = await CheckRegistryAsync(under, ctx);
		findings.AddRange(registry.Findings);
		if (registry.Trees.Count == 0 || findings.Any(f => f.Severity == FindingSeverity.Error) || amend.ExcludeEntries.Count == 0)
			return new AmendValidationResult(findings, summary);

		var exclusions = await CheckExclusionsAsync(
			under,
			new ExclusionScope(number, registry, SiblingAmends(under, number, otherAmendsInPr)),
			ctx
		);
		findings.AddRange(exclusions.Findings);
		return new AmendValidationResult(
			findings,
			exclusions.Checked
				? summary with { Removed = exclusions.Removed, Unmatched = exclusions.Unmatched, RemovalsUnchecked = false }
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

	/// <summary>What the registry of one product says about the parent bundle and the amends listed for it.</summary>
	private sealed record Tree(string Product, PublishedFile? Parent, IReadOnlyList<PublishedFile> Amends, bool ParentListed);

	/// <summary>The findings of the registry checks, every tree that was read, and the ones that list the parent.</summary>
	private sealed record RegistryCheck(IReadOnlyList<EntryFileFinding> Findings, IReadOnlyList<Tree> AllTrees, Uri? BaseUri)
	{
		public IReadOnlyList<Tree> Trees => [.. AllTrees.Where(t => t.ParentListed)];
	}

	/// <summary>
	/// Reads the registry of every product the amend is uploaded to. The parent must be published in at least one of them; a tree that
	/// cannot be read is an error, because it may hold an amend of the same name. In every tree that lists an amend of this name, also
	/// one that lacks the parent (an orphaned amend, which the upload still overwrites), the published amend must be the same amend.
	/// Only that amend is downloaded, and only when the registry lists it.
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
				[],
				null
			);

		var products = amend
			.Amend
			.Products
			.Select(p => p.ProductId)
			.Where(id => !string.IsNullOrWhiteSpace(id))
			.Distinct(StringComparer.Ordinal)
			.ToList();
		var trees = new List<Tree>();
		var unavailable = new List<RegistryUnavailable>();
		foreach (var product in products)
		{
			switch (await fetcher!.GetBundleStatusAsync(baseUri, product, amend.ParentFile, ctx).ConfigureAwait(false))
			{
				case Published listed:
					trees.Add(new Tree(product, listed.Parent, listed.Amends, ParentListed: true));
					break;
				case NotPublished notListed:
					trees.Add(new Tree(product, null, notListed.Amends, ParentListed: false));
					break;
				case RegistryUnavailable registryUnavailable:
					unavailable.Add(registryUnavailable);
					break;
			}
		}

		var withParent = trees.Where(t => t.ParentListed).ToList();
		if (withParent.Count == 0)
			return new RegistryCheck([NotReleased(amend, products, unavailable)], trees, baseUri);

		if (unavailable.Count > 0)
			return new RegistryCheck(
				[
					Error(
						amend.FilePath,
						$"cannot read the published amends of '{amend.ParentFile}' in every product tree the amend is uploaded to: {string.Join(" ", unavailable.Select(u => $"{u.Product}: {u.Reason}"))}"
					)
				],
				trees,
				baseUri
			);

		var findings = new List<EntryFileFinding>();
		var withoutParent = trees.Where(t => !t.ParentListed).Select(t => t.Product).ToList();
		if (withoutParent.Count > 0)
			findings.Add(
				new EntryFileFinding(
					amend.FilePath,
					FindingSeverity.Warning,
					$"'{amend.ParentFile}' is not in the published bundle registry for {string.Join(", ", withoutParent)}. The amend is uploaded there without a published parent."
				)
			);

		foreach (var tree in trees)
			findings.AddRange(await CheckPublishedAmendUnchangedAsync(amend, baseUri, tree, trees, ctx).ConfigureAwait(false));

		return new RegistryCheck(findings, trees, baseUri);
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

	/// <summary>
	/// A published amend is immutable: the same amend is a re-upload, a different one needs the next number. The two are compared by
	/// <see cref="AmendFingerprint"/>, because the published copy is scrubbed and differs from the authored file in private references
	/// and in the text of the intro, the description, the impact and the action.
	/// </summary>
	private async Task<IReadOnlyList<EntryFileFinding>> CheckPublishedAmendUnchangedAsync(
		AmendUnderCheck amend,
		Uri baseUri,
		Tree tree,
		IReadOnlyList<Tree> allTrees,
		Cancel ctx
	)
	{
		var fileName = Path.GetFileName(amend.FilePath);
		var listed = tree.Amends.FirstOrDefault(a => string.Equals(a.File, fileName, StringComparison.OrdinalIgnoreCase));
		if (listed is null)
			return [];

		var published = await DownloadBundleAsync(baseUri, tree.Product, listed, ctx).ConfigureAwait(false);
		if (published.Bundle is null)
			return [Error(amend.FilePath, $"cannot read the published amend '{fileName}' in the {tree.Product} tree: {published.Problem}")];

		if (AmendFingerprint.Compute(published.Bundle) == AmendFingerprint.Compute(amend.Amend))
			return [];

		var next = allTrees.SelectMany(t => t.Amends).Select(a => BundleAmendMerger.GetAmendFileNumber(a.File)).DefaultIfEmpty(0).Max() + 1;
		var nextName = $"{Path.GetFileNameWithoutExtension(amend.ParentFile)}.amend-{next}{Path.GetExtension(amend.ParentFile)}";
		return [
			Error(
				amend.FilePath,
				$"'{fileName}' is already published in the {tree.Product} tree, and this file differs from it in its products, in the entries and exclusions it names or the fields of those entries, or in whether it sets the intro. " +
					$"A published amend cannot change; add your changes as '{nextName}'. (Private references and the text of descriptions are not compared, because the changelog scrubber rewrites them.)"
			)
		];
	}

	private readonly record struct DownloadedBundle(Bundle? Bundle, string Problem);

	private async Task<DownloadedBundle> DownloadBundleAsync(Uri baseUri, string product, PublishedFile file, Cancel ctx)
	{
		var errors = new List<string>();
		var fetched = await fetcher!.FetchPublishedFileAsync(baseUri, product, file, errors.Add, ctx).ConfigureAwait(false);
		if (fetched is null)
			return new DownloadedBundle(null, string.Join(" ", errors));

		try
		{
			return new DownloadedBundle(ReleaseNotesSerialization.DeserializeBundle(fetched.Value.Content), string.Empty);
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			return new DownloadedBundle(null, $"it does not parse: {ex.Message}");
		}
	}

	/// <summary>The amends of the same PR that apply before this one: same parent, a lower number.</summary>
	private static List<(string FileName, Bundle Bundle)> SiblingAmends(AmendUnderCheck amend, int number, IReadOnlyList<PrAmend> others)
	{
		var siblings = new List<(string FileName, Bundle Bundle)>();
		foreach (var other in others)
		{
			var name = Path.GetFileName(other.Path);
			if (
				BundleAmendMerger.IsNotesAmendFile(name)
				|| BundleAmendMerger.GetAmendFileNumber(name) is not (> 0 and var otherNumber)
				|| otherNumber >= number
				|| !string.Equals(BundleAmendMerger.GetParentBundlePath(name), amend.ParentFile, StringComparison.OrdinalIgnoreCase)
			)
				continue;

			try
			{
				siblings.Add((name, ReleaseNotesSerialization.DeserializeBundle(other.Content)));
			}
			catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
			{
				// An amend that does not parse is reported on its own; it cannot take part here.
			}
		}

		return siblings;
	}

	private readonly record struct ExclusionScope(
		int Number,
		RegistryCheck Registry,
		IReadOnlyList<(string FileName, Bundle Bundle)> Siblings
	);

	private sealed record ExclusionCheck(IReadOnlyList<EntryFileFinding> Findings, bool Checked, int Removed, int Unmatched);

	/// <summary>
	/// Checks the exclusions against the bundle as it is when the amend applies, in every product tree that lists the parent: the parent,
	/// the published numbered amends before this one, and the lower-numbered amends of the same PR. Only those files are downloaded.
	/// An exclusion that names no entry in any tree (a typo or a stale checksum) removes nothing and warns; one that is a no-op in some
	/// trees warns for those trees. The removals are counted as distinct entries. When a tree cannot be read the exclusions stay
	/// unchecked, and the summary says so.
	/// </summary>
	private async Task<ExclusionCheck> CheckExclusionsAsync(AmendUnderCheck amend, ExclusionScope scope, Cancel ctx)
	{
		var perTree = new List<(string Product, List<List<BundledEntry>> MatchesPerExclusion)>();
		foreach (var tree in scope.Registry.Trees)
		{
			var effective = await EffectiveEntriesAsync(scope, tree, ctx).ConfigureAwait(false);
			if (effective is null)
				return new ExclusionCheck([], false, 0, 0);

			perTree.Add(
				(tree.Product, [
					.. amend.Amend.ExcludeEntries.Select(x => effective.Where(e => BundleAmendMerger.EntryMatchesExclusion(e, x)).ToList())
				])
			);
		}

		var findings = new List<EntryFileFinding>();
		var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var unmatched = 0;
		for (var i = 0; i < amend.Amend.ExcludeEntries.Count; i++)
		{
			var name = amend.Amend.ExcludeEntries[i].File?.Name;
			var matching = perTree.Where(t => t.MatchesPerExclusion[i].Count > 0).ToList();
			if (matching.Count == 0)
			{
				unmatched++;
				findings.Add(
					new EntryFileFinding(
						amend.FilePath,
						FindingSeverity.Warning,
						$"exclude-entries[{i}] ('{name}') matches no entry in {(perTree.Count > 1 ? "any product tree's bundle" : "the bundle")} at that point, by file name or checksum, so it removes nothing"
					)
				);
				continue;
			}

			foreach (var entry in matching.SelectMany(t => t.MatchesPerExclusion[i]))
				_ = removed.Add($"{entry.File?.Name}|{entry.File?.Checksum}");

			findings.AddRange(
				perTree.Where(t => t.MatchesPerExclusion[i].Count == 0).Select(
					t => new EntryFileFinding(
						amend.FilePath,
						FindingSeverity.Warning,
						$"exclude-entries[{i}] ('{name}') matches no entry in the {t.Product} tree's bundle at that point, so it removes nothing there"
					)
				)
			);
		}

		return new ExclusionCheck(findings, true, removed.Count, unmatched);
	}

	/// <summary>The entries of the bundle in one product tree when the amend applies; <c>null</c> when a file it needs cannot be read.</summary>
	private async Task<IReadOnlyList<BundledEntry>?> EffectiveEntriesAsync(ExclusionScope scope, Tree tree, Cancel ctx)
	{
		if (tree.Parent is null || scope.Registry.BaseUri is not { } baseUri)
			return null;

		var parent = await DownloadBundleAsync(baseUri, tree.Product, tree.Parent, ctx).ConfigureAwait(false);
		if (parent.Bundle is null)
			return null;

		var amends = new Dictionary<string, Bundle>(StringComparer.OrdinalIgnoreCase);
		var earlier = tree.Amends.Where(
			a => !BundleAmendMerger.IsNotesAmendFile(a.File) && BundleAmendMerger.GetAmendFileNumber(a.File) < scope.Number
		);
		foreach (var published in earlier)
		{
			var downloaded = await DownloadBundleAsync(baseUri, tree.Product, published, ctx).ConfigureAwait(false);
			if (downloaded.Bundle is null)
				return null;
			amends[published.File] = downloaded.Bundle;
		}

		// The same PR may add or change an amend that the registry lists: the PR's version is the one that will be published.
		foreach (var (name, bundle) in scope.Siblings)
			amends[name] = bundle;

		return BundleAmendMerger.MergeEntries(
			parent.Bundle.Entries,
			[.. amends.OrderBy(a => BundleAmendMerger.GetAmendFileNumber(a.Key)).Select(a => a.Value)]
		);
	}

	private static EntryFileFinding Error(string filePath, string message) => new(filePath, FindingSeverity.Error, message);
}
