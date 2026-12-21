// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Changelog.Bundling;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;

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
public class ChangelogAmendValidator(CdnChangelogFetcher? fetcher, ILogger? logger = null, IEnvironmentVariables? env = null)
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
			return Failed(filePath, AmendMessages.NotesSidecarInPr(fileName));

		var number = BundleAmendMerger.GetAmendFileNumber(fileName);
		var parentFile = BundleAmendMerger.GetParentBundlePath(fileName);
		if (number <= 0 || parentFile is null)
			return Failed(filePath, AmendMessages.BadAmendName(fileName));

		Bundle amend;
		try
		{
			amend = ReleaseNotesSerialization.DeserializeBundle(content);
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			logger?.LogInformation(ex, "Could not parse the amend {FilePath}", filePath);
			return Failed(filePath, AmendMessages.UnreadableYaml(fileName));
		}

		var findings = ValidateShape(filePath, amend);
		var summary = new AmendSummary
		{
			File = filePath,
			Parent = parentFile,
			Version = AmendMessages.VersionOf(amend.Products, parentFile),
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
			findings.Add(Error(filePath, AmendMessages.AmendWithoutProducts()));
			return findings;
		}

		if (amend.Entries.Count == 0 && amend.ExcludeEntries.Count == 0 && amend.Description is null)
			findings.Add(new EntryFileFinding(filePath, FindingSeverity.Warning, AmendMessages.AmendDoesNothing()));

		var products = amend.Products.Select(p => p.ProductId).ToHashSet(StringComparer.OrdinalIgnoreCase);
		for (var i = 0; i < amend.Entries.Count; i++)
			findings.AddRange(ValidateAddedEntry(filePath, i, amend.Entries[i], products));

		for (var i = 0; i < amend.ExcludeEntries.Count; i++)
		{
			if (string.IsNullOrWhiteSpace(amend.ExcludeEntries[i].File?.Name))
				findings.Add(Error(filePath, AmendMessages.MissingExclusionName(i)));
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
			yield return Error(
				filePath,
				AmendMessages.MissingEntryField(AmendMessages.EntrySubject(index, null), "title", "a title: line")
			);
		if (entry.Type is null)
			yield return Error(
				filePath,
				AmendMessages.MissingEntryField(AmendMessages.EntrySubject(index, entry.Title), "type", "a type: line")
			);

		var entryProducts = entry.Products ?? [];
		if (entryProducts.Count == 0)
			yield return Error(
				filePath,
				AmendMessages.MissingEntryField(AmendMessages.EntrySubject(index, entry.Title), "products", "a products: list")
			);
		else if (!entryProducts.Any(p => amendProducts.Contains(p.ProductId)))
			yield return Error(
				filePath,
				AmendMessages.EntryForAnotherProduct(
					AmendMessages.EntrySubject(index, entry.Title),
					entryProducts.Select(p => p.ProductId),
					amendProducts.OrderBy(p => p, StringComparer.Ordinal)
				)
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
		var baseUri = ChangelogCdn.ResolveBaseUri(env ?? SystemEnvironmentVariables.Instance);
		if (baseUri is null)
			return new RegistryCheck([Error(amend.FilePath, AmendMessages.BadCdnSetting())], [], null);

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
			return new RegistryCheck([NotReleased(amend, unavailable)], trees, baseUri);

		if (unavailable.Count > 0)
			return new RegistryCheck(
				[Error(amend.FilePath, AmendMessages.ExistingAmendsUnknown(VersionOf(amend), unavailable))],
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
					AmendMessages.NotReleasedForProducts(amend.Amend.Products, amend.ParentFile, withoutParent)
				)
			);

		foreach (var tree in trees)
			findings.AddRange(await CheckPublishedAmendUnchangedAsync(amend, baseUri, tree, trees, ctx).ConfigureAwait(false));

		return new RegistryCheck(findings, trees, baseUri);
	}

	private static EntryFileFinding NotReleased(AmendUnderCheck amend, IReadOnlyList<RegistryUnavailable> unavailable) =>
		unavailable.Count > 0
			? Error(amend.FilePath, AmendMessages.ReleaseUnknown(VersionOf(amend), unavailable))
			: Error(amend.FilePath, AmendMessages.NotReleased(VersionOf(amend), amend.ParentFile));

	private static string VersionOf(AmendUnderCheck amend) => AmendMessages.VersionOf(amend.Amend.Products, amend.ParentFile);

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
		{
			logger?.LogWarning(
				"Could not read the published amend {File} for product {Product}: {Problem}",
				fileName,
				tree.Product,
				published.Problem
			);
			return [
				Error(
					amend.FilePath,
					AmendMessages.ExistingAmendsUnknown(VersionOf(amend), [Unreadable(tree.Product, fileName, published.Unreadable)])
				)
			];
		}

		if (AmendFingerprint.Compute(published.Bundle) == AmendFingerprint.Compute(amend.Amend))
			return [];

		var next = allTrees.SelectMany(t => t.Amends).Select(a => BundleAmendMerger.GetAmendFileNumber(a.File)).DefaultIfEmpty(0).Max() + 1;
		var nextName = $"{Path.GetFileNameWithoutExtension(amend.ParentFile)}.amend-{next}{Path.GetExtension(amend.ParentFile)}";
		logger?.LogInformation(
			"{File} differs from the published copy in the {Product} tree (products, entries, exclusions, entry fields or intro)",
			fileName,
			tree.Product
		);
		return [Error(amend.FilePath, AmendMessages.PublishedAmendEdited(fileName, nextName))];
	}

	private readonly record struct DownloadedBundle(Bundle? Bundle, string Problem, bool Unreadable = false);

	/// <summary>A published amend that could not be used: the service did not answer (a retry can help), or it answered with a file that does not parse (it cannot).</summary>
	private static RegistryUnavailable Unreadable(string product, string file, bool parseFailure) =>
		parseFailure
			? new RegistryUnavailable(product, $"the published '{file}' isn't valid YAML; tell the docs team") { CanRetry = false }
			: new RegistryUnavailable(product, "the release notes service didn't respond");

	private async Task<DownloadedBundle> DownloadBundleAsync(Uri baseUri, string product, PublishedFile file, Cancel ctx)
	{
		var fetch = await fetcher!.FetchPublishedFileAsync(baseUri, product, file, ctx).ConfigureAwait(false);
		switch (fetch)
		{
			case NotFound notFound:
				return new DownloadedBundle(null, notFound.Description);
			case Failed failed:
				return new DownloadedBundle(null, failed.Reason);
		}

		if (fetch is not Fetched<CdnChangelogEntry> { Value: var fetched })
			throw new InvalidOperationException("FetchResult has no value");

		try
		{
			return new DownloadedBundle(ReleaseNotesSerialization.DeserializeBundle(fetched.Content), string.Empty);
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			return new DownloadedBundle(null, $"it does not parse: {ex.Message}", Unreadable: true);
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
						AmendMessages.ExclusionMatchesNothing(name ?? string.Empty, VersionOf(amend))
					)
				);
				continue;
			}

			foreach (var entry in matching.SelectMany(t => t.MatchesPerExclusion[i]))
				_ = removed.Add($"{entry.File?.Name}|{entry.File?.Checksum}");

			// Exclusions of one file can name its different versions, one for each product tree that holds one. A tree is a no-op for the
			// file only when none of them matches there, and that is said once, with the first exclusion of the file that matched.
			var sameFile = Enumerable
				.Range(0, amend.Amend.ExcludeEntries.Count)
				.Where(
					j => string.Equals(
						BundleAmendMerger.NormalizeFileName(amend.Amend.ExcludeEntries[j].File?.Name),
						BundleAmendMerger.NormalizeFileName(name),
						StringComparison.OrdinalIgnoreCase
					)
				)
				.ToList();
			if (i != sameFile.First(j => perTree.Any(t => t.MatchesPerExclusion[j].Count > 0)))
				continue;

			findings.AddRange(
				perTree.Where(t => sameFile.All(j => t.MatchesPerExclusion[j].Count == 0)).Select(
					t => new EntryFileFinding(
						amend.FilePath,
						FindingSeverity.Warning,
						AmendMessages.ExclusionMatchesNothingFor(name ?? string.Empty, VersionOf(amend), t.Product)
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

		// The same PR may add or change an amend that the registry lists: the PR's version is the one that will be published. An amend is
		// uploaded only to the products it declares, so it applies to this tree only when it names this tree's product.
		foreach (var (name, bundle) in scope.Siblings.Where(sibling => TargetsProduct(sibling.Bundle, tree.Product)))
			amends[name] = bundle;

		return BundleAmendMerger.MergeEntries(
			parent.Bundle.Entries,
			[.. amends.OrderBy(a => BundleAmendMerger.GetAmendFileNumber(a.Key)).Select(a => a.Value)]
		);
	}

	private static bool TargetsProduct(Bundle amend, string product) =>
		// Upload builds the destination from the product id as written, so 'Kibana' is not uploaded to the kibana tree.
		amend.Products.Any(p => string.Equals(p.ProductId, product, StringComparison.Ordinal));

	private static EntryFileFinding Error(string filePath, string message) => new(filePath, FindingSeverity.Error, message);
}
