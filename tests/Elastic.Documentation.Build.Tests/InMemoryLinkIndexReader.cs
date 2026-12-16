// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;

namespace Elastic.Documentation.Build.Tests;

/// <summary>A link index that serves the registry and the manifests of the cross links it is given, so a build needs no network.</summary>
public sealed class InMemoryLinkIndexReader(FetchedCrossLinks crossLinks) : ILinkIndexReader
{
	private readonly Dictionary<string, LinkManifest> _manifestsByPath = crossLinks.LinkIndexEntries.ToDictionary(
		e => e.Value.Path,
		e => crossLinks.LinkReferences[e.Key],
		StringComparer.Ordinal
	);

	public string RegistryUrl => "https://link-index.example.test/link-index.json";

	public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default) =>
		Task.FromResult(new LinkRegistry
		{
			Repositories = crossLinks.LinkIndexEntries.ToDictionary(
				e => e.Key,
				e => new Dictionary<string, LinkRegistryEntry> { [e.Value.Branch] = e.Value }
			)
		});

	public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) =>
		_manifestsByPath.TryGetValue(key, out var manifest)
			? Task.FromResult(manifest)
			: throw new InvalidOperationException($"The in-memory link index has no links.json at '{key}'.");
}
