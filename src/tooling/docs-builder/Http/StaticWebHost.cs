// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
#if DEBUG
using Elastic.Documentation.Api;
using Elastic.Documentation.Api.PageFeedback;
#endif
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Http;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Westwind.AspNetCore.LiveReload;

namespace Documentation.Builder.Http;

public class StaticWebHost
{
	public WebApplication WebApplication { get; }
	private readonly string _contentRoot;
	private readonly bool _watch;

	/// <param name="port">Port to listen on.</param>
	/// <param name="path">Directory to serve. Defaults to the assembler output.</param>
	/// <param name="watch">Inject the live reload client so open pages refresh when this host restarts after a rebuild.</param>
	public StaticWebHost(int port, string? path, bool watch = false)
	{
		_watch = watch;
		_contentRoot = path ?? Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly");
		var fs = CheckoutsFileSystem.FromWorkingDirectory();
		var dir = fs.DirectoryInfo.New(_contentRoot);
		if (!dir.Exists)
			throw new Exception($"Can not serve empty directory: {_contentRoot}");
		if (!dir.IsSubPathOf(fs.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName)))
			throw new Exception($"Can not serve directory outside of: {Paths.WorkingDirectoryRoot.FullName}");

		var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = _contentRoot });

		_ = builder.AddDocumentationServiceDefaults();
#if DEBUG
		builder.Services.AddElasticDocsApiServices("dev");
		builder.Services.Replace(ServiceDescriptor.Singleton<IPageFeedbackService, DebugPageFeedbackService>());
		builder.Services.Replace(ServiceDescriptor.Singleton<IPublishedPages, DebugPublishedPages>());
#endif

		_ = builder
			.Logging
			.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Error)
			.AddFilter("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogLevel.Error)
			.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
		if (watch)
		{
			_ = builder.Services.AddAotLiveReload(s =>
			{
				// A rebuild replaces the whole output tree and restarts this host, so nothing needs file watching.
				// Point the monitor at an empty folder instead of the (very large) output directory.
				s.FolderToMonitor = Directory.CreateDirectory(Path.Join(Path.GetTempPath(), "docs-builder-livereload")).FullName;
				s.ClientFileExtensions = ".none";
			});
		}

		var bindAddress = Environment.GetEnvironmentVariable("DOCS_BUILDER_BIND_ADDRESS") ?? "localhost";
		_ = builder.WebHost.UseUrls($"http://{bindAddress}:{port}");

		WebApplication = builder.Build();
		SetUpRoutes();
	}

	public async Task RunAsync(Cancel ctx) => await WebApplication.RunAsync(ctx);

	public async Task StopAsync(Cancel ctx) => await WebApplication.StopAsync(ctx);

	private void SetUpRoutes()
	{
		if (_watch)
			_ = WebApplication.UseLiveReloadWithManualScriptInjection(WebApplication.Lifetime);

		_ = WebApplication.Use(async (context, next) =>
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
		});
		_ = WebApplication
			.UseDeveloperExceptionPage(new DeveloperExceptionPageOptions())
			.Use(async (context, next) =>
			{
				context.Response.OnStarting(() =>
				{
					var type = context.Response.ContentType;
					if (type?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
						context.Response.Headers.CacheControl = "no-store";
					return Task.CompletedTask;
				});
				await next();
			})
			.UseRouting();

		_ = WebApplication.MapGet("/", ServeRootIndex);

		_ = WebApplication.MapGet("{**slug}", ServeDocumentationFile);

#if DEBUG
		var apiV1 = WebApplication.MapGroup($"{SystemEnvironmentVariables.Instance.ApiPrefix}/v1");
		apiV1.MapElasticDocsApiEndpoints();
#endif

	}

	private async Task<IResult> ServeRootIndex(Cancel ctx)
	{
		var indexPath = Path.Join(_contentRoot, "index.html");
		var fileInfo = new FileInfo(indexPath);
		if (fileInfo.Exists)
			return await ServeFile(fileInfo, "text/html", ctx);

		// Fall back to redirect for backward compatibility with assemblies that don't have a root index.html
		// TODO: Integration tests are failing without this. Adapt this when codex is actually in use.
		return Results.Redirect("docs");
	}

	private async Task<IResult> ServeFile(FileInfo file, string mimetype, Cancel ctx)
	{
		if (!_watch || mimetype != "text/html")
			return Results.File(file.FullName, mimetype);

		var html = await File.ReadAllTextAsync(file.FullName, ctx);
		return DocumentationWebHost.LiveReloadHtml(html);
	}

	private async Task<IResult> ServeDocumentationFile(string slug, HttpContext http, Cancel ctx)
	{
		// from the injected top level navigation which expects us to run on elastic.co
		if (slug.StartsWith("static-res/"))
			return Results.NotFound();

		var contentRoot = Path.GetFullPath(_contentRoot);
		var localPath = Path.GetFullPath(Path.Join(contentRoot, slug.Replace('/', Path.DirectorySeparatorChar)));
		if (!localPath.StartsWith(contentRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
			return Results.NotFound();
		var fileInfo = new FileInfo(localPath);
		var directoryInfo = new DirectoryInfo(localPath);
		if (directoryInfo.Exists)
		{
			if (MarkdownAccept.PrefersMarkdown(http.Request.Headers.Accept))
			{
				var markdownPath = ApiMarkdownRequest.SiblingOfDirectory(directoryInfo.FullName);
				if (
					markdownPath.StartsWith(contentRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
					&& File.Exists(markdownPath)
				)
					return Results.File(markdownPath, "text/markdown; charset=utf-8");
			}

			fileInfo = new FileInfo(Path.Join(directoryInfo.FullName, "index.html"));
		}

		if (fileInfo.Exists)
		{
			var mimetype = fileInfo.Extension switch
			{
				".js" => "text/javascript",
				".css" => "text/css",
				".png" => "image/png",
				".jpg" => "image/jpeg",
				".gif" => "image/gif",
				".svg" => "image/svg+xml",
				".ico" => "image/x-icon",
				".json" => "application/json",
				".map" => "application/json",
				".txt" => "text/plain",
				".xml" => "text/xml",
				".yml" or ".yaml" => "text/plain; charset=utf-8",
				".md" => "text/markdown; charset=utf-8",
				_ => "text/html"
			};
			return await ServeFile(fileInfo, mimetype, ctx);
		}

		return Results.NotFound();
	}
}
