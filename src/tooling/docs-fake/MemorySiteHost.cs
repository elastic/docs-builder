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
		_ = app.MapGet("/{**path}", (string? path) => Serve(path ?? string.Empty));
		return app;
	}

	public async Task RunAsync(Cancel ct) => await Build().RunAsync(ct);

	private IResult Serve(string path)
	{
		if (site() is not { } current)
			return Results.Text("The site is being built. Reload in a moment.", statusCode: StatusCodes.Status503ServiceUnavailable);
		var trimmed = path.Trim('/');
		foreach (var candidate in Candidates(trimmed))
			if (current.Read(candidate) is { } bytes)
				return Results.Bytes(Localize(current, candidate, bytes), ContentTypeOf(candidate));
		return trimmed.Length == 0 && current.StartPath != "/" ? Results.Redirect(current.StartPath) : Results.NotFound();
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
