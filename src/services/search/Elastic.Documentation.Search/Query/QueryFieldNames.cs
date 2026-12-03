// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Search.Contract;

#pragma warning disable IDE0130 // 'Query' subfolder would shadow the ES client's Query type
namespace Elastic.Documentation.Search;

/// <summary>Canonical Elasticsearch field names used by the shared query builder.</summary>
public static class QueryFieldNames
{
	private static DocumentationMappingContext.DocumentationDocumentResolver Doc
	{
		get;
	} = DocumentationMappingContext.DocumentationDocument;

	public static string ContentType { get; } = Doc.Fields.ContentType;
	public static string Section { get; } = Doc.Fields.Section;
	public static string NavigationDepth { get; } = $"{Doc.Fields.Navigation}.depth";
	public static string NavigationTableOfContents { get; } = $"{Doc.Fields.Navigation}.table_of_contents";
	public static string ApiEndpoints { get; } = $"{Doc.Fields.Api}.endpoints";
	public static string ApiEndpointsBare { get; } = $"{Doc.Fields.Api}.endpoints_bare";
	public static string ApiProperties { get; } = $"{Doc.Fields.Api}.properties";
	public static string ApiWords { get; } = $"{Doc.Fields.Api}.words";
	public static string ApiWordsCompletion { get; } = $"{Doc.Fields.Api}.words.completion";
	public static string ApiWordsCompletion2Gram { get; } = $"{Doc.Fields.Api}.words.completion._2gram";
	public static string ApiWordsCompletion3Gram { get; } = $"{Doc.Fields.Api}.words.completion._3gram";
	public static string ApiGroup { get; } = $"{Doc.Fields.Api}.group";
	public static string ApiIdWords { get; } = $"{Doc.Fields.Api}.id_words";
	public static string ApiTitleFingerprint { get; } = $"{Doc.Fields.Api}.title_fingerprint";
	public static string ApiMethod { get; } = $"{Doc.Fields.Api}.method";
	public static string ApiLanding { get; } = $"{Doc.Fields.Api}.landing";
	public static string ApiSitemapOnly { get; } = $"{Doc.Fields.Api}.sitemap_only";
	public static string ApiPage { get; } = $"{Doc.Fields.Api}.page";
	public static string ApiDeprecated { get; } = $"{Doc.Fields.Api}.deprecated";
	public static string ApiKey { get; } = $"{Doc.Fields.Api}.key";
	public static string ApiOperationId { get; } = $"{Doc.Fields.Api}.operation_id";
	public static string ApiPath { get; } = $"{Doc.Fields.Api}.path";
	public static string ApiTreesTree { get; } = $"{Doc.Fields.Api}.trees.tree";
	public static string ApiPropertiesName { get; } = $"{ApiProperties}.name";
	public static string ApiPropertiesParent { get; } = $"{ApiProperties}.parent";
	public static string ApiPropertiesPathWords { get; } = $"{ApiProperties}.path_words";
	public static string ApiPropertiesNameWords { get; } = $"{ApiProperties}.name_words";
	public static string PathKeyword { get; } = $"{Doc.Fields.Path}.keyword";
	public static string PathMatch { get; } = $"{Doc.Fields.Path}.match";
	public static string TitleKeyword { get; } = $"{Doc.Fields.Title}.keyword";
	public static string TitleStartsWith { get; } = $"{Doc.Fields.Title}.starts_with";
	public static string Title { get; } = Doc.Fields.Title;
	public static string SearchTitle { get; } = Doc.Fields.SearchTitle;
	public static string SearchTitleCompletion { get; } = $"{Doc.Fields.SearchTitle}.completion";
	public static string SearchTitleCompletion2Gram { get; } = $"{Doc.Fields.SearchTitle}.completion._2gram";
	public static string SearchTitleCompletion3Gram { get; } = $"{Doc.Fields.SearchTitle}.completion._3gram";
	public static string TitleCompletion { get; } = $"{Doc.Fields.Title}.completion";
	public static string ParentsTitle { get; } = "parents.title";
	public static string Body { get; } = Doc.Fields.Body;
	public static string Headings { get; } = Doc.Fields.Headings;
	public static string AiSearchQuery { get; } = Doc.Fields.AiSearchQuery;
	public static string AiQuestions { get; } = Doc.Fields.AiQuestions;
	public static string AiRagSummary { get; } = Doc.Fields.AiRagOptimizedSummary;
	public static string Hidden { get; } = Doc.Fields.Hidden;
	public static string LastUpdated { get; } = Doc.Fields.LastUpdated;
	public static string ContentLastUpdated { get; } = Doc.Fields.ContentLastUpdated;
	public static string TitleSemanticText { get; } = $"{Doc.Fields.Title}.semantic_text";
	public static string SummarySemanticText { get; } = $"{Doc.Fields.Summary}.semantic_text";
	public static string AiRagSummarySemanticText { get; } = $"{Doc.Fields.AiRagOptimizedSummary}.semantic_text";
	public static string AiQuestionsSemanticText { get; } = $"{Doc.Fields.AiQuestions}.semantic_text";
	public static string RelatedProductsId { get; } = $"{Doc.Fields.RelatedProducts}.id";
}
