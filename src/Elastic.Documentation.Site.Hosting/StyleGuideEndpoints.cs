// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.ApiExplorer.StyleGuide;
using Elastic.Codex.StyleGuide;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Markdown.StyleGuide;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Elastic.Documentation.Site.Hosting;

/// <summary>The routes of the living design-system guide and the state browser, so a test host can serve them without the documentation server.</summary>
public static class StyleGuideEndpoints
{
	// The living design-system guide. It renders the same Razor components as the site, so it is a dev-server route regardless of feature flags.
	/// <param name="app">The routes to add the guide to.</param>
	/// <param name="context">The build context the samples borrow their configuration from.</param>
	/// <param name="respond">Wraps a page in a response: a dev server adds its live reload script. By default the page is sent as it is.</param>
	public static void MapStyleGuide(this IEndpointRouteBuilder app, BuildContext context, Func<string, IResult>? respond = null)
	{
		respond ??= html => Results.Content(html, "text/html; charset=utf-8");
		MarkdownComponentSections.Register(context);
		var hashes = new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(context));

		string StaticUrl(string path) => hashes.GetUrl(path, string.Empty);

		// ?family= and ?theme= pin the look of any page the guide serves.
		IResult Page(string html, HttpRequest request) =>
			respond(StyleGuideLook.Apply(html, request.Query["family"], request.Query["theme"], request.Query["open"]));

		async Task<IResult> Serve(string? page, HttpRequest request, Cancel ctx)
		{
			var html = await StyleGuideCatalog.RenderAsync(page, StaticUrl, ctx);
			return html is null ? Results.NotFound() : Page(html, request);
		}

		// The previews of the isolated and assembler builds, then Codex, then the API, ask in turn which of them has the id.
		async Task<string?> RenderPreviewAsync(PreviewRequest request, Cancel ctx)
		{
			var provider = new EmbeddedOrPhysicalFileProvider(context);
			return await StyleGuidePreviews.RenderAsync(request, context, ctx)
				?? await CodexStyleGuidePreviews.RenderAsync(request, context, provider, ctx)
				?? await ApiStyleGuidePreviews.RenderAsync(request, context, provider, ctx);
		}

		_ = app.MapGet($"{LayoutSamples.Route}/{{name}}", async (string name, HttpRequest request, Cancel ctx) =>
		{
			var html = await LayoutSamples.RenderAsync(name, StaticUrl, ctx);
			return html is null ? Results.NotFound() : Page(html, request);
		});

		_ = app.MapGet($"{StyleGuideCatalog.Route}/download.zip", async (Cancel ctx) =>
		{
			var provider = new EmbeddedOrPhysicalFileProvider(context);
			var zip = await StyleGuideExport.BuildZipAsync(provider, async id => await RenderPreviewAsync(id, ctx), ctx);
			return Results.File(zip, "application/zip", "style-guide.zip");
		});
		_ = app.MapGet($"{StyleGuidePreviewCatalog.Route}/{{id}}", async (string id, string? flags, HttpRequest request, Cancel ctx) =>
		{
			var html = await RenderPreviewAsync(new PreviewRequest(id, UiStateCatalog.NavigationPreviewOn(flags)), ctx);
			return html is null ? Results.NotFound() : Page(html, request);
		});
		// Every state has an address here, with the design system on, or off with ?flags=off.
		_ = app.MapGet($"{UiStateCatalog.Route}/{{**id}}", async (string id, string? flags, HttpRequest request, Cancel ctx) =>
		{
			var navigationPreview = UiStateCatalog.NavigationPreviewOn(flags);
			if (UiStateCatalog.Find(id) is not { } state || !state.SupportsFlag(navigationPreview))
				return Results.NotFound();

			var html = state.Kind switch
			{
				UiStateKind.Page => await StyleGuideCatalog.RenderAsync(state.Id["page/".Length..], StaticUrl, ctx),
				UiStateKind.Layout => await LayoutSamples.RenderAsync(state.Id["layout/".Length..], StaticUrl, ctx),
				UiStateKind.Preview => await RenderPreviewAsync(new PreviewRequest(state.Id["preview/".Length..], navigationPreview), ctx),
				_ => await UiStateFrame.RenderComponentAsync(state.Id, navigationPreview, StaticUrl, ctx)
			};
			return html is null ? Results.NotFound() : Page(html, request);
		});
		_ = app.MapGet(StyleGuideCatalog.Route, (HttpRequest request, Cancel ctx) => Serve(null, request, ctx));
		_ = app.MapGet(
			$"{StyleGuideCatalog.Route}/{{**page}}",
			(string? page, HttpRequest request, Cancel ctx) => Serve(page, request, ctx)
		);
	}
}
