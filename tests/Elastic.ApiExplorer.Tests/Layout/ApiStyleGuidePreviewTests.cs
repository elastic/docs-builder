// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.StyleGuide;
using Elastic.Documentation.Site.FileProviders;
using Nullean.Snapshots.Html;

namespace Elastic.ApiExplorer.Tests.Layout;

[ClassDataSource<ApiExplorerFixture>(Shared = SharedType.PerClass)]
public class ApiStyleGuidePreviewTests(ApiExplorerFixture fixture)
{
	private async Task<string> RenderAsync(string id)
	{
		using var provider = new EmbeddedOrPhysicalFileProvider(fixture.Context);
		return await ApiStyleGuidePreviews.RenderAsync(id, fixture.Context, provider, TestContext.Current!.Execution.CancellationToken)
			?? throw new InvalidOperationException($"No preview {id}");
	}

	[Test]
	[Arguments("api-catalog", "Elastic APIs")]
	[Arguments("api-product", "Lorem API")]
	[Arguments("api-group", "api-group")]
	[Arguments("api-operation", "Run a search")]
	[Arguments("api-operation-plain", "Get a document")]
	[Arguments("api-operation-deprecated", "Update a mapping")]
	[Arguments("api-operation-union", "Run bulk actions")]
	[Arguments("api-operation-auth", "api-authentication")]
	[Arguments("api-schema", "The query to run.")]
	[Arguments("api-markdown", "Getting started")]
	[Arguments("api-structural-auth", "Authentication")]
	[Arguments("api-structural-servers", "https://lorem.example.com")]
	[Arguments("api-operation-older-major", "Version 8")]
	[Arguments("api-operation-next", "api-version-notice--unreleased")]
	[Arguments("api-operation-newest-major-copy", "Run a search")]
	public async Task Preview_RendersTheRealPageWithTheNewDesign(string id, string expected)
	{
		var html = await RenderAsync(id);

		html.Should().Contain("<!DOCTYPE html>").And.Contain(expected);
		html.Should().Contain("ds.css").And.NotContain("styles.css");
	}

	[Test]
	[Arguments("api-product", true)]
	[Arguments("api-operation", true)]
	[Arguments("api-operation-older-major", true)]
	[Arguments("api-catalog", false)]
	public async Task Preview_IsFullWidthWithTheNewDesignExceptTheCatalog(string id, bool expected)
	{
		var html = await RenderAsync(id);

		if (expected)
			html.Should().Contain(" layout-full");
		else
			html.Should().NotContain(" layout-full");
	}

	[Test]
	[Arguments("api-catalog")]
	[Arguments("api-product")]
	[Arguments("api-operation")]
	[Arguments("api-operation-plain")]
	public async Task Preview_IsWrittenWithTheAssemblerChrome(string id)
	{
		var html = await RenderAsync(id);

		html.Should().Contain("id=\"elastic-nav\"").And.Contain("id=\"docs-bar\"");
	}

	[Test]
	public async Task Operation_KeepsItsExamplesInARailThatSurvivesNarrowScreens()
	{
		var html = await RenderAsync("api-operation");

		// The rail has its own grid area, and the modifier keeps it on screen, under the content, where the drawer layout starts.
		html.Should().Contain("layout layout--three layout--rail-after");
		html.Should().Contain("<aside class=\"layout__rail api-page-rail\">");
		html.Should().Contain("Lorem ipsum", "the examples are inside the page, and the CSS keeps the rail visible");
	}

	[Test]
	public async Task Operation_ShowsThePageActionsInTheDesignSystemRail()
	{
		var html = await RenderAsync("api-operation");

		html.Should().Contain("class=\"page-actions\"").And.Contain("View as Markdown");
	}

	[Test]
	public async Task Operation_ShowsExamplesOnlyWhenTheSpecHasThem()
	{
		var withExamples = await RenderAsync("api-operation");
		var plain = await RenderAsync("api-operation-plain");

		withExamples.Should().Contain("Lorem ipsum");
		plain.Should().NotContain("Lorem ipsum");
	}

	[Test]
	public async Task Operation_OpensItsTreeWithAVersionSwitcher()
	{
		var html = await RenderAsync("api-operation");

		html.Should().Contain("/style-guide/preview/api-operation-older-major");
	}

	[Test]
	public async Task OlderMajorPreview_ShowsTheVersionBadgesWithALinkToTheLatestPreview()
	{
		var html = await RenderAsync("api-operation-older-major");

		html.Should().MatchHtmlSnapshot(new HtmlSnapshotOptions().Select(".api-title-badges"));
	}

	[Test]
	[Arguments("api-catalog")]
	[Arguments("api-operation")]
	public async Task Preview_CarriesTheSiteSectionsInItsDocsBar(string id)
	{
		var html = await RenderAsync(id);

		html.Should().Contain(">Guides<").And.Contain(">Products<");
	}

	[Test]
	public async Task NextPreview_ShowsTheWarningWithALinkToTheLatestPreview()
	{
		var html = await RenderAsync("api-operation-next");

		html.Should().MatchHtmlSnapshot(new HtmlSnapshotOptions().Select(".api-version-notice"));
	}

	[Test]
	public async Task UnknownPreview_IsNull()
	{
		using var provider = new EmbeddedOrPhysicalFileProvider(fixture.Context);

		(await ApiStyleGuidePreviews.RenderAsync(
			"nope",
			fixture.Context,
			provider,
			TestContext.Current!.Execution.CancellationToken
		)).Should().BeNull();
	}
}
