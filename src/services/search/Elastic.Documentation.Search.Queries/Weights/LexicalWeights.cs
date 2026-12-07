// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Search.Queries;

/// <summary>
/// The boosts of the lexical and semantic queries of the docs-wide search and of the typeahead, which <see cref="SearchQueryBuilder"/>
/// builds. They were literals in the builder; each has the value it always had. The weights of the fused search are
/// <see cref="DocsSearchWeights"/>, and those of the API lookup are <see cref="ApiLookupWeights"/>.
/// </summary>
public static class LexicalWeights
{
	/// <summary>An endpoint written in the query (<c>GET /_search</c>) matches the API pages of that endpoint. A little lower than the API lookup weighs it.</summary>
	public const float Endpoint = 5.0f;

	/// <summary>A page near the top of the navigation scores higher: its <c>navigation.depth</c> rank feature.</summary>
	public const float NavigationDepth = 0.8f;

	/// <summary>A page that is a table of contents scores higher: its <c>navigation.table_of_contents</c> rank feature.</summary>
	public const float NavigationTableOfContents = 0.8f;

	/// <summary>A page of the <c>reference</c> section scores a little higher.</summary>
	public const float SectionReference = 0.15f;

	/// <summary>A page of the <c>getting-started</c> section scores a little higher.</summary>
	public const float SectionGettingStarted = 0.1f;

	/// <summary>The semantic match on the title.</summary>
	public const float SemanticTitle = 5.0f;

	/// <summary>The semantic match on the summary.</summary>
	public const float SemanticSummary = 3.0f;

	/// <summary>The semantic match on the AI summary.</summary>
	public const float SemanticAiRagSummary = 4.0f;

	/// <summary>The semantic match on the AI questions.</summary>
	public const float SemanticAiQuestions = 2.0f;

	/// <summary>A one-word query that is in the page's URL.</summary>
	public const float UrlMatch = 0.3f;

	/// <summary>A one-letter query starts a title: almost a filter.</summary>
	public const float TitleStartsWithOneLetter = 100.0f;

	/// <summary>A two-letter query starts a title.</summary>
	public const float TitleStartsWithTwoLetters = 4.0f;

	/// <summary>How many terms a typo in a title may expand to.</summary>
	public const int TitleTypoMaxExpansions = 50;

	/// <summary>A query of several words is a phrase in the body.</summary>
	public const float PhraseInBody = 0.2f;

	/// <summary>The query starts a title in the lexical query: a constant score, whatever the text.</summary>
	public const float TitlePrefix = 3.0f;

	/// <summary>The query matches the body: the weakest signal of the lexical query.</summary>
	public const float BodyBestFields = 0.1f;

	/// <summary>A page that matches a diminish term (such as <c>deprecated</c>) keeps this share of its score.</summary>
	public const double DiminishNegative = 0.8;
}
