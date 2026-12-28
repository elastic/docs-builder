// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Components.PropertyTree;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Operations;
using Elastic.ApiExplorer.Operations._Partials;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.Components.Pages.ApiReference.ParamSummary;
using Elastic.Documentation.Site.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Nullean.Snapshots.Html;
using RazorSlices;
using static Elastic.ApiExplorer.Tests.TestSpecs;

namespace Elastic.ApiExplorer.Tests.Schemas;

/// <summary>A body that is an array of objects says so above the item fields, in a request and a response alike.</summary>
[ClassDataSource<ApiExplorerFixture>(Shared = SharedType.PerClass)]
public class ArrayBodyTests(ApiExplorerFixture fixture)
{
	private const string Spec =
		"""
		{
		  "openapi": "3.0.3",
		  "info": { "title": "Cat", "version": "1" },
		  "paths": {
		    "/aliases": {
		      "post": {
		        "operationId": "post-aliases",
		        "summary": "Set aliases",
		        "tags": ["cat"],
		        "requestBody": {
		          "content": { "application/json": { "schema": { "type": "array", "items": { "$ref": "#/components/schemas/Alias" } } } }
		        },
		        "responses": {
		          "200": {
		            "description": "OK",
		            "content": { "application/json": { "schema": { "type": "array", "minItems": 1, "maxItems": 100, "uniqueItems": true, "items": { "$ref": "#/components/schemas/Alias" } } } }
		          },
		          "400": {
		            "description": "Bad",
		            "content": { "application/json": { "schema": { "type": "array", "items": { "type": "object" } } } }
		          }
		        }
		      }
		    }
		  },
		  "components": {
		    "schemas": {
		      "Alias": {
		        "type": "object",
		        "properties": { "alias": { "type": "string" }, "index": { "type": "string" } }
		      }
		    }
		  }
		}
		""";

	[Test]
	public async Task Create_ArrayOfObjects_ListsTheItemFieldsInRequestAndResponse()
	{
		var (page, _, _) = await Build();

		var request = page.RequestContents.Single();
		request.IsArray.Should().BeTrue();
		request.Properties!.Items.Select(p => p.Name).Should().Equal("alias", "index");
		var response = page.Responses.Single(r => r.StatusCode == "200").Contents.Single();
		response.IsArray.Should().BeTrue();
		response.Properties!.Items.Select(p => p.Name).Should().Equal("alias", "index");
		page.RequestSummaryStyle.Should().Be(ParamSummaryStyle.ArrayOfFields);
		page.RequestPropertyNames.Should().Equal("alias", "index");
	}

	[Test]
	public async Task Create_ArrayOfFreeFormObjects_KeepsItsTypeLine()
	{
		var (page, _, _) = await Build();

		var content = page.Responses.Single(r => r.StatusCode == "400").Contents.Single();
		content.IsArray.Should().BeFalse();
		content.Properties.Should().BeNull();
	}

	[Test]
	public async Task Render_ArrayResponse_NestsTheItemFieldsUnderARowForTheArray()
	{
		var (page, _, _) = await Build();
		var contents = MediaContentsModel.ForResponse("200", page.Responses.Single(r => r.StatusCode == "200").Contents);

		var html = await _MediaContents.Create(contents).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		// The item fields sit one level under the array row, whose type reads object[].
		html.Should().MatchHtmlSnapshot();
		html.Should().NotContain(ApiBodyContent.ArrayItemsLabel);
	}

	[Test]
	public async Task Render_ArrayResponseWithItemLimits_KeepsTheLimitsOnTheArrayRow()
	{
		var (page, _, _) = await Build();
		var contents = MediaContentsModel.ForResponse("200", page.Responses.Single(r => r.StatusCode == "200").Contents);

		var html = await _MediaContents.Create(contents).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().Contain("min items: 1").And.Contain("max items: 100").And.Contain("unique");
	}

	[Test]
	public async Task Write_ArrayResponseWithItemLimits_KeepsTheLimits()
	{
		var (page, operation, context) = await Build();

		var markdown = OperationCommonMark.Write(operation.Model, page, context);

		markdown.Should().Contain("min items: 1").And.Contain("max items: 100").And.Contain("unique");
	}

	[Test]
	public async Task Render_ArrayRequestSummary_WrapsTheFieldNamesInBracketsAndBraces()
	{
		var html = await _ParamSummary.Create(new ParamSummaryModel
		{
			Names = ["alias"],
			Style = ParamSummaryStyle.ArrayOfFields
		}).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchInlineHtmlSnapshot(
			"""
			<span class="api-param-summary" data-param-summary="">
				<span class="api-param-summary-brace">[{
				</span>
				<span class="api-param-summary-list">
					<code class="api-param-summary-item" data-name="alias"></code>
				</span>
				<span class="api-param-more" data-param-more="" hidden="">
					<span class="api-param-more-badge" data-param-more-count=""></span>
				</span>
				<span class="api-param-summary-brace">
					}]</span>
			</span>
			"""
		);
	}

	[Test]
	public async Task Write_ArrayResponse_ListsTheFieldsUnderTheArrayLabel()
	{
		var (page, operation, context) = await Build();

		var markdown = OperationCommonMark.Write(operation.Model, page, context);

		markdown.Should().Contain(ApiBodyContent.ArrayItemsLabel).And.Contain("`alias`");
	}

	private async Task<(OperationPageModel Page, OperationNavigationItem Operation, ApiRenderContext Context)> Build()
	{
		var document = await LoadSpecAsync(Spec);
		var navigation = new OpenApiGenerator(
			NullLoggerFactory.Instance,
			fixture.Context,
			PassthroughMarkdownRenderer.Instance
		).CreateNavigation("cat-wiring", document);
		var operation = ApiExplorerFixture.Walk(navigation).OfType<OperationNavigationItem>().Single();
		var context = new ApiRenderContext(
			fixture.Context,
			document,
			new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(fixture.Context))
		)
		{ NavigationHtml = string.Empty, CurrentNavigation = operation, MarkdownRenderer = PassthroughMarkdownRenderer.Instance };
		return (OperationPageModel.Create(operation.Model, context), operation, context);
	}
}
