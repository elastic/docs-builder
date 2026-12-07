// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

#pragma warning disable IDE0130 // 'Query' subfolder would shadow the ES client's Query type
namespace Elastic.Documentation.Search;

/// <summary>
/// The weights of the hybrid docs-wide search, which fuses its children by min-max normalised linear combination. Measured on the
/// prod index over natural-language questions, page titles and degraded titles. These invariants hold:
/// <list type="bullet">
/// <item><see cref="Lexical"/> outweighs both semantic children together, so an exact wording match leads and a semantic-only hit follows.</item>
/// <item><see cref="ExactTitle"/> and <see cref="TitlePrefix"/> keep a typed or half-typed page title in first place, which the lexical
/// and semantic children alone did not.</item>
/// <item>The semantic children are <c>title</c> and <c>summary</c>. The AI-field and <c>body</c> semantic children moved the result by a
/// few questions of 98 and cost 5 to 15 ms each. The AI fields still take part as lexical fields.</item>
/// <item>Min-max normalisation gives every child's best hit the same score, so a child that only a few documents carry would put them
/// on top for every query. Add a semantic child only when its field is on nearly every document.</item>
/// </list>
/// </summary>
public static class DocsSearchWeights
{
	public const float Lexical = 1.2f;
	public const float TitleSemantic = 0.5f;
	public const float SummarySemantic = 0.5f;

	/// <summary>An exact title match. It only fires for a query that is a page's title, so every other query is unaffected.</summary>
	public const float ExactTitle = 2.0f;

	/// <summary>A half-typed title. Scored, not constant, so the more of the title is typed the higher the page ranks.</summary>
	public const float TitlePrefix = 1.0f;

	/// <summary>
	/// A title with every typed word within one edit. Under <see cref="ExactTitle"/>, so a correctly typed title still leads a near miss.
	/// It took a mistyped title from first place on 64% to 84% of the judged set on the dev index.
	/// </summary>
	public const float TitleTypo = 1.0f;

	/// <summary>A document ranked by one child only is still fused, so the window has to cover a result page and the next ones.</summary>
	public const int RankWindowSize = 100;

	/// <summary>
	/// The window for a page whose last result is <paramref name="resultWindow"/>, in steps of <see cref="RankWindowSize"/>. Min-max
	/// normalisation depends on the window, so a window that grew with every page reordered the results between pages and repeated some.
	/// Pages inside one step share a window and an order. The order can still shift where a reader crosses a step.
	/// </summary>
	public static int RankWindowFor(int resultWindow) => Math.Max(1, (resultWindow + RankWindowSize - 1) / RankWindowSize) * RankWindowSize;

	/// <summary>The best field scores in full and every other matching field adds this share, as <c>dis_max</c> does.</summary>
	public const double TieBreaker = 0.3;

	/// <summary>One or two words must all match; from three words on, three quarters of them must, so a sentence still finds pages.</summary>
	public const string MinimumShouldMatch = "2<75%";

	/// <summary>The boost of the title among the lexical fields: the first entry of <see cref="LexicalFields"/>.</summary>
	public const double TitleBoost = 3;

	/// <summary>The lexical fields with their boosts. Written out, so a decimal-comma locale cannot reformat them.</summary>
	public static readonly string[] LexicalFields =
	[
		QueryFieldNames.Title + "^3",
		QueryFieldNames.Headings + "^2",
		QueryFieldNames.AiSearchQuery + "^2",
		QueryFieldNames.AiQuestions + "^2",
		QueryFieldNames.AiRagSummary + "^1.5",
		QueryFieldNames.Body + "^1"
	];
}
