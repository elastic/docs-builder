// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Documentation.Fake;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;
using Nullean.Snapshots.Html;
using Nullean.Snapshots.Json;

namespace Elastic.Documentation.Fake.Tests;

/// <summary>
/// The sites a fake world builds, written to a folder and served over HTTP, compared with verified snapshots: what each site
/// holds, and the pages a browser would get for the interesting layouts.
/// </summary>
[NotInParallel]
public class FakeSnapshotTests
{
	private static readonly FakeOptions Options = FakeOptions.Default with { Size = WorldSize.Small, Seed = 4 };

	private static readonly Lazy<Task<IReadOnlyList<FakeSite>>> Sites = new(async () =>
	{
		var sites = new List<FakeSite>();
		foreach (var kind in FakeSites.Kinds)
			sites.Add(await FakeSites.BuildAsync(kind, Options, CancellationToken.None));
		return sites;
	});

	private static int FreePort()
	{
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint)listener.LocalEndpoint).Port;
	}

	private static async Task<string> GetHtmlAsync(string kind, string path)
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var site = (await Sites.Value).Single(s => s.Kind == kind);
		var port = FreePort();
		var app = new MemorySiteHost(port, () => site).Build();
		await app.StartAsync(ct);
		try
		{
			using var http = new HttpClient();
			var response = await http.GetAsync($"http://localhost:{port}{path}", ct);
			response.StatusCode.Should().Be(HttpStatusCode.OK, path);
			response.Content.Headers.ContentType!.MediaType.Should().Be("text/html", path);
			return await response.Content.ReadAsStringAsync(ct);
		}
		finally
		{
			await app.StopAsync(ct);
			await app.DisposeAsync();
		}
	}

	[Test]
	public async Task Manifest_OfASmallWorld_SaysWhatEverySiteHolds()
	{
		var sites = await Sites.Value;
		var fileSystem = new MockFileSystem();

		var manifest = SiteSnapshot.Write(fileSystem, "/out", Options, sites);

		foreach (var site in sites)
			fileSystem
				.File
				.Exists(
					$"/out/{site.Kind}/{site.Files.First(f => (f.EndsWith(".json", StringComparison.Ordinal) || f.EndsWith(".html", StringComparison.Ordinal)) && !f.Contains("_static", StringComparison.Ordinal))}"
				)
				.Should()
				.BeTrue(site.Kind);
		fileSystem.File.ReadAllText("/out/manifest.json").Should().Be(SiteSnapshot.ToJson(manifest) + "\n");
		// the frontend bundle is not part of the world: its files change with the bundle and not with the seed
		var world = manifest with { Sites = [.. manifest.Sites.Select(s => s with { Files = 0, Assets = 0 })] };
		SiteSnapshot.ToJson(world).Should().MatchSnapshot("json");
	}

	private static string FirstDifference(string? first, string? second)
	{
		if (first is null || second is null)
			return "not a page";
		var a = first.Split('\n');
		var b = second.Split('\n');
		var differing = Enumerable
			.Range(0, Math.Max(a.Length, b.Length))
			.Where(i => (i < a.Length ? a[i] : "<end>") != (i < b.Length ? b[i] : "<end>"))
			.ToArray();
		if (differing.Length == 0)
			return "equal text";
		return $"{differing.Length} differing lines of {a.Length}:\n"
			+ string.Join(
				"\n",
				differing.Take(8).Select(
					i => $"line {i}:\n  first:  {(i < a.Length ? a[i] : "<end>")}\n  second: {(i < b.Length ? b[i] : "<end>")}"
				)
			);
	}

	[Test]
	public async Task Write_OfTheSameWorldBuiltTwice_GivesTheSameFiles()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var written = new List<IReadOnlyDictionary<string, string>>();
		var texts = new List<IReadOnlyDictionary<string, string>>();
		for (var run = 0; run < 2; run++)
		{
			var sites = new List<FakeSite>();
			foreach (var kind in new[] { "assembler", "isolated" })
				sites.Add(await FakeSites.BuildAsync(kind, Options, ct));
			var fileSystem = new MockFileSystem();
			_ = SiteSnapshot.Write(fileSystem, "/out", Options, sites);
			texts.Add(
				fileSystem
					.AllFiles
					.Where(f => f.EndsWith("index.html", StringComparison.Ordinal))
					.ToDictionary(f => f, f => fileSystem.File.ReadAllText(f))
			);
			written.Add(
				fileSystem
					.AllFiles
					.Where(f => !f.Contains("/_static/", StringComparison.Ordinal))
					.ToDictionary(
						f => f,
						f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fileSystem.File.ReadAllBytes(f)))
					)
			);
		}

		written[0]
			.Where(f => written[1].GetValueOrDefault(f.Key) != f.Value)
			.Select(f => f.Key + "\n" + FirstDifference(texts[0].GetValueOrDefault(f.Key), texts[1].GetValueOrDefault(f.Key)))
			.Should()
			.BeEmpty("a build's time and search index hashes stay out of the folder");
		written[0].Keys.Should().BeEquivalentTo(written[1].Keys);
		written[0]
			.Keys
			.Should()
			.NotContain(k => k.EndsWith(".doc.state", StringComparison.Ordinal) || k.EndsWith("llm.zip", StringComparison.Ordinal));
	}

	[Test]
	public async Task Write_ASecondTime_ReplacesWhatTheFirstLeft()
	{
		var site = (await Sites.Value).Single(s => s.Kind == "changelog");
		var fileSystem = new MockFileSystem();
		fileSystem.AddFile("/out/stale.txt", new MockFileData("old"));

		_ = SiteSnapshot.Write(fileSystem, "/out", Options, [site]);

		fileSystem.File.Exists("/out/stale.txt").Should().BeFalse();
		fileSystem.File.Exists("/out/manifest.json").Should().BeTrue();
	}

	[Test]
	public async Task Http_HomePageOfTheAssembler_IsInTheLandingLayout() =>
		(await GetHtmlAsync("assembler", "/docs/")).Should().MatchHtmlSnapshot(DocsHtml.Body().Select("section#hero"));

	[Test]
	public async Task Http_ApiLandingPage_ListsTheGroupsOfTheGeneratedApi() =>
		(await GetHtmlAsync("assembler", "/docs/api/elasticsearch/")).Should().MatchHtmlSnapshot(DocsHtml.Section());

	[Test]
	public async Task Http_PageWithPiecesOfTheSyntaxGuide_RendersThem()
	{
		var world = FakeSites.WorldOf("assembler", Options);
		var page = world
			.Content
			.Repositories
			.SelectMany(
				r => world
					.Content
					.FilesOf(r)
					.Where(f => f.Key.EndsWith(".md", StringComparison.Ordinal))
					.Select(f => (Repository: r, f.Key, f.Value))
			)
			.First(p => p.Value.Contains(":::{dropdown}", StringComparison.Ordinal) && p.Key != "index.md");

		(await GetHtmlAsync("assembler", $"/docs/{world.Content.UrlPaths[page.Repository]}/{page.Key[..^3]}/")).Should().MatchHtmlSnapshot(
			DocsHtml.Section()
		);
	}

	[Test]
	public async Task Http_LandingHost_ReportsTheRebuildAndServesTheGuides()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var port = FreePort();
		using var session = new FakeSession(port);
		var app = new LandingHost(session).BuildLanding();
		await app.StartAsync(ct);
		try
		{
			using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

			var started = await http.PostAsync("/rebuild?size=Small&seed=2&api=on", null, ct);
			started.StatusCode.Should().Be(HttpStatusCode.Accepted);
			var states = new List<string>();
			while (!ct.IsCancellationRequested)
			{
				var status = await http.GetStringAsync("/status", ct);
				states.Add(
					string.Join(
						", ",
						System
							.Text
							.Json
							.JsonDocument
							.Parse(status)
							.RootElement
							.GetProperty("sites")
							.EnumerateArray()
							.Select(s => $"{s.GetProperty("kind").GetString()}: {s.GetProperty("state").GetString()}")
					)
				);
				if (!status.Contains("\"building\":true", StringComparison.Ordinal))
					break;
				await Task.Delay(50, ct);
			}

			states[^1].Should().MatchInlineSnapshot("assembler: Built, codex: Built, isolated: Built, changelog: Built");
			(await http.GetStringAsync("/", ct)).Should().MatchHtmlSnapshot(
				new HtmlSnapshotOptions().Select("form#options").RemoveAttributes("id", "for", "name", "aria-describedby")
			);
			(await http.GetAsync("/style-guide", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
		}
		finally
		{
			await app.StopAsync(ct);
			await app.DisposeAsync();
		}
	}
}
