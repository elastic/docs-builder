// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Documentation.Builder.Http;

/// <summary>Serves a fixed set of text files by path, as the release notes CDN does: anything else is a 404.</summary>
internal sealed class FakeCdnHost(int port, IReadOnlyDictionary<string, string> files)
{
	public async Task RunAsync(Cancel ctx)
	{
		var builder = WebApplication.CreateSlimBuilder();
		_ = builder.WebHost.UseUrls($"http://localhost:{port}");
		_ = builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
		var app = builder.Build();
		_ = app.MapGet(
			"/{**path}",
			(string? path) => files.TryGetValue($"/{path}", out var content) ? Results.Text(content) : Results.NotFound()
		);
		await app.RunAsync(ctx);
	}
}
