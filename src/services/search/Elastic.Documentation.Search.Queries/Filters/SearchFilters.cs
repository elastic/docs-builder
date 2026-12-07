// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;

namespace Elastic.Documentation.Search.Queries;

/// <summary>
/// The filters of the docs-wide search and of the typeahead: which pages a query may return, whatever it scores. A filter adds no score,
/// so a change here changes what is returned and never the order.
/// </summary>
public static class SearchFilters
{
	/// <summary>Keeps one content type, such as <c>api</c>. The typeahead applies it after the query, as a post filter.</summary>
	public static Query ContentType(string type) => new TermQuery { Field = QueryFieldNames.ContentType, Value = type };

	/// <summary>
	/// The filters of a search: the visible documents, then the requested types and sections (any of them), then each requested product
	/// (all of them). The semantic branch is a sibling of the lexical one, so the document filter has to wrap both.
	/// </summary>
	public static List<Query> For(string[]? types, string[]? sections, string[]? products)
	{
		var filters = new List<Query> { SearchQueryBuilder.DocumentFilterFor(null) };

		if (types is { Length: > 0 })
			filters.Add(new TermsQuery(QueryFieldNames.ContentType, new TermsQueryField(types.Select(t => (FieldValue)t).ToArray())));

		if (sections is { Length: > 0 })
			filters.Add(new TermsQuery(QueryFieldNames.Section, new TermsQueryField(sections.Select(s => (FieldValue)s).ToArray())));

		// AND semantics — each requested product must match.
		if (products is { Length: > 0 })
		{
			foreach (var productId in products)
				filters.Add(new TermQuery { Field = QueryFieldNames.RelatedProductsId, Value = productId });
		}

		// TODO: applies_to nested filters for DeploymentFilter / VersionFilter.

		return filters;
	}

	/// <summary>The query, scored, inside the filters, which are not.</summary>
	public static Query Apply(Query query, List<Query> filters) => new BoolQuery { Must = [query], Filter = filters };

	/// <summary>
	/// The lexical query alone, or, for a question or a sentence, the lexical and semantic queries as alternatives whose scores add up.
	/// </summary>
	public static Query Summed(string searchQuery, SearchQueryConfiguration config, bool isSemantic)
	{
		var lexicalQuery = SearchQueryBuilder.BuildLexicalQuery(searchQuery, config);

		return isSemantic
			? new BoolQuery { Should = [lexicalQuery, SearchQueryBuilder.BuildSemanticQuery(searchQuery)], MinimumShouldMatch = 1 }
			: lexicalQuery;
	}
}
