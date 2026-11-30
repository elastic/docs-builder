// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Evaluation;

/// <summary>An amend file's findings, and its summary when the file could be read.</summary>
public sealed record AmendValidationResult(IReadOnlyList<EntryFileFinding> Findings, AmendSummary? Summary);

/// <summary>
/// Checks a numbered amend file (<c>{parent}.amend-{N}.yaml</c>) that a PR adds or changes: the shape of the file,
/// and, when a <see cref="CdnChangelogFetcher"/> is given, that the parent bundle is published and that a published
/// amend is not rewritten. Without a fetcher the registry checks are skipped.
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
			IntroReplaced = amend.Description is not null
		};

		if (findings.Any(f => f.Severity == FindingSeverity.Error) || fetcher is null)
			return new AmendValidationResult(findings, summary);

		findings.AddRange(await ValidateAgainstRegistryAsync(filePath, content, amend, parentFile, ctx));
		return new AmendValidationResult(findings, summary);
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

	private async Task<IReadOnlyList<EntryFileFinding>> ValidateAgainstRegistryAsync(
		string filePath,
		string content,
		Bundle amend,
		string parentFile,
		Cancel ctx
	)
	{
		var baseUri = ChangelogCdn.ResolveBaseUri();
		if (baseUri is null)
			return [
				Error(
					filePath,
					$"No valid changelog CDN base URL is configured. Set the {ChangelogCdn.BaseUrlEnvironmentVariable} environment variable to an absolute http(s) URL."
				)
			];

		var products = amend.Products.Select(p => p.ProductId).Distinct().ToList();
		var unavailable = new List<RegistryUnavailable>();
		foreach (var product in products)
		{
			switch (await fetcher!.GetBundleStatusAsync(baseUri, product, parentFile, ctx).ConfigureAwait(false))
			{
				case Published:
					return await ValidatePublishedAmendUnchangedAsync(
						filePath,
						content,
						new PublishedParent(baseUri, product, parentFile),
						ctx
					).ConfigureAwait(false);
				case RegistryUnavailable registryUnavailable:
					unavailable.Add(registryUnavailable);
					break;
				case NotPublished:
					break;
			}
		}

		if (unavailable.Count > 0)
			return [
				Error(filePath, $"cannot confirm that '{parentFile}' was released: {string.Join(" ", unavailable.Select(u => u.Reason))}")
			];

		return [
			Error(
				filePath,
				$"'{parentFile}' has not been released: it is not in the published bundle registry for {string.Join(", ", products)}. " +
					"Only a released bundle can be amended. To change an unreleased version, add or edit its changelog files."
			)
		];
	}

	private readonly record struct PublishedParent(Uri BaseUri, string Product, string FileName);

	/// <summary>A published amend is immutable: the same content is a re-upload, different content needs the next number.</summary>
	private async Task<IReadOnlyList<EntryFileFinding>> ValidatePublishedAmendUnchangedAsync(
		string filePath,
		string content,
		PublishedParent parent,
		Cancel ctx
	)
	{
		var fetchErrors = new List<string>();
		var published = await fetcher!.FetchNamedBundleAsync(
			parent.BaseUri,
			parent.Product,
			parent.FileName,
			fetchErrors.Add,
			ctx
		).ConfigureAwait(false);
		if (published is null)
			return [Error(filePath, $"cannot read the published amends of '{parent.FileName}': {string.Join(" ", fetchErrors)}")];

		var fileName = Path.GetFileName(filePath);
		var sameName = published
			.Value
			.AmendSidecars
			.Where(a => string.Equals(a.FileName, fileName, StringComparison.OrdinalIgnoreCase))
			.Select(a => a.Content)
			.ToList();
		if (sameName.Count == 0 || Checksum(sameName[0]) == Checksum(content))
			return [];

		var next = published.Value.AmendSidecars.Select(a => BundleAmendMerger.GetAmendFileNumber(a.FileName)).DefaultIfEmpty(0).Max() + 1;
		var nextName = $"{Path.GetFileNameWithoutExtension(parent.FileName)}.amend-{next}{Path.GetExtension(parent.FileName)}";
		return [
			Error(
				filePath,
				$"'{fileName}' is already published with different content. A published amend cannot change; add your changes as '{nextName}'."
			)
		];
	}

	private static string Checksum(string content) => ChangelogBundlingService.ComputeSha1(content.ReplaceLineEndings("\n").TrimEnd());

	private static EntryFileFinding Error(string filePath, string message) => new(filePath, FindingSeverity.Error, message);
}
