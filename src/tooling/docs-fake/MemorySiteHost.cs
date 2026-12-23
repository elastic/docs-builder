// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Documentation.Fake;

/// <summary>Serves a fake site from memory on one port: a folder URL gives its <c>index.html</c>, and the site can be replaced while it runs.</summary>
public sealed class MemorySiteHost(int port, Func<FakeSite?> site)
{
	private static readonly FileExtensionContentTypeProvider ContentTypes = new();

	public WebApplication Build()
	{
		var builder = WebApplication.CreateSlimBuilder();
		_ = builder.WebHost.UseUrls($"http://localhost:{port}");
		_ = builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
		var app = builder.Build();
		_ = app.MapGet(
			"/docs/_api/v1/navigation-search",
			(HttpRequest request) => site() is { } current ? FakeNavigationSearch.Handle(current, request.Query) : Results.StatusCode(503)
		);
		_ = app.MapGet(
			"/api/v1/navigation-search",
			(HttpRequest request) => site() is { } current ? FakeNavigationSearch.Handle(current, request.Query) : Results.StatusCode(503)
		);
		_ = app.MapGet("/search/{**path}", async (string path, Cancel ct) => await ElasticSearchAsset(path, ct));
		_ = app.MapGet("/{**path}", (string? path) => Serve(path ?? string.Empty));
		return app;
	}

	public async Task RunAsync(Cancel ct) => await Build().RunAsync(ct);

	// The website search script is an ES module on elastic.co, which sends no CORS headers, so a page on localhost cannot import it
	// there. It and the chunks it imports are fetched from elastic.co once and served from here.
	private static readonly HttpClient Elastic = CreateElasticClient();

	private static HttpClient CreateElasticClient()
	{
		var client = new HttpClient { BaseAddress = new Uri("https://www.elastic.co/search/") };
		client.DefaultRequestHeaders.UserAgent.ParseAdd("docs-fake");
		return client;
	}
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (byte[] Bytes, string Type)> SearchAssets = new();

	private static async Task<IResult> ElasticSearchAsset(string path, Cancel ct)
	{
		if (path.Contains("..", StringComparison.Ordinal))
			return Results.NotFound();
		if (!SearchAssets.TryGetValue(path, out var asset))
		{
			using var response = await Elastic.GetAsync(path, ct);
			if (!response.IsSuccessStatusCode)
				return Results.NotFound();
			asset =
				(await response.Content.ReadAsByteArrayAsync(ct), response.Content.Headers.ContentType?.ToString() ??
					"application/javascript");
			SearchAssets[path] = asset;
		}
		return Results.Bytes(asset.Bytes, asset.Type);
	}

	private IResult Serve(string path)
	{
		if (site() is not { } current)
			return Results.Text("The site is being built. Reload in a moment.", statusCode: StatusCodes.Status503ServiceUnavailable);
		var trimmed = path.Trim('/');
		if (MastheadFont(current, trimmed) is { } font)
			return Results.Bytes(font, "font/woff2");
		foreach (var candidate in Candidates(trimmed))
			if (current.Read(candidate) is { } bytes)
				return Results.Bytes(Localize(current, candidate, bytes), ContentTypeOf(candidate));
		return trimmed.Length == 0 && current.StartPath != "/" ? Results.Redirect(current.StartPath) : Results.NotFound();
	}

	// The elastic.co masthead declares its MierB faces with root-relative /static-res/fonts URLs, which only elastic.co serves; the site
	// bundles the same family, so the masthead renders in its own font here. The ExtraBold face is not bundled and takes Bold.
	private static byte[]? MastheadFont(FakeSite site, string path)
	{
		const string prefix = "static-res/fonts/MierB-";
		if (!path.StartsWith(prefix, StringComparison.Ordinal) || !path.EndsWith(".woff2", StringComparison.Ordinal))
			return null;
		var weight = path[prefix.Length..^".woff2".Length];
		if (weight == "ExtraBold")
			weight = "Bold";
		var file = site.Files.FirstOrDefault(
			f => f.Contains($"asset-MierB-{weight}-", StringComparison.Ordinal) && f.EndsWith(".woff2", StringComparison.Ordinal)
		);
		return file is null ? null : site.Read(file);
	}

	// The assembled site links its pages by the production address, so a click would leave for elastic.co.
	private static byte[] Localize(FakeSite site, string file, byte[] bytes)
	{
		if (site.Kind != "assembler" || !file.EndsWith(".html", StringComparison.Ordinal))
			return bytes;
		var html = Encoding.UTF8.GetString(bytes);
		return Encoding.UTF8.GetBytes(html.Replace("href=\"https://www.elastic.co/docs", "href=\"/docs", StringComparison.Ordinal));
	}

	private static IEnumerable<string> Candidates(string path)
	{
		yield return path;
		yield return path.Length == 0 ? "index.html" : $"{path}/index.html";
	}

	private static string ContentTypeOf(string file) =>
		file.EndsWith(".yaml", StringComparison.Ordinal)
			? "text/plain"
			: ContentTypes.TryGetContentType(file, out var type) ? type : "application/octet-stream";
}
