// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.DocumentationSets;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using Nullean.ScopedFileSystem;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Documentation.Builder.Diagnostics.LiveMode;
using Elastic.Documentation;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Http;
#if DEBUG
using Elastic.Documentation.Api;
using Elastic.Documentation.Api.PageFeedback;
#endif
using Elastic.ApiExplorer.Infrastructure;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.ServiceDefaults;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Markdown.IO;
using Elastic.ApiExplorer.StyleGuide;
using Elastic.Codex.StyleGuide;
using Elastic.Markdown.StyleGuide;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Westwind.AspNetCore.LiveReload;

namespace Documentation.Builder.Http;

/// <summary>
/// Hosts the documentation web server for local development with live reload support.
/// </summary>
public class DocumentationWebHost
{
	private readonly WebApplication _webApplication;

	private readonly IDiagnosticsCollector _hostedService;
	private readonly ScopedFileSystem _writeFileSystem;

	public InMemoryBuildState InMemoryBuildState { get; }

	public DocumentationWebHost(
		ILoggerFactory logFactory,
		string? path,
		int port,
		IConfigurationContext configurationContext,
		bool isWatchBuild,
		bool noHud = false
	)
	{
		var builder = WebApplication.CreateSlimBuilder();
		_ = builder.AddDocumentationServiceDefaults();

#if DEBUG
		builder.Services.AddElasticDocsApiServices("dev");
		builder.Services.Replace(ServiceDescriptor.Singleton<IPageFeedbackService, DebugPageFeedbackService>());
#endif

		_ = builder
			.Logging
			.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Error)
			.AddFilter("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogLevel.Error)
			.AddFilter("Microsoft.AspNetCore.Routing.EndpointMiddleware", LogLevel.Warning)
			.AddFilter("Microsoft.AspNetCore.Http.Result.ContentResult", LogLevel.Warning)
			.AddFilter("Microsoft.AspNetCore.Http.Result.FileContentResult", LogLevel.Warning)
			.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);

		var collector = new LiveModeDiagnosticsCollector(logFactory);

		var hostUrl = $"http://localhost:{port}";
		var bindAddress = Environment.GetEnvironmentVariable("DOCS_BUILDER_BIND_ADDRESS") ?? "localhost";
		var listenUrl = $"http://{bindAddress}:{port}";

		_hostedService = collector;
		var docFs = DocumentationFileSystem.Resolve(path, new DocumentationScopeOptions { InnerWrite = new MockFileSystem() });
		_writeFileSystem = docFs.Write;
		Context = new BuildContext(collector, docFs, configurationContext) { CanonicalBaseUrl = new Uri(hostUrl), };

		Context.OverrideFeatures(f => f.With("diagnostics-panel", !noHud));
#if DEBUG
		Context.OverrideFeatures(f => f.With("page-feedback", true));
#endif

		InMemoryBuildState = new InMemoryBuildState(logFactory, configurationContext);

