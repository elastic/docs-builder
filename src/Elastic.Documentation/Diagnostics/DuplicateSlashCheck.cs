// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Diagnostics;

/// <summary>Finds links to the elastic.co docs site whose path contains an empty segment, such as <c>/docs/api/kibana//operation/x</c>.</summary>
public static class DuplicateSlashCheck
{
	/// <summary>
	/// Returns an error message when the path of <paramref name="url"/> contains <c>//</c> and the link targets www.elastic.co,
	/// and <c>null</c> for any other link. The query and the fragment are not checked, because they can carry a full URL.
	/// A base URL that ends in a slash, such as a substitution, followed by a path that starts with a slash is the usual cause.
	/// </summary>
	public static string? GetError(string? url)
	{
		if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
			return null;
		if (uri.Scheme is not ("http" or "https"))
			return null;
		if (!IsDocsSite(uri.Host) || !uri.AbsolutePath.Contains("//", StringComparison.Ordinal))
			return null;

		return $"Link '{url.Trim()}' has a double slash in its path. The page behind it is not found or the site redirects it. "
			+ "Remove the extra slash. A substitution for a base URL already ends in a slash, so do not add another one after it.";
	}

	// Other hosts under elastic.co, such as the discussion forum, can serve a path with a double slash.
	private static bool IsDocsSite(string host) =>
		host.Equals("www.elastic.co", StringComparison.OrdinalIgnoreCase) || host.Equals("elastic.co", StringComparison.OrdinalIgnoreCase);
}
