// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// Checks a bundle file that a PR adds or changes. A published bundle never changes: the upload that follows a merge would replace it,
/// so a PR that touches one is an error and says to amend it. A bundle that is not published yet, such as a release PR's, passes.
/// Without a fetcher the registry is not read and nothing is checked.
/// </summary>
public class PublishedBundleGuard(CdnChangelogFetcher? fetcher, ILogger? logger = null, IEnvironmentVariables? env = null)
{
	public async Task<IReadOnlyList<EntryFileFinding>> ValidateAsync(string filePath, string content, Cancel ctx)
	{
		if (fetcher is null)
			return [];

		var products = ProductsOf(filePath, content);
		if (products.Count == 0)
			return [];

		var baseUri = ChangelogCdn.ResolveBaseUri(env ?? SystemEnvironmentVariables.Instance);
		if (baseUri is null)
			return [];

		var fileName = Path.GetFileName(filePath);
		var findings = new List<EntryFileFinding>();
		foreach (var product in products)
		{
			switch (await fetcher.GetBundleStatusAsync(baseUri, product, fileName, ctx).ConfigureAwait(false))
			{
				case Published:
					return [new EntryFileFinding(filePath, FindingSeverity.Error, Message(fileName, product))];
				case RegistryUnavailable unavailable:
					findings.Add(
						new EntryFileFinding(filePath, FindingSeverity.Error, UnknownMessage(fileName, product, unavailable.Reason))
					);
					break;
			}
		}

		return findings;
	}

	internal static string Message(string fileName, string product) =>
		$"'{fileName}' is a published bundle of {product}, and a published bundle never changes. "
			+ "To change a release that shipped, run `docs-builder release amend` and commit the amend file it writes instead of editing the bundle.";

	private static string UnknownMessage(string fileName, string product, string reason) =>
		$"Couldn't check whether '{fileName}' is a published bundle of {product} because {reason}. Try again in a few minutes.";

	private IReadOnlyList<string> ProductsOf(string filePath, string content)
	{
		try
		{
			var bundle = ReleaseNotesSerialization.DeserializeBundle(content);
			return [
				.. bundle.Products.Select(p => p.ProductId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
			];
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
		{
			logger?.LogInformation(ex, "{FilePath} in a bundle directory is not a bundle; not checking it", filePath);
			return [];
		}
	}
}
