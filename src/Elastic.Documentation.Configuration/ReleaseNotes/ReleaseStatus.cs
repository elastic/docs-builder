// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>A file the bundle registry lists: its name, and the registry's change hint used as the local cache key.</summary>
public sealed record PublishedFile(string File, string? ETag);

/// <summary>
/// The CDN bundle registry of a product lists the bundle or version that was asked about.
/// When the question was about a bundle file, <see cref="Amends"/> lists its amend sidecars from the same registry response,
/// so the release check and the sidecar listing can never disagree.
/// </summary>
public sealed record Published(string Product)
{
	/// <summary>The registry entry of the bundle itself, when the question was about a bundle file.</summary>
	public PublishedFile? Parent { get; init; }

	public IReadOnlyList<PublishedFile> Amends { get; init; } = [];
}

/// <summary>The registry was read and does not list it. A product without a registry (404) has no published bundles.</summary>
public sealed record NotPublished(string Product)
{
	/// <summary>
	/// Amend sidecars that the registry lists for a bundle file it does not list itself (orphaned amends). An upload still writes to
	/// this product, so an amend of the same name is there to be overwritten.
	/// </summary>
	public IReadOnlyList<PublishedFile> Amends { get; init; } = [];
}

/// <summary>The registry could not be read, so nothing is known about a release.</summary>
public sealed record RegistryUnavailable(string Product, string Reason)
{
	/// <summary>Whether trying again can help. It cannot when the product name is invalid or docs-builder is too old to read the service.</summary>
	public bool CanRetry { get; init; } = true;
}

/// <summary>
/// Whether a bundle file or a version has been released, judged by the product's published bundle registry
/// (<c>bundle/{product}/registry.json</c>). Amends only apply to a <see cref="Published"/> bundle.
/// </summary>
public readonly union ReleaseStatus(Published, NotPublished, RegistryUnavailable);

internal sealed record RegistryLoaded(ChangelogRegistry Registry);

internal sealed record RegistryMissing;

internal sealed record RegistryUnreadable(string Reason, bool CanRetry = true);

/// <summary>The outcome of reading a product's bundle registry, before it is turned into a <see cref="ReleaseStatus"/>.</summary>
internal readonly union RegistryRead(RegistryLoaded, RegistryMissing, RegistryUnreadable);
