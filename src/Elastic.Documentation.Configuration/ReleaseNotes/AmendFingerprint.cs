// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Security.Cryptography;
using System.Text;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>
/// A stable identity for an amend file, used to tell whether an authored amend and a published copy of it are the same amend.
/// The changelog scrubber rewrites a published bundle: it drops private PR and issue references and scrubs text fields, including the
/// intro. So the fingerprint leaves those out. It covers what the amend does to its parent: the products, the entries it adds and the
/// entries it excludes (by source file name and checksum, which the scrubber keeps), and whether it sets the intro.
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
		entry.File is { Name: { Length: > 0 } name }
			? $"file:{name}|{entry.File.Checksum}"
			: $"inline:{entry.Type}|{string.Join(',', (entry.Products ?? []).Select(p => p.ProductId).Order(StringComparer.Ordinal))}";
}
