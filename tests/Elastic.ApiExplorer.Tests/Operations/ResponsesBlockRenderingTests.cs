// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Components.PropertyTree;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Operations;
using Elastic.ApiExplorer.Operations._Partials;
using Elastic.Markdown.Myst;
using Microsoft.AspNetCore.Html;
using Microsoft.OpenApi;
using Nullean.Snapshots.Html;
using RazorSlices;

namespace Elastic.ApiExplorer.Tests.Operations;

public class ResponsesBlockRenderingTests
{
	[Test]
	public async Task Render_MultipleStatuses_UsesClickablePillsInsteadOfSelect()
	{
		var html = await RenderHtml(
			Response("200", "success", "Successful response"),
			Response("400", "error", "Bad request", "text/plain")
		);

		html.Should().MatchHtmlSnapshot();
		html.Should().NotContain("<select", "the statuses are clickable pills, not a dropdown");
		html.Should().NotContain("id=\"response-200-fields\" hidden", "the first response body shows on load");
		html.Should().Contain("response-panel expanded\" data-status=\"200\"");
		html.Should().Contain("response-panel collapsed\" data-status=\"400\"", "only the first response starts open");
		html.Should().Contain("id=\"response-400-fields\" hidden=\"until-found\"");
	}

	[Test]
	public async Task Render_FirstResponseByRailOrderOpens_WhateverItsStatus()
	{
		var html = await RenderHtml(
			Response("400", "error", "Bad request"),
			Response("201", "success", "Created"),
			Response("202", "success", "Accepted")
		);

		html.Should().Contain("response-panel expanded\" data-status=\"201\"", "successes come first, as the examples rail orders them");
		html.Should().Contain("response-panel collapsed\" data-status=\"202\"");
		html.Should().Contain("response-panel collapsed\" data-status=\"400\"", "the spec lists it first, but it is an error");
	}

	[Test]
	public async Task Render_SingleStatus_UsesThePluralHeading()
	{
		var html = await RenderHtml(Response("200", "success", "Successful response"));

		html.Should().MatchHtmlSnapshot();
	}

	[Test]
	public async Task Render_OneOfResponse_RendersUnionVariantsInsteadOfTypeLine()
	{
		var html = await RenderHtml(new ApiResponse
		{
			StatusCode = "400",
			StatusClass = "error",
			Response = new OpenApiResponse { Description = "Invalid input data response" },
			Contents =
			[
				new ApiMediaContent
				{
					ContentType = "application/json",
					Type = new TypeAnnotation([new TypeSpan("union oneOf")]),
					Properties = null,
					UnionVariants = new ApiUnionVariants
					{
						Variants =
						[
							Variant("PlatformErrorResponse", "res-400-variant-platform"),
							Variant("SiemErrorResponse", "res-400-variant-siem")
						],
						ContainerId = "res-400-union-options"
					}
				}
			],
			Headers = []
		});

		html.Should().MatchHtmlSnapshot();
	}

	[Test]
	[Arguments("bedrock_config")]
	[Arguments("Security_Lists_API_list_item")]
	[Arguments("PlatformErrorResponse")]
	public async Task Render_UnionVariant_ShowsItsNameWhateverTheIdStyle(string displayName)
	{
		var html = await RenderHtml(new ApiResponse
		{
			StatusCode = "400",
			StatusClass = "error",
			Response = new OpenApiResponse { Description = "Invalid input data response" },
			Contents =
			[
				new ApiMediaContent
				{
					ContentType = "application/json",
					Type = new TypeAnnotation([new TypeSpan("union oneOf")]),
					Properties = null,
					UnionVariants = new ApiUnionVariants
					{
						Variants = [Variant(displayName, "res-400-variant-x")],
						ContainerId = "res-400-union-options"
					}
				}
			],
			Headers = []
		});

		html.Should().Contain($">{displayName}</span></code>");
	}

	[Test]
	public async Task Render_ResponseDescription_RendersInlineCode()
	{
		var html = await RenderHtml(Response("200", "success", "Disabled by the `alerting:v2:enabled` setting."));

		html.Should().MatchHtmlSnapshot();
	}

	[Test]
	public async Task Render_Response_PutsStatusDescriptionAndMediaTypeInThreeColumns()
	{
		var html = await RenderHtml(
			Response("200", "success", "A JSON object containing pipelines statistics.\n\n- queue depth\n- worker utilization")
		);

		html.Should().MatchHtmlSnapshot();
	}

	[Test]
	public async Task Render_ResponseDescriptionWithLink_PlacesAnchorOutsideTheToggle()
	{
		var html = await RenderHtml(Response("200", "success", "See the [guide](https://www.elastic.co/guide)."));

		// The anchor sits outside the toggle button: a link inside a button is not valid.
		html.Should().MatchHtmlSnapshot();
	}

	[Test]
	public async Task Render_ResponseWithoutSchemaOrHeaders_RendersStaticRowWithoutEmptyBody()
	{
		var html = await RenderHtml(Response("200", "success", "Indicates a successful response") with
		{
			Contents = [new ApiMediaContent { ContentType = "application/json", Type = null, Properties = null }]
		});

		html.Should().MatchHtmlSnapshot();
		html.Should().NotContain("response-panel-body", "a response with nothing to show has no body to expand");
	}

	[Test]
	public async Task Render_ResponseWithTwoContentTypes_TagsTheActiveTypeAndPicksFromASelectInTheBody()
	{
		var response = Response("200", "success", "OK", "application/json");
		var binary = new ApiMediaContent
		{
			ContentType = "application/zip",
			Type = new TypeAnnotation([new TypeSpan("string(binary)")]),
			Properties = null
		};

		var html = await RenderHtml(response with { Contents = [.. response.Contents, binary] });

		html.Should().MatchHtmlSnapshot();
	}

	[Test]
	public async Task Render_ResponseWithOneContentType_TagsItAndHasNoPicker()
	{
		var html = await RenderHtml(Response("200", "success", "OK"));

		html.Should().MatchHtmlSnapshot();
	}

	private static async Task<string> RenderHtml(params ApiResponse[] responses)
	{
		var model = new ResponsesBlockModel(responses, RenderDescription);
		return await _ResponsesBlock.Create(model).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);
	}

	private static HtmlString RenderDescription(string? markdown)
	{
		if (string.IsNullOrEmpty(markdown))
			return HtmlString.Empty;

		return new HtmlString(ApiHtmlSanitizer.Sanitize(Markdig.Markdown.ToHtml(markdown, MarkdownParser.ApiDescriptionPipeline)));
	}

	private static ApiResponse Response(
		string statusCode,
		string statusClass,
		string description,
		string contentType = "application/json"
	) =>
		new()
		{
			StatusCode = statusCode,
			StatusClass = statusClass,
			Response = new OpenApiResponse { Description = description },
			Contents =
			[
				new ApiMediaContent { ContentType = contentType, Type = new TypeAnnotation([new TypeSpan("object")]), Properties = null }
			],
			Headers = []
		};

	private static ApiUnionVariant Variant(string displayName, string anchorId) =>
		new()
		{
			DisplayName = displayName,
			IsArrayVariant = false,
			IsObjectType = true,
			AnchorId = anchorId,
			ShowProperties = false,
			IsCollapsible = false,
			DefaultExpanded = false,
			NestedCount = 0,
			UseHidden = false
		};
}
