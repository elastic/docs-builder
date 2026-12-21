// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using AwesomeAssertions;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.Versions;

namespace Elastic.ApiExplorer.Tests;

public class VersionIndexClientTests
{
	private static readonly Uri BaseUri = new("https://cdn.example/");

	private static VersionIndexClient CreateClient(StubHandler handler, int maxAttempts = 3) =>
		new(BaseUri, handler, maxAttempts, sleep: (_, _) => Task.CompletedTask);

	private static GitCheckoutInformation GitFor(string? remote) =>
		new() { Branch = "main", Remote = remote ?? "unavailable", Ref = "refs/heads/main" };

	private static ResolvedApiConfiguration ApiConfig(IFileInfo? localSpecFile = null, string? repository = null) =>
		new()
		{
			ProductKey = "elasticsearch",
			Product = new Product { Id = "elasticsearch", DisplayName = "Elasticsearch" },
			SpecFileName = "elasticsearch-openapi.json",
			LocalSpecFile = localSpecFile,
			Repository = repository
		};

	private static IFileInfo LocalSpecFile()
	{
		var fs = new MockFileSystem();
		fs.AddFile("/docs/elasticsearch-openapi.json", new MockFileData("{}"));
		return fs.FileInfo.New("/docs/elasticsearch-openapi.json");
	}

	[Test]
	public async Task ResolveVersionsAsync_AlwaysFetchesTheRootIndexAtBucketRoot()
	{
		var handler = new StubHandler(_ => IndexResponse("{}"));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		_ = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		handler.RequestedPaths.Should().ContainSingle().Which.Should().Be("/index.json");
	}

	[Test]
	public async Task ResolveVersionsAsync_NoLocalSpec_NoRepository_EmitsErrorAndReturnsEmpty()
	{
		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor(null),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().BeEmpty();
		collector.ErrorMessages.Should().ContainSingle(m => m.Contains("its repository could not be determined"));
		handler.RequestedPaths.Should().BeEmpty("no repository means there is nothing to look up, so the index is never fetched");
	}