		GeneratorState = new ReloadableGeneratorState(
			logFactory,
			Context.DocumentationSourceDirectory,
			Context.OutputDirectory,
			Context,
			isWatchBuild
		);
		_ = builder
			.Services
			.AddAotLiveReload(s =>
			{
				s.FolderToMonitor = Context.DocumentationSourceDirectory.FullName;
				s.ClientFileExtensions = ".md,.yml";
			})
			// Keep graceful-shutdown window short: SSE clients are signalled via ApplicationStopping
			// (see RunAsync below) so there's no need to wait the default 30 s for them to drain.
			.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(3))
			.AddSingleton<ReloadableGeneratorState>(_ => GeneratorState)
			.AddSingleton(_ => InMemoryBuildState)
			.AddHostedService<ReloadGeneratorService>(
				sp => new ReloadGeneratorService(
					GeneratorState,
					InMemoryBuildState,
					noHud,
					logFactory.CreateLogger<ReloadGeneratorService>()
				)
			);

		if (IsDotNetWatchBuild())
			_ = builder.Services.AddHostedService<FrontendWatchService>();

		_ = builder.WebHost.UseUrls(listenUrl);

		_webApplication = builder.Build();
		SetUpRoutes();
	}

	public ReloadableGeneratorState GeneratorState { get; }

	public BuildContext Context { get; }

	private static bool IsDotNetWatchBuild() => Environment.GetEnvironmentVariable("DOTNET_WATCH") is not null;

	public async Task RunAsync(Cancel ctx)
	{
		// Complete all SSE client channels as soon as the host starts shutting down so that
		// the long-lived /_api/diagnostics/stream requests exit before the graceful-shutdown
		// timeout fires (which would otherwise stall Ctrl+C for up to 30 s).
		_ = _webApplication.Lifetime.ApplicationStopping.Register(() => InMemoryBuildState.CompleteAllClients());

		_ = _hostedService.StartAsync(ctx);
		await _webApplication.RunAsync(ctx);
	}

	public async Task StopAsync(Cancel ctx)
	{
		await _webApplication.StopAsync(ctx);
		await _hostedService.StopAsync(ctx);
	}

	private void SetUpRoutes()
	{
		_ = _webApplication
			.UseLiveReloadWithManualScriptInjection(_webApplication.Lifetime)
			.UseDeveloperExceptionPage(new DeveloperExceptionPageOptions())
			.Use(async (context, next) =>
			{
				try
				{
					await next(context);
				}
				catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
				{
					// Client disconnected or navigated away — normal, no need to log or rethrow.
				}
				catch (Exception ex)
				{
					Console.WriteLine($"[UNHANDLED EXCEPTION] {ex.GetType().Name}: {ex.Message}");
					Console.WriteLine($"[STACK TRACE] {ex.StackTrace}");
					if (ex.InnerException != null)
						Console.WriteLine($"[INNER EXCEPTION] {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");

					throw; // Re-throw to let ASP.NET Core handle it
				}
			})
			.UseStaticFiles(new StaticFileOptions
			{
				FileProvider = new EmbeddedOrPhysicalFileProvider(Context),
				RequestPath = "/_static",
				// Generated pages keep the asset hash from when they were rendered, so make the
				// browser revalidate instead of reusing a cached bundle after a Vite rebuild.
				OnPrepareResponse = static ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
			});

		_ = _webApplication.UseRouting();

		MapStyleGuide();

		_ = _webApplication.MapGet(
			"/",
			(ReloadableGeneratorState holder, Cancel ctx) => ServeDocumentationFile(holder, "index", _writeFileSystem, ctx)
		);

		_ = _webApplication.MapGet(
			"/api.md",
			(ReloadableGeneratorState holder, HttpContext http, Cancel ctx) => ServeApiFile(holder, "api.md", http, ctx)
		);

		_ = _webApplication.MapGet(
			"/api/",
			(ReloadableGeneratorState holder, HttpContext http, Cancel ctx) => ServeApiFile(holder, "", http, ctx)
		);

		_ = _webApplication.MapGet(
			"/api/{**slug}",
			(string slug, ReloadableGeneratorState holder, HttpContext http, Cancel ctx) => ServeApiFile(holder, slug, http, ctx)
		);

		// Assembler / staging paste `/docs/api/...` into Isolated (`:3000` has no `/docs` prefix).
		_ = _webApplication.MapGet("/docs/api/", (HttpContext http) => RedirectAssemblerApiPath(http, ""));
		_ = _webApplication.MapGet("/docs/api/{**slug}", (string slug, HttpContext http) => RedirectAssemblerApiPath(http, slug));

#if DEBUG
		var apiV1 = _webApplication.MapGroup($"{SystemEnvironmentVariables.Instance.ApiPrefix}/v1");
		apiV1.MapElasticDocsApiEndpoints();
#endif

		// SSE endpoint for diagnostics streaming
		_ = _webApplication.MapGet("/_api/diagnostics/stream", async (InMemoryBuildState buildState, HttpContext context, Cancel ct) =>
		{
			context.Response.Headers.Append("Content-Type", "text/event-stream");
			context.Response.Headers.Append("Cache-Control", "no-cache");
			context.Response.Headers.Append("Connection", "keep-alive");

			// Subscribe this client to receive broadcast events
			var clientReader = buildState.Subscribe();

			try
			{
				// Send initial state
				var initialState = buildState.GetCurrentState();
				await WriteSSEEvent(context.Response, "state", initialState, ct);

				// Stream events as they occur (broadcast to all clients)
				await foreach (var buildEvent in clientReader.ReadAllAsync(ct))
				{
					await WriteSSEEvent(context.Response, buildEvent.Type, buildEvent, ct);
				}
			}
			catch (OperationCanceledException)
			{
				// Client disconnected - this is expected, no need to log
			}
			finally
			{
				// Unsubscribe when client disconnects
				buildState.Unsubscribe(clientReader);
			}
		});

		// Current state endpoint (non-streaming)
		_ = _webApplication.MapGet(
			"/_api/diagnostics/state",
			(InMemoryBuildState buildState) => Results.Json(buildState.GetCurrentState(), DiagnosticsJsonContext.Default.BuildEvent)
		);

		_ = _webApplication.MapGet(
			"/_static/pagefind/{**path}",
			(string path, InMemoryBuildState buildState, ReloadableGeneratorState holder) => ServePagefindFile(path, buildState, holder)
		);

		_ = _webApplication.MapGet(
			"{**slug}",
			(string slug, ReloadableGeneratorState holder, Cancel ctx) => ServeDocumentationFile(holder, slug, _writeFileSystem, ctx)
		);
	}

	private static IResult ServePagefindFile(string path, InMemoryBuildState buildState, ReloadableGeneratorState holder)
	{
		var writeFs = buildState.WriteFileSystem;
		if (writeFs is null)
			return Results.NotFound();

		var outputDir = holder.Generator.DocumentationSet.Context.OutputDirectory.FullName;
		var filePath = Path.Combine(outputDir, "_static", "pagefind", path);
		var fileInfo = writeFs.FileInfo.New(filePath);
		if (!fileInfo.Exists)
			return Results.NotFound();

		var mimeType = Path.GetExtension(path) switch
		{
			".js" => "application/javascript",
			".json" => "application/json",
			".pagefind" => "application/wasm",
			".pf_meta" => "application/octet-stream",
			".pf_index" => "application/octet-stream",
			".pf_fragment" => "application/octet-stream",
			_ => "application/octet-stream"
		};

		var bytes = writeFs.File.ReadAllBytes(filePath);
		return Results.Bytes(bytes, mimeType);
	}

	private static async Task WriteSSEEvent(HttpResponse response, string eventType, BuildEvent data, Cancel ct)
	{
		var json = JsonSerializer.Serialize(data, DiagnosticsJsonContext.Default.BuildEvent);
		await response.WriteAsync($"event: {eventType}\n", ct);
		await response.WriteAsync($"data: {json}\n\n", ct);
		await response.Body.FlushAsync(ct);
	}

	private async Task<IResult> ServeApiFile(ReloadableGeneratorState holder, string slug, HttpContext http, Cancel ctx)
	{
		try
		{
			await holder.EnsureApiReferencesAsync(ctx);
		}
		catch (OperationCanceledException) when (ctx.IsCancellationRequested)
		{
			// Client disconnected — no ProblemDetails JSON; ApiJsonContext is AOT-only.
			return Results.StatusCode(499);
		}
		catch (OperationCanceledException)
		{
			return Results.Text(
				"API generation in progress, please retry",
				contentType: "text/plain",
				statusCode: StatusCodes.Status503ServiceUnavailable
			);
		}

		var apiRoot = Path.GetFullPath(holder.ApiPath.FullName);
		var outputRoot = Path.GetFullPath(holder.ApiPath.Parent!.FullName);
		var trimmed = slug.Trim('/');
		var specMime = SpecMime(trimmed);
		var wantsMarkdown = specMime is null
			&& (trimmed.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || MarkdownAccept.PrefersMarkdown(http.Request.Headers.Accept));
		var path = specMime is not null
			? Path.GetFullPath(Path.Join(apiRoot, trimmed))
			: wantsMarkdown ? ApiMarkdownRequest.ResolveFile(apiRoot, trimmed) : Path.GetFullPath(Path.Join(apiRoot, trimmed, "index.html"));
		if (!path.StartsWith(outputRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
			return Results.NotFound();

		var info = _writeFileSystem.FileInfo.New(path);
		if (!info.Exists)
			return Results.NotFound();

		var contents = await _writeFileSystem.File.ReadAllTextAsync(info.FullName, ctx);
		if (specMime is not null)
			return Results.Content(contents, specMime);
		if (wantsMarkdown)
			return Results.Content(contents, "text/markdown; charset=utf-8");

		return LiveReloadHtml(contents, Encoding.UTF8, 200);

		static string? SpecMime(string slug)
		{
			if (slug.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
				return "application/json";
			if (slug.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || slug.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
				return "text/plain; charset=utf-8";
			return null;
		}
	}

	private static IResult RedirectAssemblerApiPath(HttpContext http, string slug)
	{
		var location = string.IsNullOrEmpty(slug) ? "/api/" : $"/api/{slug.Trim('/')}";
		if (http.Request.Path.Value?.EndsWith('/') == true && !location.EndsWith('/'))
			location += "/";
		return Results.Redirect(location + http.Request.QueryString);
	}

	private static async Task<IResult> ServeDocumentationFile(
		ReloadableGeneratorState holder,
		string slug,
		ScopedFileSystem writeFs,
		Cancel ctx
	)
	{
		if (slug == ".well-known/appspecific/com.chrome.devtools.json")
			return Results.NotFound();

		var generator = holder.Generator;

		// Check if the original request is asking for LLM-rendered markdown
		var requestLlmMarkdown = slug.EndsWith(".md");

		// If requesting .md output, remove the .md extension to find the source file
		if (requestLlmMarkdown)
			slug = slug[..^3]; // Remove ".md" extension

		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			slug = slug.Replace('/', Path.DirectorySeparatorChar);

		slug = slug.TrimEnd('/');
		// Path.GetExtension treats version segments like "8.19" as having extension ".19".
		// Only treat the slug as a bare file path when the extension is a known document type.
		var slugExt = Path.GetExtension(slug);
		var hasKnownExtension =
			slugExt is ".md" or ".html" or ".json" or ".js" or ".css" or ".svg" or ".png" or ".jpg" or ".jpeg" or ".gif" or ".ico" or ".webp";
		var s = !hasKnownExtension ? Path.Join(slug, "index.md") : slug;
		var fp = new FilePath(s, generator.DocumentationSet.SourceDirectory);

		if (!generator.DocumentationSet.Files.TryGetValue(fp, out var documentationFile))
		{
			s = !hasKnownExtension ? slug + ".md" : s.Replace($"{Path.DirectorySeparatorChar}index.md", ".md");
			fp = new FilePath(s, generator.DocumentationSet.SourceDirectory);
			if (!generator.DocumentationSet.Files.TryGetValue(fp, out documentationFile))
			{
				foreach (var extension in holder.Generator.DocumentationSet.EnabledExtensions)
				{
					if (extension.TryGetDocumentationFileBySlug(generator.DocumentationSet, slug, out documentationFile))
						break;
				}
			}
		}

		switch (documentationFile)
		{
			case MarkdownFile markdown:
				if (requestLlmMarkdown)
				{
					// Render using LLM pipeline for CommonMark output
					var llmRendered = await generator.RenderLlmMarkdown(markdown, ctx);
					return Results.Content(llmRendered, "text/markdown; charset=utf-8");
				}

				// Regular HTML rendering
				var rendered = await generator.RenderLayout(markdown, ctx);
				return LiveReloadHtml(rendered.Html);

			case ImageFile image:
				return Results.File(image.SourceFile.FullName, image.MimeType);
			default:
				if (s == "index.md")
					return Results.Redirect(generator.DocumentationSet.Navigation.Url);

				// Serve static output assets (e.g. Mermaid SVG files written alongside HTML).
				var ext = Path.GetExtension(slug);
				if (ext is ".svg" or ".png" or ".jpg" or ".jpeg" or ".gif" or ".ico" or ".webp")
				{
					var outputPath = Path.Combine(generator.DocumentationSet.Context.OutputDirectory.FullName, slug);
					var outputFile = writeFs.FileInfo.New(outputPath);
					if (outputFile.Exists)
					{
						var mimeType = ext switch
						{
							".svg" => "image/svg+xml",
							".png" => "image/png",
							".jpg" or ".jpeg" => "image/jpeg",
							".gif" => "image/gif",
							".ico" => "image/x-icon",
							".webp" => "image/webp",
							_ => "application/octet-stream"
						};
						var bytes = await writeFs.File.ReadAllBytesAsync(outputPath, ctx);
						return Results.Bytes(bytes, mimeType);
					}
				}

				var fp404 = new FilePath("404.md", generator.DocumentationSet.SourceDirectory);
				if (!generator.DocumentationSet.Files.TryGetValue(fp404, out var notFoundDocumentationFile))
					return Results.NotFound();

				if (Path.GetExtension(s) is "" or not ".md")
					return Results.NotFound();

				var renderedNotFound = await generator.RenderLayout((notFoundDocumentationFile as MarkdownFile)!, ctx);
				return Results.Content(renderedNotFound.Html, "text/html", null, (int)HttpStatusCode.NotFound);
		}
	}

	// The living design-system guide. It renders the same Razor components as the site, so it is a dev-server route regardless of feature flags.
	private void MapStyleGuide()
	{
		MarkdownComponentSections.Register();
		var hashes = new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(Context));

		string StaticUrl(string path) => hashes.GetUrl(path, string.Empty);

		async Task<IResult> Serve(string? page, Cancel ctx)
		{
			var html = await StyleGuideCatalog.RenderAsync(page, StaticUrl, ctx);
			return html is null ? Results.NotFound() : LiveReloadHtml(html);
		}

		// The previews of the isolated and assembler builds, then Codex, then the API, ask in turn which of them has the id.
		async Task<string?> RenderPreviewAsync(PreviewRequest request, Cancel ctx)
		{
			var provider = new EmbeddedOrPhysicalFileProvider(Context);
			return await StyleGuidePreviews.RenderAsync(request, Context, ctx)
				?? await CodexStyleGuidePreviews.RenderAsync(request, Context, provider, ctx)
				?? await ApiStyleGuidePreviews.RenderAsync(request, Context, provider, ctx);
		}

		_ = _webApplication.MapGet($"{LayoutSamples.Route}/{{name}}", async (string name, Cancel ctx) =>
		{
			var html = await LayoutSamples.RenderAsync(name, StaticUrl, ctx);
			return html is null ? Results.NotFound() : LiveReloadHtml(html);
		});

		_ = _webApplication.MapGet($"{StyleGuideCatalog.Route}/download.zip", async (Cancel ctx) =>
		{
			var provider = new EmbeddedOrPhysicalFileProvider(Context);
			var zip = await StyleGuideExport.BuildZipAsync(provider, async id => await RenderPreviewAsync(id, ctx), ctx);
			return Results.File(zip, "application/zip", "style-guide.zip");
		});
		_ = _webApplication.MapGet($"{StyleGuidePreviewCatalog.Route}/{{id}}", async (string id, string? flags, Cancel ctx) =>
		{
			var html = await RenderPreviewAsync(new PreviewRequest(id, UiStateCatalog.NavigationPreviewOn(flags)), ctx);
			return html is null ? Results.NotFound() : LiveReloadHtml(html);
		});
		// Every state has an address here, with the design system on, or off with ?flags=off.
		_ = _webApplication.MapGet($"{UiStateCatalog.Route}/{{**id}}", async (string id, string? flags, Cancel ctx) =>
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
			return html is null ? Results.NotFound() : LiveReloadHtml(html);
		});
		_ = _webApplication.MapGet(StyleGuideCatalog.Route, (Cancel ctx) => Serve(null, ctx));
		_ = _webApplication.MapGet($"{StyleGuideCatalog.Route}/{{**page}}", (string? page, Cancel ctx) => Serve(page, ctx));
	}

	internal static IResult LiveReloadHtml(string content, Encoding? encoding = null, int? statusCode = null)
	{
		if (LiveReloadConfiguration.Current.LiveReloadEnabled)
		{
			var scriptUrl = LiveReloadConfiguration.Current.LiveReloadScriptUrl;
			content +=
				$$"""

				<script>
				(function () {
					function inject() {
						var s = document.createElement('script');
						s.src = '{{scriptUrl}}';
						document.head.appendChild(s);
					}
					if (document.readyState === 'complete') setTimeout(inject, 0);
					else window.addEventListener('load', function () { setTimeout(inject, 0); });
				})();
				</script>
				""";
		}

		return Results.Content(content, "text/html", encoding, statusCode);
	}
}
