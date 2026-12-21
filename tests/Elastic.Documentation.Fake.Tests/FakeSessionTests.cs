// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Documentation.Fake;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Fake.Tests;

/// <summary>The landing page, its form and the hosts of the fake sites, against sites built in memory.</summary>
public class FakeSessionTests
{
	private static readonly FakeOptions Small = FakeOptions.Default with { Size = WorldSize.Small };

	private static int FreePort()
	{
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint)listener.LocalEndpoint).Port;
	}

	[Test]
	public void FromQuery_OfAForm_ReadsEveryChoiceAndTakesTheFallbackForWhatIsMissing()
	{
		var form = new Dictionary<string, string>
		{
			["size"] = "Large",
			["seed"] = "9",
			["links"] = "Hub",
			["navigation"] = "Deep",
			["versioned"] = "on",
			["broken"] = "MissingAnchor",
			["syntax"] = "All",
			["api"] = "on",
			["randomVersions"] = "on",
			["layouts"] = "on"
		};

		FakeOptions
			.FromQuery(name => form.GetValueOrDefault(name), FakeOptions.Default)
			.Should()
			.Be(
				new FakeOptions(
					WorldSize.Large,
					9,
					LinksChoice.Hub,
					NavigationChoice.Deep,
					true,
					BrokenChoice.MissingAnchor,
					false,
					SyntaxMode.All
				)
			);
		FakeOptions
			.FromQuery(_ => null, Small)
			.Should()
			.Be(Small with { Versioned = false, Api = false, RandomVersions = false, Layouts = false });
		FakeOptions.FromQuery(name => name == "links" ? "nonsense" : null, Small).Links.Should().Be(Small.Links);
	}

	[Test]
	public async Task Build_OfEachKind_GivesASiteWithFilesAndItsStartPage()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		foreach (var kind in FakeSites.Kinds)
		{
			var site = await FakeSites.BuildAsync(kind, Small, ct);

			site.Errors.Should().BeEmpty(kind);
			site.Files.Should().NotBeEmpty(kind);
			var start = site.StartPath == "/" ? "index.html" : site.StartPath.Trim('/');
			(site.Read(start) ?? site.Read($"{start}/index.html")).Should().NotBeNull($"{kind} {site.StartPath}");
		}
	}

	[Test]
	public async Task Rebuild_WithAFault_ShowsItsErrorOnTheLandingPageAndWithoutOneShowsNone()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		using var session = new FakeSession(4000);

		await session.RebuildAsync(Small with { Broken = BrokenChoice.BadRedirect }, ct);
		var broken = await LandingPage.RenderAsync(session);
		await session.RebuildAsync(Small, ct);
		var clean = await LandingPage.RenderAsync(session);

		broken.Should().Contain("nowhere.md").And.Contain("class=\"error\"");
		clean.Should().NotContain("class=\"error\"");
		clean.Should().Contain("http://localhost:4001/docs/").And.Contain("http://localhost:4002/").And.Contain("http://localhost:4003/");
		session.PortOf("changelog").Should().Be(4004);
	}

	[Test]
	public async Task MemorySiteHost_ServesFilesFolderIndexesAndTheStartPageFromMemory()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var site = await FakeSites.BuildAsync("isolated", Small, ct);
		var port = FreePort();
		var app = new MemorySiteHost(port, () => site).Build();
		await app.StartAsync(ct);
		try
		{
			using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

			(await http.GetAsync("/", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
			var page = await http.GetAsync("/page-01/", ct);
			page.StatusCode.Should().Be(HttpStatusCode.OK);
			page.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
			(await http.GetAsync("/no-such-page/", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
		}
		finally
		{
			await app.StopAsync(ct);
			await app.DisposeAsync();
		}
	}

	[Test]
	public async Task MemorySiteHost_BeforeASiteIsBuilt_AnswersServiceUnavailable()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var port = FreePort();
		var app = new MemorySiteHost(port, () => null).Build();
		await app.StartAsync(ct);
		try
		{
			using var http = new HttpClient();

			(await http.GetAsync($"http://localhost:{port}/", ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
		}
		finally
		{
			await app.StopAsync(ct);
			await app.DisposeAsync();
		}
	}

	[Test]
	public async Task MemorySiteHost_ServingTheAssembler_KeepsItsLinksOnThePortAndStylesTheCodexFromTheRoot()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var assembler = await FakeSites.BuildAsync("assembler", Small, ct);
		var codex = await FakeSites.BuildAsync("codex", Small, ct);
		var assemblerHost = new MemorySiteHost(FreePort(), () => assembler);
		var codexHost = new MemorySiteHost(FreePort(), () => codex);
		var assemblerApp = assemblerHost.Build();
		var codexApp = codexHost.Build();
		await assemblerApp.StartAsync(ct);
		await codexApp.StartAsync(ct);
		try
		{
			using var http = new HttpClient();
			var home = await http.GetStringAsync(assemblerApp.Urls.First() + "/docs/", ct);
			home.Should().Contain("<a href=\"/docs/get-started\"").And.NotContain("<a href=\"https://www.elastic.co/docs");
			var codexHome = await http.GetStringAsync(codexApp.Urls.First() + "/", ct);
			codexHome.Should().Contain("/_static/codex.css");
			(await http.GetAsync(codexApp.Urls.First() + "/_static/codex.css", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
		}
		finally
		{
			await assemblerApp.StopAsync(ct);
			await codexApp.StopAsync(ct);
			await assemblerApp.DisposeAsync();
			await codexApp.DisposeAsync();
		}
	}

	[Test]
	public async Task Options_WithThePreviewChosen_PutTheFlagInTheAssemblerConfigurationAndOnTheForm()
	{
		var options = FakeOptions.FromQuery(name => name == "preview" ? "on" : null, Small);

		options.NavigationPreview.Should().BeTrue();
		options.Build(crossLinks: true).Content.AssemblerYaml.Should().Contain("navigation-preview: true");
		Small.Build(crossLinks: true).Content.AssemblerYaml.Should().NotContain("navigation-preview");
		(await LandingPage.RenderAsync(new FakeSession(4100))).Should().NotContain("name=\"preview\" type=\"checkbox\" checked");
	}

	[Test]
	public async Task StartRebuild_ReturnsAtOnceAndEverySiteMovesFromQueuedThroughToBuilt()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		using var session = new FakeSession(4200);

		var running = session.StartRebuild(Small);
		var during = session.Statuses.Select(s => s.State).ToArray();
		session.Building.Should().BeTrue();
		during.Should().OnlyContain(s => s == SiteState.Queued || s == SiteState.Building);

		await running.WaitAsync(ct);

		session.Building.Should().BeFalse();
		session.Statuses.Should().OnlyContain(s => s.State == SiteState.Built && s.Files > 0);
		LandingPage.StatusOf(session).Sites.Should().OnlyContain(s => s.State == "Built");
	}

	[Test]
	public async Task StartRebuild_WhileOneRuns_CancelsItAndTheLastOptionsWin()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		using var session = new FakeSession(4300);

		_ = session.StartRebuild(Small with { Seed = 1 });
		await session.StartRebuild(Small with { Seed = 2 }).WaitAsync(ct);

		session.Options.Seed.Should().Be(2);
		session.Statuses.Should().OnlyContain(s => s.State == SiteState.Built);
	}

	[Test]
	public async Task Cards_OfABuiltSession_ShowOneCardForEachSiteWithItsStatus()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		using var session = new FakeSession(4400);
		await session.RebuildAsync(Small, ct);

		var cards = await LandingPage.RenderCardsAsync(session);

		cards.Should().Contain("data-state=\"Built\"");
		cards.Split("class=\"landing-card\"").Length.Should().Be(FakeSites.Kinds.Length + 1);
		cards.Should().Contain("http://localhost:4401/docs/");
	}
}
