// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Documentation.Fake;

/// <summary>The landing page, and one host for each fake site, until stopped.</summary>
public sealed class LandingHost(FakeSession session)
{
	public async Task RunAsync(ILogger logger, Cancel ct)
	{
		var landing = BuildLanding(ct);
		var sites = FakeSites.Kinds.Select(kind => new MemorySiteHost(session.PortOf(kind), () => session.SiteOf(kind)).Build()).ToArray();
		logger.LogInformation("Fake sites on http://localhost:{Port}", session.BasePort);
		foreach (var kind in FakeSites.Kinds)
			logger.LogInformation("  {Kind}: http://localhost:{Port}", kind, session.PortOf(kind));
		await Task.WhenAll([landing.RunAsync(ct), .. sites.Select(s => s.RunAsync(ct))]);
	}

	private WebApplication BuildLanding(Cancel ct)
	{
		var builder = WebApplication.CreateSlimBuilder();
		_ = builder.WebHost.UseUrls($"http://localhost:{session.BasePort}");
		_ = builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
		var app = builder.Build();
		_ = app.MapGet("/", () => Results.Content(LandingPage.Render(session), "text/html"));
		_ = app.MapGet("/rebuild", async (HttpContext http) =>
		{
			var query = http.Request.Query;
			await session.RebuildAsync(FakeOptions.FromQuery(name => query[name].ToString(), session.Options), ct);
			return Results.Redirect("/");
		});
		return app;
	}
}
