// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Fakes;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.Hosting;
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
		var landing = BuildLanding();
		var sites = FakeSites.Kinds.Select(kind => new MemorySiteHost(session.PortOf(kind), () => session.SiteOf(kind)).Build()).ToArray();
		logger.LogInformation("Fake sites on http://localhost:{Port}", session.BasePort);
		foreach (var kind in FakeSites.Kinds)
			logger.LogInformation("  {Kind}: http://localhost:{Port}", kind, session.PortOf(kind));
		await Task.WhenAll([landing.RunAsync(ct), .. sites.Select(s => s.RunAsync(ct))]);
	}

	private WebApplication BuildLanding()
	{
		var builder = WebApplication.CreateSlimBuilder();
		_ = builder.WebHost.UseUrls($"http://localhost:{session.BasePort}");
		_ = builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
		var app = builder.Build();
		var context = FakeBuildContext.Create();
		_ = app.UseStaticFiles(new StaticFileOptions
		{
			FileProvider = new EmbeddedOrPhysicalFileProvider(context),
			RequestPath = "/_static"
		});
		_ = app.MapGet("/", async () => Results.Content(await LandingPage.RenderAsync(session), "text/html; charset=utf-8"));
		_ = app.MapGet("/cards", async () => Results.Content(await LandingPage.RenderCardsAsync(session), "text/html; charset=utf-8"));
		_ = app.MapGet("/status", () => Results.Json(LandingPage.StatusOf(session), FakeJsonContext.Default.StatusResponse));
		// POST starts the rebuild and answers at once, for the page that polls; GET does the same and goes back, for a browser without script
		_ = app.MapMethods("/rebuild", ["GET", "POST"], (HttpContext http) =>
		{
			var query = http.Request.Query;
			_ = session.StartRebuild(FakeOptions.FromQuery(name => query[name].ToString(), session.Options));
			return http.Request.Method == "POST" ? Results.Accepted() : Results.Redirect("/");
		});
		app.MapStyleGuide(context);
		return app;
	}
}
