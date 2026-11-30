// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Clients.Elasticsearch;
using Elastic.Documentation.Api.PageFeedback;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.Search.Contract;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Api.Adapters.PageFeedback;

internal sealed class ElasticsearchPublishedPages(
	ElasticsearchClientAccessor clientAccessor,
	ILogger<ElasticsearchPublishedPages> logger
) : IPublishedPages
{
	// The docs landing page shows the feedback widget, but the indexer skips it (like /docs/404, which has no widget).
	private const string LandingPage = "/docs";

	private readonly PublishedPageCache _cache = new(TimeSpan.FromHours(1), TimeProvider.System);

	public async Task<PageLookup> LookupAsync(string pageUrl, Cancel ctx)
	{
		var path = NormalizePath(pageUrl);
		if (path == LandingPage || _cache.IsKnownPublished(path))
			return new PagePublished();

		try
		{
			// Count returns a number, never a document: DocumentationDocument has required members a trimmed _source would not carry.
			var response = await clientAccessor.Client.CountAsync<DocumentationDocument>(
				c => c.Indices(clientAccessor.SearchIndex).Query(q => q.Term(t => t.Field(f => f.Path).Value(path))),
				ctx
			);

			if (!response.IsValidResponse)
			{
				logger.LogWarning("Could not look up page {PageUrl}: {Reason}", path, response.ElasticsearchServerError?.Error?.Reason);
				return new PageLookupFailed();
			}

			if (response.Count == 0)
				return new PageNotPublished();

			_cache.MarkPublished(path);
			return new PagePublished();
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogWarning(ex, "Could not look up page {PageUrl}", path);
			return new PageLookupFailed();
		}
	}

	// The index stores paths without a trailing slash. A query string or fragment is not part of the page.
	internal static string NormalizePath(string pageUrl)
	{
		var end = pageUrl.IndexOfAny(['?', '#']);
		var path = end < 0 ? pageUrl : pageUrl[..end];
		return path.Length > 1 ? path.TrimEnd('/') : path;
	}
}
