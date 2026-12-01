// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;

namespace Elastic.Documentation.Api.Adapters.PageFeedback;

/// <summary>
/// Remembers the pages found in the index. Only a found page is stored: a page can be published a minute after a lookup
/// missed it, and the paths of rejected requests are unbounded, so a miss or a failed lookup is never kept.
/// </summary>
internal sealed class PublishedPageCache(TimeSpan timeToLive, TimeProvider timeProvider)
{
	private readonly ConcurrentDictionary<string, DateTimeOffset> _expiry = new(StringComparer.Ordinal);

	public bool IsKnownPublished(string path) => _expiry.TryGetValue(path, out var expiresAt) && expiresAt > timeProvider.GetUtcNow();

	public void MarkPublished(string path) => _expiry[path] = timeProvider.GetUtcNow() + timeToLive;
}
