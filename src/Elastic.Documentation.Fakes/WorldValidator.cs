// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Fakes;

/// <summary>Checks that everything a world refers to exists, so a world that builds is one that resolves.</summary>
internal sealed class WorldValidator(FakeSiteContent content, IReadOnlyList<ProductSpec> specs)
{
	public void Validate()
	{
		foreach (var spec in specs)
		{
			var files = content.FilesOf(spec.Id);
			foreach (var hidden in spec.Hidden)
				Require(
					files.ContainsKey(hidden) && !hidden.Contains('/'),
					$"{spec.Id}: the hidden page '{hidden}' is not a page of the top level."
				);
			foreach (var (from, to) in spec.Redirects)
			{
				Require(!files.ContainsKey(from), $"{spec.Id}: the redirect source '{from}' is a page that exists.");
				Require(files.ContainsKey(to), $"{spec.Id}: the redirect '{from}' points at '{to}', which does not exist.");
			}
			foreach (var path in files.Keys.Where(p => p.Count(c => c == '/') > 1))
				throw new InvalidOperationException($"{spec.Id}: the page '{path}' is more than one folder deep.");
			foreach (var (product, page, anchor) in spec.Links)
				RequireHeading(spec.Id, product, page, anchor);
		}
	}

	/// <summary>The generated cross links too: a page the caller replaced can lose the heading a link points at.</summary>
	public void ValidateCrossLinks(IEnumerable<FakeCrossLink> crossLinks)
	{
		foreach (var link in crossLinks)
			RequireHeading(link.FromRepository, link.ToRepository, link.ToPage, link.Anchor);
	}

	private void RequireHeading(string from, string product, string page, string anchor)
	{
		var files = content.FilesOf(product);
		Require(files.TryGetValue(page, out var markdown), $"{from}: links to '{product}://{page}', which does not exist.");
		Require(
			FakeSiteContent.AnchorsOf(markdown!).Contains(anchor),
			$"{from}: links to the heading '{anchor}' of '{product}://{page}', which has no such heading."
		);
	}

	private static void Require(bool condition, string message)
	{
		if (!condition)
			throw new InvalidOperationException(message);
	}
}
