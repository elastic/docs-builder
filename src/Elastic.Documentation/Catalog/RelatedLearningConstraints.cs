// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Nullean.Entities;

namespace Elastic.Documentation.Catalog;

/// <summary>Every rule a <see cref="RelatedLearningCatalog"/> must satisfy, in the order they are reported.</summary>
/// <remarks>The loader's map step throws the same texts first, so a catalog read from <c>related-learning.yml</c> never reports them twice; the rules guard a catalog built by hand.</remarks>
[Constraints<RelatedLearningCatalog>]
public static partial class RelatedLearningConstraints
{
	public static readonly ConstraintSet<RelatedLearningCatalog> Rules = Constraints<RelatedLearningCatalog>
		.Define
		.Add(
			Constraints<RelatedLearningCatalog>.Each(
				LinksOf,
				l => !string.IsNullOrWhiteSpace(l.Title),
				l => $"related-learning.yml link '{l.Id}' is missing required 'title'."
			).Describe("Every related-learning link has a title."),
			"link-has-title"
		)
		.Add(
			Constraints<RelatedLearningCatalog>.Each(
				LinksOf,
				l => string.IsNullOrWhiteSpace(l.Title) || !string.IsNullOrWhiteSpace(l.Url),
				l => $"related-learning.yml link '{l.Id}' is missing required 'url'."
			).Describe("Every related-learning link has a url."),
			"link-has-url"
		)
		.Add(
			Constraints<RelatedLearningCatalog>.Each(
				LinksOf,
				l => string.IsNullOrWhiteSpace(l.Title) || string.IsNullOrWhiteSpace(l.Url) || IsAbsoluteHttpUrl(l.Url),
				l => $"related-learning.yml link '{l.Id}' has invalid url '{l.Url}'. Every url must be an absolute http or https URL."
			).Describe("Every related-learning url is an absolute http or https URL."),
			"link-url-absolute-http"
		);

	// A catalog built by hand may hold a null where the types forbid one; a loaded catalog never does, so this changes no finding.
	private static IEnumerable<RelatedLearningLink> LinksOf(RelatedLearningCatalog catalog) =>
		catalog.Links?.Values.Where(l => l is not null) ?? [];

	private static bool IsAbsoluteHttpUrl(string url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}
