// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.ComponentModel;
using Elastic.Documentation.Assembler.Mcp;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Mcp.Remote.Gateways;
using Elastic.Documentation.Mcp.Remote.Responses;
using Elastic.Documentation.Search;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace Elastic.Documentation.Mcp.Remote.Tools;

/// <summary>
/// MCP tools for semantic search operations on Elastic documentation.
/// </summary>
[McpServerToolType]
public class SearchTools(IFullSearchService fullSearchGateway, VersioningSystemCatalog versions, ILogger<SearchTools> logger)
{
	/// <summary>
	/// Performs semantic search across all Elastic documentation.
	/// </summary>
	[McpServerTool(ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false), McpToolName("search_{resource}"), Description("Searches all published {docs} by meaning. "
		+ "Use when the user asks about Elastic product features, needs to find existing docs pages, "
		+ "verify published content, or research what documentation exists on a topic. "
		+ "Returns relevant documents with AI summaries, relevance scores, and navigation context.")]
	public Task<string> SemanticSearch(
		[Description("The search query - can be a question or keywords")] string query,
		[Description("Page number (1-based, default: 1)")] int pageNumber = 1,
		[Description("Number of results per page (default: 10, max: 50)")] int pageSize = 10,
		[Description("Filter by product ID (e.g., 'elasticsearch', 'kibana', 'logstash')")] string? productFilter = null,
		[Description("Filter by navigation section (e.g., 'reference', 'getting-started')")] string? sectionFilter = null,
		CancellationToken cancellationToken = default
	) =>
		McpToolRunner.RunAsync(logger, "search_{resource}", new Dictionary<string, object?>
		{
			["query"] = query,
			["pageNumber"] = pageNumber,
			["pageSize"] = pageSize,
			["productFilter"] = productFilter,
			["sectionFilter"] = sectionFilter
		}, async () =>
		{
			var request = new FullSearchRequest
			{
				Query = query,
				PageNumber = pageNumber,
				PageSize = pageSize,
				ProductFilter = productFilter != null ? [productFilter] : null,
				SectionFilter = sectionFilter != null ? [sectionFilter] : null,
				IncludeHighlighting = false
			};
			var result = await fullSearchGateway.SearchAsync(request, cancellationToken);
			var response = new SemanticSearchResponse
			{
				Query = query,
				TotalHits = result.TotalResults,
				IsSemanticQuery = result.IsSemanticQuery,
				Results = result
					.Results
					.Select(
						r => new SearchResultDto
						{
							Url = r.Url,
							Title = r.Title,
							ContentType = r.Type,
							Description = r.Description,
							Score = r.Score,
							AiShortSummary = r.AiShortSummary,
							NavigationSection = r.NavigationSection,
							Product = r.Product?.DisplayName,
							AppliesTo = PageApplicability.Describe(r.AppliesTo, versions),
							LastUpdated = r.LastUpdated
						}
					)
					.ToList()
			};
			return ToolSucceeded.Serialize(response, McpJsonContext.Default.SemanticSearchResponse);
		});

	/// <summary>
	/// Finds documents related to a given topic or document URL.
	/// </summary>
	[McpServerTool(ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false), McpToolName("find_related_{resource}"), Description("Finds {docs} pages related to a given topic. "
		+ "Use when exploring what documentation exists around a subject, building context for writing, "
		+ "or discovering related content the user should be aware of.")]
	public Task<string> FindRelatedDocs(
		[Description("Topic or search terms to find related documents for")] string topic,
		[Description("Maximum number of related documents to return (default: 10)")] int limit = 10,
		[Description("Filter by product ID (e.g., 'elasticsearch', 'kibana')")] string? productFilter = null,
		CancellationToken cancellationToken = default
	) =>
		McpToolRunner.RunAsync(logger, "find_related_{resource}", new Dictionary<string, object?>
		{
			["topic"] = topic,
			["limit"] = limit,
			["productFilter"] = productFilter
		}, async () =>
		{
			var request = new FullSearchRequest
			{
				Query = topic,
				PageNumber = 1,
				PageSize = Math.Clamp(limit, 1, 20),
				ProductFilter = productFilter != null ? [productFilter] : null,
				IncludeHighlighting = false
			};
			var result = await fullSearchGateway.SearchAsync(request, cancellationToken);
			var response = new RelatedDocsResponse
			{
				Topic = topic,
				Count = result.Results.Count,
				RelatedDocs = result
					.Results
					.Select(
						r => new RelatedDocDto
						{
							Url = r.Url,
							Title = r.Title,
							Description = r.Description,
							Score = r.Score,
							AiShortSummary = r.AiShortSummary,
							Product = r.Product?.DisplayName
						}
					)
					.ToList()
			};
			return ToolSucceeded.Serialize(response, McpJsonContext.Default.RelatedDocsResponse);
		});
}
