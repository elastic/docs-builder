// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Links.CrossLinks;

/// <summary>
/// A resolver for a link index that is still being fetched. The docsets read their configuration while the fetch is
/// under way and only resolve links later, so the first call waits for the fetch when it has not finished yet.
/// </summary>
public sealed class DeferredCrossLinkResolver(
	Task<ICrossLinkResolver> inner,
	IUriEnvironmentResolver? uriResolver = null
) : ICrossLinkResolver
{
	private ICrossLinkResolver Resolver => inner.GetAwaiter().GetResult();

	public IUriEnvironmentResolver UriResolver => uriResolver ?? Resolver.UriResolver;

	public LinkResolution Resolve(Uri crossLinkUri) => Resolver.Resolve(crossLinkUri);

	public bool IsDeclaredCrossLinkScheme(string scheme) => Resolver.IsDeclaredCrossLinkScheme(scheme);

	public ApiPageStatus CheckApiPage(string sitePath) => Resolver.CheckApiPage(sitePath);

	public bool IsComplete => Resolver.IsComplete;
}
