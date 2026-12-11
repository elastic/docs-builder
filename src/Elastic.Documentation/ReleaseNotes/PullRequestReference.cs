// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text.RegularExpressions;

namespace Elastic.Documentation.ReleaseNotes;

/// <summary>
/// A pull request as a changelog entry refers to it: a URL, <c>owner/repo#n</c>, or a bare number next to a default repository.
/// <see cref="ComparisonKey"/> is the lower-case <c>owner/repo#n</c> form two references are compared by.
/// </summary>
public closed partial record PullRequestReference
{
	/// <summary>The string two references to the same pull request have in common. A reference that could not be read keeps its own text.</summary>
	public string ComparisonKey => this switch
	{
		ResolvedPullRequest r => $"{r.Owner}/{r.Repo}#{r.Number.ToString(CultureInfo.InvariantCulture)}".ToLowerInvariant(),
		UnrecognizedReference u => u.Text.ToLowerInvariant(),
	};

	/// <summary>Reads a reference the way the bundler compares them. A bare number needs both defaults, otherwise it stays unrecognized.</summary>
	public static PullRequestReference Parse(string reference, string? defaultOwner, string? defaultRepo)
	{
		var text = reference.Trim();

		if (
			text.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
			|| text.StartsWith("http://github.com/", StringComparison.OrdinalIgnoreCase)
		)
		{
			var fromUrl = ParseUrl(text);
			if (fromUrl is not null)
				return fromUrl;
		}

		var hashIndex = text.LastIndexOf('#');
		if (hashIndex > 0 && hashIndex < text.Length - 1)
		{
			var repoPart = text[..hashIndex].Trim();
			var numberPart = text[(hashIndex + 1)..].Trim();
			if (int.TryParse(numberPart, out var number))
			{
				var repoParts = repoPart.Split('/');
				if (repoParts.Length == 2)
				{
					var owner = repoParts[0].Trim();
					var repo = repoParts[1].Trim();
					if (!string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repo))
						return new ResolvedPullRequest(owner, repo, number);
				}
			}
		}

		if (int.TryParse(text, out var bare) && !string.IsNullOrWhiteSpace(defaultOwner) && !string.IsNullOrWhiteSpace(defaultRepo))
			return new ResolvedPullRequest(defaultOwner, defaultRepo, bare);

		return new UnrecognizedReference(text);
	}

	private static ResolvedPullRequest? ParseUrl(string url)
	{
		var match = GitHubPrUrlRegex().Match(url);
		if (match is { Success: true, Groups.Count: >= 4 })
		{
			var owner = match.Groups[1].Value.Trim();
			var repo = match.Groups[2].Value.Trim();
			var numberPart = match.Groups[3].Value.Trim();
			if (!string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repo) && int.TryParse(numberPart, out var number))
				return new ResolvedPullRequest(owner, repo, number);
		}

		try
		{
			var segments = new Uri(url).Segments;
			if (segments.Length >= 5 && segments[3].Equals("pull/", StringComparison.OrdinalIgnoreCase))
			{
				var owner = segments[1].TrimEnd('/').Trim();
				var repo = segments[2].TrimEnd('/').Trim();
				var numberPart = segments[4].TrimEnd('/').Trim();
				if (!string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repo) && int.TryParse(numberPart, out var number))
					return new ResolvedPullRequest(owner, repo, number);
			}
		}
		catch (UriFormatException)
		{
			// Not a URL after all; the caller tries the other forms.
		}

		return null;
	}

	[GeneratedRegex(@"github\.com/([^/]+)/([^/]+)/pull/(\d+)", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex GitHubPrUrlRegex();
}

/// <summary>A reference that names a repository and a pull request number.</summary>
public sealed record ResolvedPullRequest(string Owner, string Repo, int Number) : PullRequestReference;

/// <summary>Text that is not a pull request reference the bundler can read, kept as it was written.</summary>
public sealed record UnrecognizedReference(string Text) : PullRequestReference;
