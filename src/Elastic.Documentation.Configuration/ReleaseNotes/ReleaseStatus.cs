// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Configuration.ReleaseNotes;

/// <summary>The CDN bundle registry of a product lists the bundle or version that was asked about.</summary>
public sealed record Published(string Product);

/// <summary>The registry was read and does not list it. A product without a registry (404) has no published bundles.</summary>
public sealed record NotPublished(string Product);

/// <summary>The registry could not be read, so nothing is known about a release.</summary>
public sealed record RegistryUnavailable(string Product, string Reason);

/// <summary>
/// Whether a bundle file or a version has been released, judged by the product's published bundle registry
/// (<c>bundle/{product}/registry.json</c>). Amends only apply to a <see cref="Published"/> bundle.
/// </summary>
public readonly union ReleaseStatus(Published, NotPublished, RegistryUnavailable);

internal sealed record RegistryLoaded(ChangelogRegistry Registry);

internal sealed record RegistryMissing;

internal sealed record RegistryUnreadable(string Reason);

/// <summary>The outcome of reading a product's bundle registry, before it is turned into a <see cref="ReleaseStatus"/>.</summary>
internal readonly union RegistryRead(RegistryLoaded, RegistryMissing, RegistryUnreadable);
