// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Security.Cryptography;
using System.Text;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>
/// A stable identity for an amend file, used to tell whether an authored amend and a published copy of it are the same amend.
/// The changelog scrubber rewrites a published bundle: it drops private PR and issue references and scrubs the description, impact and
/// action of an entry and the intro of the bundle. So the fingerprint leaves those out. It covers everything else the amend does to its
/// parent: the products, the entries it adds (their source file name and checksum, and the fields the scrubber keeps, such as the
/// type and the title), the entries it excludes, and whether it sets the intro.
/// </summary>
public static class AmendFingerprint
{
	public static string Compute(Bundle amend)
	{
		var lines = new List<string>();
		lines.AddRange(amend.Products.Select(p => $"product|{p.ProductId}|{p.Target}|{p.Repo}|{p.Owner}").Order(StringComparer.Ordinal));
		lines.Add($"intro|{IntroState(amend.Description)}");
		lines.AddRange(amend.Entries.Select(e => $"add|{EntryKey(e)}").Order(StringComparer.Ordinal));
		lines.AddRange(amend.ExcludeEntries.Select(e => $"exclude|{EntryKey(e)}").Order(StringComparer.Ordinal));

		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
	}

	private static string IntroState(string? description) =>
		description is null ? "inherit" : description.Length == 0 ? "clear" : "replace";

	private static string EntryKey(BundledEntry entry) =>
		string.Join(
			'|',
			entry.File is { Name: { Length: > 0 } name } ? $"file:{name}|{entry.File.Checksum}" : "inline",
			$"type:{entry.Type}",
			$"title:{entry.Title}",
			$"subtype:{entry.Subtype}",
			$"feature:{entry.FeatureId}",
			$"highlight:{entry.Highlight == true}",
			$"areas:{Encode((entry.Areas ?? []).Select(area => area ?? string.Empty))}",
			$"products:{Encode((entry.Products ?? []).Where(product => product is not null).Select(ProductKey))}"
		);

	/// <summary>
	/// A list with boundaries that cannot be forged: each element is length-prefixed, so one area named <c>a,b</c> and two areas named
	/// <c>a</c> and <c>b</c> hash differently. The elements are sorted, because the order of a list does not change the entry.
	/// </summary>
	private static string Encode(IEnumerable<string> items) =>
		string.Concat(items.Order(StringComparer.Ordinal).Select(item => $"{item.Length}:{item};"));

	private static string ProductKey(ProductReference product) =>
		$"{product.ProductId}/{product.Lifecycle}/{string.Join('+', product.Versions.Order(StringComparer.Ordinal))}";
}