	[Test]
	public async Task ResolveVersionsAsync_LocalSpec_NoRepository_ReturnsLocalMainOnly()
	{
		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();
		var localFile = LocalSpecFile();

		var versions = await client.ResolveVersionsAsync(
			GitFor(null),
			"elasticsearch",
			ApiConfig(localFile),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.Match<ResolvedApiVersion>(v => v.Moniker == "main" && v.IsLocal && v.LocalFile == localFile);
		collector.Errors.Should().Be(0);
		collector.Warnings.Should().Be(0);
	}

	[Test]
	public async Task ResolveVersionsAsync_MultipleRemoteVersions_ResolvesAllFromIndex()
	{
		var handler = new StubHandler(
			_ => IndexResponse(
				/*lang=json,strict*/
				"""
			{
				"elastic/elasticsearch": {
					"elasticsearch-openapi.json": {
						"main": { "version": "main" },
						"9": { "version": "9.4" },
						"8": { "version": "8.19" }
					}
				}
			}
			"""
			)
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().HaveCount(3);
		versions.Should().ContainSingle(
			v => v.Moniker == "main" && !v.IsLocal && v.ObjectKey == "elastic/elasticsearch/main/elasticsearch-openapi.json"
		);
		versions.Should().ContainSingle(v => v.Moniker == "9" && v.Version == "9.4");
		versions.Should().ContainSingle(v => v.Moniker == "8" && v.Version == "8.19");
		collector.Errors.Should().Be(0);
		collector.Warnings.Should().Be(0);
	}

	[Test]
	public async Task ResolveVersionsAsync_RepositoryOverride_UsedInsteadOfGitRemote()
	{
		var handler = new StubHandler(
			_ => IndexResponse(
				/*lang=json,strict*/
				"""
			{
				"elastic/elasticsearch-specification": {
					"elasticsearch-openapi.json": {
						"main": { "version": "main" }
					}
				}
			}
			"""
			)
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		// The git remote is a docs repo that never publishes this spec; only the explicit override
		// (elastic/elasticsearch-specification) has a matching entry.
		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/docs-builder.git"),
			"elasticsearch",
			ApiConfig(repository: "elastic/elasticsearch-specification"),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().ContainSingle(
			v => v.Moniker == "main" && v.ObjectKey == "elastic/elasticsearch-specification/main/elasticsearch-openapi.json"
		);
		collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task ResolveVersionsAsync_RepositoryNotInIndex_NoLocalSpec_EmitsErrorAndReturnsEmpty()
	{
		var handler = new StubHandler(
			_ => IndexResponse(
				/*lang=json,strict*/
				"""{ "elastic/kibana": { "kibana.yaml": { "main": { "version": "main" } } } }"""
			)
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().BeEmpty();
		collector.ErrorMessages.Should().ContainSingle(m => m.Contains("no entry for repository 'elastic/elasticsearch'"));
	}

	[Test]
	public async Task ResolveVersionsAsync_SpecNotUnderRepository_NoLocalSpec_EmitsErrorAndReturnsEmpty()
	{
		var handler = new StubHandler(
			_ => IndexResponse(
				/*lang=json,strict*/
				"""
			{
				"elastic/elasticsearch": {
					"elasticsearch-serverless.json": {
						"main": { "version": "main" }
					}
				}
			}
			"""
			)
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().BeEmpty();
		collector
			.ErrorMessages
			.Should()
			.ContainSingle(m => m.Contains("no entry for spec 'elasticsearch-openapi.json'") && m.Contains("elastic/elasticsearch"));
	}

	[Test]
	public async Task ResolveVersionsAsync_LocalSpecPresent_MainUsesLocalFileNotRemoteKey()
	{
		var handler = new StubHandler(
			_ => IndexResponse(
				/*lang=json,strict*/
				"""
			{
				"elastic/elasticsearch": {
					"elasticsearch-openapi.json": {
						"main": { "version": "main" },
						"8": { "version": "8.19" }
					}
				}
			}
			"""
			)
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();
		var localFile = LocalSpecFile();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(localFile),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		var main = versions.Should().ContainSingle(v => v.Moniker == "main").Subject;
		main.IsLocal.Should().BeTrue();
		main.LocalFile.Should().Be(localFile);
		main.ObjectKey.Should().BeNull();

		var v8 = versions.Should().ContainSingle(v => v.Moniker == "8").Subject;
		v8.IsLocal.Should().BeFalse();
		v8.ObjectKey.Should().Be("elastic/elasticsearch/8.19/elasticsearch-openapi.json");
	}

	[Test]
	public async Task ResolveVersionsAsync_EmptyIndex_NoLocalSpec_EmitsErrorAndReturnsEmpty()
	{
		var handler = new StubHandler(_ => IndexResponse("{}"));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().BeEmpty();
		collector.ErrorMessages.Should().ContainSingle(m => m.Contains("declares no repositories"));
	}

	[Test]
	public async Task ResolveVersionsAsync_EmptyIndex_WithLocalSpec_ReturnsLocalMainWithWarning()
	{
		var handler = new StubHandler(_ => IndexResponse("{}"));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();
		var localFile = LocalSpecFile();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(localFile),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().ContainSingle().Which.Should().Match<ResolvedApiVersion>(v => v.Moniker == "main" && v.IsLocal);
		collector.WarningMessages.Should().ContainSingle(m => m.Contains("declares no repositories"));
	}

	[Test]
	public async Task ResolveVersionsAsync_IndexFetchFails_NoLocalSpec_EmitsErrorAndReturnsEmpty()
	{
		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().BeEmpty();
		collector.ErrorMessages.Should().ContainSingle(m => m.Contains("could not be fetched"));
		handler.RequestedPaths.Should().ContainSingle("a missing index is not a transient failure");
	}

	[Test]
	public async Task ResolveVersionsAsync_IndexFetchFails_WithLocalSpec_FallsBackToLocalMainWithWarning()
	{
		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();
		var localFile = LocalSpecFile();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(localFile),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.Match<ResolvedApiVersion>(v => v.Moniker == "main" && v.IsLocal && v.LocalFile == localFile);
		collector.Errors.Should().Be(0);
		collector.WarningMessages.Should().ContainSingle(m => m.Contains("could not be fetched"));
	}

	[Test]
	public async Task ResolveVersionsAsync_KeepsTheMonikerOrderTheIndexWrote()
	{
		// not sorted: reading monikers in sorted order is a separate behaviour change
		const string index =
			"""
			{ "elastic/elasticsearch": { "elasticsearch-openapi.json": { "9": { "version": "9.5" }, "main": { "version": "main" }, "8": { "version": "8.19" } } } }
			""";
		var handler = new StubHandler(_ => IndexResponse(index));
		using var client = CreateClient(handler);

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			new CapturingDiagnosticsCollector(),
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Select(v => v.Moniker).Should().Equal("9", "main", "8");
	}

	[Test]
	public async Task ResolveVersionsAsync_AnIndexThatBreaksItsRules_IsReadAsItIsAndReportsNothing()
	{
		// the key '8' resolving to 9.1 breaks a rule of the model; reporting that is a separate behaviour change
		const string index =
			"""
			{ "elastic/elasticsearch": { "elasticsearch-openapi.json": { "main": { "version": "main" }, "8": { "version": "9.1" } } } }
			""";
		var handler = new StubHandler(_ => IndexResponse(index));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().HaveCount(2);
		collector.Errors.Should().Be(0);
		collector.Warnings.Should().Be(0);
	}

	[Test]
	[Arguments("""{ "elastic/elasticsearch": null }""")]
	[Arguments("""{ "elastic/elasticsearch": { "elasticsearch-openapi.json": null } }""")]
	[Arguments("""{ "elastic/elasticsearch": { "elasticsearch-openapi.json": { "main": null } } }""")]
	public async Task ResolveVersionsAsync_ANullWhereTheLookupGoes_ThrowsNullReference(string index)
	{
		// a JSON null is not reported as a fetch error: it fails where the lookup reaches it, and OpenApiGenerator reports the exception
		var handler = new StubHandler(_ => IndexResponse(index));
		using var client = CreateClient(handler);

		var resolve =
			async () => await client.ResolveVersionsAsync(
				GitFor("https://github.com/elastic/elasticsearch.git"),
				"elasticsearch",
				ApiConfig(),
				new CapturingDiagnosticsCollector(),
				TestContext.Current!.Execution.CancellationToken
			);

		_ = await resolve.Should().ThrowAsync<NullReferenceException>();
		client.RootIndexFetchError.Should().BeNull();
	}

	[Test]
	public async Task ResolveVersionsAsync_ANullElsewhereInTheIndex_DoesNotMatter()
	{
		const string index =
			"""
			{ "elastic/kibana": null, "elastic/elasticsearch": { "other.json": null, "elasticsearch-openapi.json": { "main": { "version": "main" } } } }
			""";
		var handler = new StubHandler(_ => IndexResponse(index));
		using var client = CreateClient(handler);

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			new CapturingDiagnosticsCollector(),
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().ContainSingle().Which.Moniker.Should().Be("main");
	}

	[Test]
	public async Task ResolveVersionsAsync_IndexRecoversAfterRetry_ReturnsVersions()
	{
		var attempts = 0;
		var handler = new StubHandler(
			_ => Interlocked.Increment(ref attempts) == 1
				? new HttpResponseMessage(HttpStatusCode.InternalServerError)
				: IndexResponse(
					/*lang=json,strict*/
					"""{ "elastic/elasticsearch": { "elasticsearch-openapi.json": { "main": { "version": "main" } } } }"""
				)
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		versions.Should().ContainSingle();
		collector.Errors.Should().Be(0);
		attempts.Should().Be(2);
	}

	[Test]
	public async Task ResolveVersionsAsync_CalledForMultipleApis_FetchesTheRootIndexOnlyOnce()
	{
		var handler = new StubHandler(
			_ => IndexResponse(
				/*lang=json,strict*/
				"""
			{
				"elastic/elasticsearch": {
					"elasticsearch-openapi.json": { "main": { "version": "main" } }
				},
				"elastic/kibana": {
					"kibana.yaml": { "main": { "version": "main" } }
				}
			}
			"""
			)
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();
		var git = GitFor("https://github.com/elastic/elasticsearch.git");

		var esVersions = await client.ResolveVersionsAsync(
			git,
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);
		var kibanaConfig = new ResolvedApiConfiguration
		{
			ProductKey = "kibana",
			Product = new Product { Id = "kibana", DisplayName = "Kibana" },
			SpecFileName = "kibana.yaml",
			Repository = "elastic/kibana"
		};
		var kibanaVersions = await client.ResolveVersionsAsync(
			git,
			"kibana",
			kibanaConfig,
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		esVersions.Should().ContainSingle();
		kibanaVersions.Should().ContainSingle();
		handler
			.RequestedPaths
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.Be("/index.json", "the second call should reuse the first call's cached root index");
	}

	[Test]
	public async Task FetchSpecStreamAsync_HappyPath_ReturnsContent()
	{
		var handler = new StubHandler(
			_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(/*lang=json,strict*/ """{"openapi":"3.1.0"}""") }
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();
		var version = new ResolvedApiVersion
		{
			Moniker = "8",
			Version = "8.19",
			IsLocal = false,
			ObjectKey = "elastic/elasticsearch/8.19/elasticsearch-openapi.json"
		};

		var fetch = await client.FetchSpecStreamAsync("elasticsearch", version, TestContext.Current!.Execution.CancellationToken);

		fetch.Value.Should().BeOfType<Fetched<Stream>>();
		using var reader = new StreamReader(((Fetched<Stream>)fetch.Value!).Value);
		(await reader.ReadToEndAsync(TestContext.Current!.Execution.CancellationToken)).Should().Contain("openapi");
		handler.RequestedPaths.Should().ContainSingle().Which.Should().Be("/elastic/elasticsearch/8.19/elasticsearch-openapi.json");
	}

	[Test]
	[Arguments(true, 1)]
	[Arguments(false, 2)]
	public async Task FetchSpecStreamAsync_TwoClients_DownloadOnceOnlyWithSharedCache(bool shareCache, int expectedRequests)
	{
		var handler = new StubHandler(
			_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(/*lang=json,strict*/ """{"openapi":"3.1.0"}""") }
		);
		var cache = shareCache ? new SpecBodyCache() : null;
		var collector = new CapturingDiagnosticsCollector();
		var version = new ResolvedApiVersion
		{
			Moniker = "8",
			Version = "8.19",
			IsLocal = false,
			ObjectKey = "elastic/elasticsearch/8.19/elasticsearch-openapi.json"
		};
		var ctx = TestContext.Current!.Execution.CancellationToken;

		// One client per regeneration, as serve does, so only the spec cache carries over.
		var bodies = new List<string>();
		for (var i = 0; i < 2; i++)
		{
			using var client = new VersionIndexClient(BaseUri, handler, sleep: (_, _) => Task.CompletedTask) { SpecBodies = cache };
			var fetch = await client.FetchSpecStreamAsync("elasticsearch", version, ctx);
			using var reader = new StreamReader(((Fetched<Stream>)fetch.Value!).Value);
			bodies.Add(await reader.ReadToEndAsync(ctx));
		}

		bodies.Should().AllSatisfy(b => b.Should().Contain("openapi"));
		handler.RequestedPaths.Should().HaveCount(expectedRequests);
	}

	[Test]
	public async Task FetchSpecStreamAsync_MissingSpec_IsNotFoundAndNotRetried()
	{
		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();
		var version = new ResolvedApiVersion
		{
			Moniker = "8",
			Version = "8.19",
			IsLocal = false,
			ObjectKey = "elastic/elasticsearch/8.19/elasticsearch-openapi.json"
		};

		var fetch = await client.FetchSpecStreamAsync("elasticsearch", version, TestContext.Current!.Execution.CancellationToken);

		fetch
			.Value
			.Should()
			.BeOfType<NotFound>("the CDN answered 404, which says nothing is there")
			.Which
			.Description
			.Should()
			.Contain("version '8'")
			.And
			.Contain("elasticsearch-openapi.json");
		handler.RequestedPaths.Should().ContainSingle("a missing spec is not a transient failure");
	}

	private static ResolvedApiVersion RemoteVersion() =>
		new() { Moniker = "8", Version = "8.19", IsLocal = false, ObjectKey = "elastic/elasticsearch/8.19/elasticsearch-openapi.json" };

	[Test]
	public async Task FetchSpecStreamAsync_ServerError_IsFailedAfterTheRetries()
	{
		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
		using var client = CreateClient(handler);

		var fetch = await client.FetchSpecStreamAsync("elasticsearch", RemoteVersion(), TestContext.Current!.Execution.CancellationToken);

		fetch.Value.Should().BeOfType<Failed>().Which.Reason.Should().Contain("after 3 attempt(s)").And.Contain("500");
		handler.RequestedPaths.Should().HaveCount(3);
	}

	[Test]
	public async Task FetchSpecStreamAsync_Timeout_IsFailedNotAnException()
	{
		var handler = new StubHandler(
			_ =>
				throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.")
		);
		using var client = CreateClient(handler);

		var fetch = await client.FetchSpecStreamAsync("elasticsearch", RemoteVersion(), TestContext.Current!.Execution.CancellationToken);

		fetch.Value.Should().BeOfType<Failed>().Which.Reason.Should().Contain("Timeout");
	}

	[Test]
	public async Task FetchSpecStreamAsync_CancelledCaller_Throws()
	{
		using var client = CreateClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
		using var cts = new CancellationTokenSource();
		await cts.CancelAsync();

		var act = async () => await client.FetchSpecStreamAsync("elasticsearch", RemoteVersion(), cts.Token);

		await act.Should().ThrowAsync<OperationCanceledException>();
	}

	[Test]
	public async Task ResolveVersionsAsync_NullVersionUnderANumericMoniker_ResolvesLikeTheReaderAlwaysDid()
	{
		var handler = new StubHandler(
			_ => IndexResponse("""{"elastic/elasticsearch":{"elasticsearch-openapi.json":{"9":{"version":null}}}}""")
		);
		using var client = CreateClient(handler);
		var collector = new CapturingDiagnosticsCollector();

		var versions = await client.ResolveVersionsAsync(
			GitFor("https://github.com/elastic/elasticsearch.git"),
			"elasticsearch",
			ApiConfig(),
			collector,
			TestContext.Current!.Execution.CancellationToken
		);

		var resolved = versions.Should().ContainSingle().Which;
		resolved.Moniker.Should().Be("9");
		resolved.Version.Should().BeNull();
		resolved.ObjectKey.Should().Be("elastic/elasticsearch//elasticsearch-openapi.json");
	}

	private static HttpResponseMessage IndexResponse(string body) =>
		new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

	/// <summary>Bypasses the channel/background-reader machinery so tests can assert on emitted messages synchronously.</summary>
	private static readonly VersioningSystem Stack957 = new()
	{
		Id = VersioningSystemId.Stack,
		Base = new SemVersion(9, 0, 0),
		Current = new SemVersion(9, 5, 7)
	};

	[Test]
	[Arguments("9.6", "9.5")] // unreleased minor of the current major
	[Arguments("9.5", "9.5")]
	[Arguments("9.4", "9.4")]
	[Arguments("8.19", "8.19")] // older major is untouched
	[Arguments("10.0", "10.0")] // a later major is not this release line
	[Arguments("main", "main")]
	public async Task CapAtCurrentRelease_StackVersioning_NeverPassesTheCurrentMinor(string published, string expected) =>
		await Assert.That(VersionIndexClient.CapAtCurrentRelease(published, Stack957)).IsEqualTo(expected);

	[Test]
	public void CapAtCurrentRelease_NoOrVersionlessVersioning_KeepsIndexVersion()
	{
		VersionIndexClient.CapAtCurrentRelease("9.6", null).Should().Be("9.6");
		VersionIndexClient.CapAtCurrentRelease("9.6", VersioningSystem.None).Should().Be("9.6");
	}

	private sealed class CapturingDiagnosticsCollector() : DiagnosticsCollector([])
	{
		private readonly List<Diagnostic> _captured = [];

		public IEnumerable<string> ErrorMessages => _captured.Where(d => d.Severity == Severity.Error).Select(d => d.Message);
		public IEnumerable<string> WarningMessages => _captured.Where(d => d.Severity == Severity.Warning).Select(d => d.Message);

		public override void Write(Diagnostic diagnostic)
		{
			IncrementSeverityCount(diagnostic);
			_captured.Add(diagnostic);
		}

		public override DiagnosticsCollector StartAsync(Cancel ctx) => this;
		public override Task StopAsync(Cancel cancellationToken) => Task.CompletedTask;
	}
}
