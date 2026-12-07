// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;

#pragma warning disable IDE0130 // 'Query' subfolder would shadow the ES client's Query type
namespace Elastic.Documentation.Search;

/// <summary>
/// The docs-wide full search as a retriever: a lexical child, two semantic children and three title children (prefix, exact, within one typo) fused by min-max normalised linear
/// combination, weighted by <see cref="DocsSearchWeights"/>. A retriever cannot be sorted, so only a relevance-ordered search uses it.
/// </summary>
public static class HybridSearchQueryBuilder
{
	/// <summary>
	/// The <paramref name="filters"/> apply to every child, so a hidden or filtered-out document cannot come in through a semantic one.
	/// <paramref name="resultWindow"/> is the last result the requested page reaches. <see cref="DocsSearchWeights.RankWindowFor"/> turns it into the window.
	/// </summary>
	public static Retriever Build(string searchQuery, ICollection<Query> filters, SearchQueryConfiguration config, int resultWindow)
	{
		var window = DocsSearchWeights.RankWindowFor(resultWindow);
		List<InnerRetriever> children =
		[
			Child(BuildDiminishedLexicalChild(searchQuery, config.DiminishTerms, config.Weights), config.Weights.Lexical),
			Child(new SemanticQuery(QueryFieldNames.TitleSemanticText, searchQuery), config.Weights.TitleSemantic),
			Child(new SemanticQuery(QueryFieldNames.SummarySemanticText, searchQuery), config.Weights.SummarySemantic),
			Child(SearchQueryBuilder.BuildTitlePrefixQuery(searchQuery), config.Weights.TitlePrefix)
		];
		if (SearchQueryBuilder.GenerateTitleKeywordQuery(searchQuery, config.SynonymBiDirectional) is { } exactTitle)
			children.Add(Child(exactTitle, config.Weights.ExactTitle));
		if (SearchQueryBuilder.HasWordLongEnoughForATypo(searchQuery))
			children.Add(Child(SearchQueryBuilder.BuildTitleTypoQuery(searchQuery), config.Weights.TitleTypo));

		Retriever fused = new LinearRetriever
		{
			Normalizer = ScoreNormalizer.Minmax,
			RankWindowSize = window,
			Filter = filters,
			Retrievers = children
		};

		return config.RulesetName is null
			? fused
			: new RuleRetriever
			{
				Retriever = fused,
				RulesetIds = [config.RulesetName],
				MatchCriteria = new RuleQueryMatchCriteria { QueryString = searchQuery },
				RankWindowSize = window
			};
	}

	/// <summary>
	/// The lexical child with the configured diminish terms demoting the pages that match them, as the summed query does. The demotion
	/// only reaches this child's score: a page a semantic child ranks high keeps that part of its fused score.
	/// </summary>
	private static Query BuildDiminishedLexicalChild(
		string searchQuery,
		IReadOnlyCollection<string> diminishTerms,
		SearchWeights weights
	) =>
		SearchQueryBuilder.ApplyDiminishBoost(BuildLexicalChild(searchQuery, weights), SearchQueryBuilder.BuildDiminishQuery(diminishTerms));

	/// <summary>
	/// The best of the title, headings, AI and body fields, each weighted, plus the endpoint match, an exact-term filter on the whole query that matches only a typed route.
	/// </summary>
	internal static Query BuildLexicalChild(string searchQuery, SearchWeights? weights = null)
	{
		var fields = new MultiMatchQuery
		{
			Query = searchQuery,
			Type = TextQueryType.BestFields,
			TieBreaker = (weights ?? SearchWeights.Default).TieBreaker,
			MinimumShouldMatch = DocsSearchWeights.MinimumShouldMatch,
			Analyzer = "synonyms_analyzer",
			Fields = (weights ?? SearchWeights.Default).LexicalFields
		};

		return SearchQueryBuilder.BuildApiEndpointQuery(searchQuery) is { } endpoint
			? new BoolQuery { Should = [fields, endpoint], MinimumShouldMatch = 1 }
			: fields;
	}

	private static InnerRetriever Child(Query query, float weight) =>
		new() { Weight = weight, Retriever = new StandardRetriever { Query = query } };
}
