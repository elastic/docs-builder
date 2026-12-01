// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Api.PageFeedback;

public interface IPublishedPages
{
	Task<PageLookup> LookupAsync(string pageUrl, Cancel ctx);
}

/// <summary>Whether a page path is a published documentation page. A failed lookup is not a missing page.</summary>
public readonly union PageLookup(PagePublished, PageNotPublished, PageLookupFailed);

public sealed record PagePublished;

public sealed record PageNotPublished;

public sealed record PageLookupFailed;
