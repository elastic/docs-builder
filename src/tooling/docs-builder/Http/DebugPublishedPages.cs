// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

#if DEBUG
using Elastic.Documentation.Api.PageFeedback;

namespace Documentation.Builder.Http;

// A local build is in no index, so every page counts as published.
internal sealed class DebugPublishedPages : IPublishedPages
{
	public Task<PageLookup> LookupAsync(string pageUrl, Cancel ctx) =>
		Task.FromResult<PageLookup>(new PagePublished());
}
#endif
