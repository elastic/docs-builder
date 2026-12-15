// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Documentation.Search.Contract;

namespace Elastic.Documentation.Search.Queries;

/// <summary>The filters and the lookup of the API reference: which pages are operations, and the query that finds one by what was typed.</summary>
public static class ApiFilters
{
	/// <summary>The content type of the API reference pages.</summary>
	public const string ContentType = "api";

	/// <summary>Pages of the API reference.</summary>
	public static readonly Query ApiDocuments = new TermQuery { Field = QueryFieldNames.ContentType, Value = ContentType };

	/// <summary>The landing page of an API.</summary>
	public static readonly Query LandingPages = new TermQuery { Field = QueryFieldNames.ApiLanding, Value = true };

	/// <summary>Pages of the API reference that are neither an operation nor a landing page.</summary>
	public static readonly Query OtherPages = new TermQuery { Field = QueryFieldNames.ApiPage, Value = true };

	/// <summary>Operations marked deprecated.</summary>
	public static readonly Query DeprecatedOperations = new TermQuery { Field = QueryFieldNames.ApiDeprecated, Value = true };

	/// <summary>
	/// Operation pages, never landing pages, of API <paramref name="apiKey"/> when it is set. Without a version the default tree applies,
	/// because only its documents are not hidden.
	/// </summary>
	public static Query OperationFilter(string? apiKey, string? version)
	{
		var page = apiKey is not null && version is not null ? new ApiPageContext(apiKey, version) : null;
		List<Query> filters = [SearchQueryBuilder.DocumentFilterFor(page), ApiDocuments];
		if (apiKey is not null)
			filters.Add(new TermQuery { Field = QueryFieldNames.ApiKey, Value = apiKey });
		return new BoolQuery { Filter = filters, MustNot = [LandingPages, OtherPages] };
	}

	/// <summary>The operations that match what was typed, in the filter's scope, deprecated ones only when asked for.</summary>
	public static Query SearchOperations(string query, Query operationFilter, bool includeDeprecated) =>
		new BoolQuery
		{
			Must = [ApiLookupQueryBuilder.Build(query)],
			Filter = [operationFilter],
			MustNot = includeDeprecated ? [] : [DeprecatedOperations]
		};
}
