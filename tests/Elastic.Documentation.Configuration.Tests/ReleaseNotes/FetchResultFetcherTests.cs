// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Net;
using AwesomeAssertions;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Configuration.Tests.ReleaseNotes;

/// <summary>What each converted CDN fetcher answers for a 200, a 404, a 500, a timeout, a body it cannot read and a cancelled caller. Fakes only: no request leaves the process.</summary>
public class FetchResultFetcherTests
{
	private static readonly Uri BaseUri = new("https://cdn.example");

	// language=yaml
	private const string Bundle =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		entries:
		  - type: enhancement
		    title: Sample enhancement
		""";

	private static Cancel Ctx => TestContext.Current!.Execution.CancellationToken;

	private static string RegistryFor(string product) =>
		$$"""{ "schema_version": 1, "product": "{{product}}", "bundles": [ { "file": "9.3.0.yaml", "target": "9.3.0" } ] }""";

	private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

	private static CdnChangelogFetcher Bundles(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
		new(NullLoggerFactory.Instance, new MockFileSystem(), new FakeHandler(respond));

	private static CdnChangelogEntryFetcher Entries(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
		new(NullLoggerFactory.Instance, new FakeHandler(respond), maxAttempts: 2, sleep: (_, _) => Task.CompletedTask);

	private static HttpResponseMessage Timeout(HttpRequestMessage _) =>
		throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.");

	private static HttpResponseMessage Bundle200(HttpRequestMessage req) =>
		Ok(req.RequestUri!.AbsolutePath.EndsWith("registry.json", StringComparison.Ordinal) ? RegistryFor("elasticsearch") : Bundle);

	[Test]
	public async Task FetchBundles_200_IsFetched()
	{
		using var fetcher = Bundles(Bundle200);

		var result = await fetcher.FetchBundlesAsync(BaseUri, "elasticsearch", null, _ => { }, Ctx);

		result.Value.Should().BeOfType<Fetched<IReadOnlyList<LoadedBundle>>>().Which.Value.Should().ContainSingle();
	}

	[Test]
	public async Task FetchBundles_404_IsNotFoundAndNamesTheUrl()
	{
		using var fetcher = Bundles(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

		var result = await fetcher.FetchBundlesAsync(BaseUri, "elasticsearch", null, _ => { }, Ctx);

		result
			.Value
			.Should()
			.BeOfType<NotFound>()
			.Which
			.Description
			.Should()
			.Contain("https://cdn.example/bundle/elasticsearch/registry.json");
	}

	[Test]
	public async Task FetchBundles_500_IsFailedAndNeverNotFound()
	{
		using var fetcher = Bundles(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

		var result = await fetcher.FetchBundlesAsync(BaseUri, "elasticsearch", null, _ => { }, Ctx);

		result.Value.Should().BeOfType<Failed>().Which.Reason.Should().Contain("/bundle/elasticsearch/registry.json").And.Contain("500");
	}

	[Test]
	public async Task FetchBundles_Timeout_IsFailed()
	{
		using var fetcher = Bundles(Timeout);

		var result = await fetcher.FetchBundlesAsync(BaseUri, "elasticsearch", null, _ => { }, Ctx);

		result.Value.Should().BeOfType<Failed>().Which.Reason.Should().Contain("Timeout");
	}

	[Test]
	public async Task FetchBundles_UnparsableRegistry_IsFailed()
	{
		using var fetcher = Bundles(_ => Ok("{ not json"));

		var result = await fetcher.FetchBundlesAsync(BaseUri, "elasticsearch", null, _ => { }, Ctx);

		result.Value.Should().BeOfType<Failed>().Which.Reason.Should().Contain("/bundle/elasticsearch/registry.json");
	}

	[Test]
	public async Task FetchBundles_BundleThatFails_IsAWarningAndTheOthersCarryOn()
	{
		const string registry =
			"""{ "schema_version": 1, "product": "p", "bundles": [ { "file": "9.3.0.yaml", "target": "9.3.0" }, { "file": "9.4.0.yaml", "target": "9.4.0" }, { "file": "9.5.0.yaml", "target": "9.5.0" } ] }""";
		using var fetcher = Bundles(
			req =>
				req.RequestUri!.AbsolutePath switch
				{
					var p when p.EndsWith("registry.json", StringComparison.Ordinal) => Ok(registry),
					var p when p.EndsWith("9.4.0.yaml", StringComparison.Ordinal) =>
						new HttpResponseMessage(HttpStatusCode.InternalServerError),
					_ => Ok(Bundle)
				}
		);
		var warnings = new List<string>();

		var result = await fetcher.FetchBundlesAsync(BaseUri, "p", null, warnings.Add, Ctx);

		result.Value.Should().BeOfType<Fetched<IReadOnlyList<LoadedBundle>>>().Which.Value.Should().HaveCount(2);
		warnings.Should().ContainSingle().Which.Should().Contain("https://cdn.example/bundle/p/9.4.0.yaml");
	}

	[Test]
	public async Task FetchBundles_CancelledCaller_Throws()
	{
		using var fetcher = Bundles(Bundle200);
		using var cts = new CancellationTokenSource();
		await cts.CancelAsync();

		var act = async () => await fetcher.FetchBundlesAsync(BaseUri, "elasticsearch", null, _ => { }, cts.Token);

		await act.Should().ThrowAsync<OperationCanceledException>();
	}

	[Test]
	public async Task FetchNamedEntry_200_404_500_Timeout_AreFourDifferentAnswers()
	{
		using var ok = Entries(_ => Ok("title: x"));
		using var missing = Entries(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		using var broken = Entries(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
		using var slow = Entries(Timeout);

		(await ok.FetchNamedEntryAsync(BaseUri, "elastic", "elasticsearch", "main", "a.yaml", Ctx))
			.Value
			.Should()
			.BeOfType<Fetched<CdnChangelogEntry>>();
		(await missing.FetchNamedEntryAsync(BaseUri, "elastic", "elasticsearch", "main", "a.yaml", Ctx))
			.Value
			.Should()
			.BeOfType<NotFound>();
		(await broken.FetchNamedEntryAsync(BaseUri, "elastic", "elasticsearch", "main", "a.yaml", Ctx))
			.Value
			.Should()
			.BeOfType<Failed>()
			.Which
			.Reason
			.Should()
			.Contain("https://cdn.example/changelog/elastic/elasticsearch/main/a.yaml");
		(await slow.FetchNamedEntryAsync(BaseUri, "elastic", "elasticsearch", "main", "a.yaml", Ctx)).Value.Should().BeOfType<Failed>();
	}

	[Test]
	public async Task FetchPrEntry_404IsAProbeMiss_500IsFailed()
	{
		using var missing = Entries(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		using var broken = Entries(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

		(await missing.FetchPrEntryAsync(BaseUri, "elastic", "elasticsearch", "main", 12, Ctx)).Value.Should().BeOfType<NotFound>();
		(await broken.FetchPrEntryAsync(BaseUri, "elastic", "elasticsearch", "main", 12, Ctx)).Value.Should().BeOfType<Failed>();
	}

	[Test]
	public async Task FetchEntries_CancelledCaller_Throws()
	{
		using var fetcher = Entries(_ => Ok("title: x"));
		using var cts = new CancellationTokenSource();
		await cts.CancelAsync();

		var act = async () => await fetcher.FetchNamedEntryAsync(BaseUri, "elastic", "elasticsearch", "main", "a.yaml", cts.Token);

		await act.Should().ThrowAsync<OperationCanceledException>();
	}

	[Test]
	public async Task FetchEntries_UnparsableRegistry_IsAnErrorAndNothingIsReturned()
	{
		using var fetcher = Entries(_ => Ok("{ not json"));
		var errors = new List<string>();

		var entries = await fetcher.FetchAsync(BaseUri, "elastic", "elasticsearch", "main", errors.Add, _ => { }, Ctx);

		entries.Should().BeEmpty();
		errors.Should().ContainSingle().Which.Should().Contain("/changelog/elastic/elasticsearch/main/registry.json");
	}

	[Test]
	public async Task ReleaseNotes_MiddleProductFails_OthersAreFetchedAndTheFailureNamesItsUrl()
	{
		await using var collector = new CapturingDiagnosticsCollector();
		using var handler = new FakeHandler(
			req =>
				req.RequestUri!.AbsolutePath switch
				{
					"/bundle/registry.json" => new HttpResponseMessage(HttpStatusCode.NotFound),
					"/bundle/b/registry.json" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
					var p when p.EndsWith("registry.json", StringComparison.Ordinal) => Ok(RegistryFor(p.Split('/')[2])),
					_ => Ok(Bundle)
				}
		);
		var fetcher = new ReleaseNotesFetcher(NullLoggerFactory.Instance, new MockFileSystem(), handler);

		var result = await fetcher.FetchAsync(collector, ["a", "b", "c"], ctx: Ctx);

		result.BundlesByProduct.Keys.Should().BeEquivalentTo(["a", "c"]);
		result.NotFoundDeclaredProducts.Should().BeEmpty("a failed fetch is not a missing product");
		collector.Errors.Should().Be(1);
		collector
			.Captured
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error)
			.Which
			.Message
			.Should()
			.Contain("/bundle/b/registry.json");
	}

	private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			return Task.FromResult(respond(request));
		}
	}
}
