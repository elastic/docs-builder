// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Net;
using AwesomeAssertions;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing.Worlds;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Configuration.Tests.ReleaseNotes;

public class ReleaseNotesFetcherTests
{
	[Test]
	public async Task FetchAsync_RequiredProductWithoutPublishedBundles_EmitsHint()
	{
		await using var collector = new DiagnosticsCollector([]);
		using var handler = new NotFoundHandler();
		var fetcher = new ReleaseNotesFetcher(
			NullLoggerFactory.Instance,
			new MockFileSystem(),
			EmptyEnvironmentVariables.Instance,
			handler
		);

		var result = await fetcher.FetchAsync(collector, ["docs-builder"], ctx: TestContext.Current!.Execution.CancellationToken);

		collector.Errors.Should().Be(0);
		collector.Warnings.Should().Be(0);
		collector.Hints.Should().Be(1);
		result.NotFoundDeclaredProducts.Should().ContainSingle().Which.Should().Be("docs-builder");
		result.DeclaredProducts.Should().ContainSingle().Which.Should().Be("docs-builder");
	}

	[Test]
	public async Task FetchAsync_TakesTheCdnFromTheEnvironmentItIsGiven()
	{
		await using var collector = new DiagnosticsCollector([]);
		using var handler = new RecordingHandler();
		var environment = new CdnEnvironment("https://cdn.example.test");
		var fetcher = new ReleaseNotesFetcher(NullLoggerFactory.Instance, new MockFileSystem(), environment, handler);

		_ = await fetcher.FetchAsync(collector, ["docs-builder"], ctx: TestContext.Current!.Execution.CancellationToken);

		handler.Hosts.Should().NotBeEmpty().And.OnlyContain(host => host == "cdn.example.test");
	}

	[Test]
	public async Task FetchAsync_AnInvalidCdnInTheGivenEnvironment_IsAnErrorWithoutAnyRequest()
	{
		await using var collector = new DiagnosticsCollector([]);
		using var handler = new RecordingHandler();
		var fetcher = new ReleaseNotesFetcher(NullLoggerFactory.Instance, new MockFileSystem(), new CdnEnvironment("not a url"), handler);

		_ = await fetcher.FetchAsync(collector, ["docs-builder"], ctx: TestContext.Current!.Execution.CancellationToken);

		collector.Errors.Should().Be(1);
		handler.Hosts.Should().BeEmpty();
	}

	[Test]
	public async Task FetchAsync_PublishedBundlesOfTheRegistry_AreLoadedAndNothingElseIsRequested()
	{
		await using var collector = new DiagnosticsCollector([]);
		using var registry = new InMemoryChangelogRegistry().Publish(
			"elasticsearch",
			"9.3.0.yaml",
			BundleYaml("elasticsearch", "9.3.0", "Faster search"),
			target: "9.3.0"
		).Publish("elasticsearch", "9.4.0.yaml", BundleYaml("elasticsearch", "9.4.0", "Smaller indices"), target: "9.4.0");
		var fetcher = new ReleaseNotesFetcher(
			NullLoggerFactory.Instance,
			new MockFileSystem(),
			new CdnEnvironment("https://cdn.example.test"),
			registry
		);

		var result = await fetcher.FetchAsync(collector, ["elasticsearch"], ctx: TestContext.Current!.Execution.CancellationToken);

		collector.Errors.Should().Be(0);
		result
			.BundlesByProduct["elasticsearch"]
			.SelectMany(b => b.Entries)
			.Select(e => e.Title)
			.Should()
			.BeEquivalentTo(["Faster search", "Smaller indices"]);
		registry
			.RequestedPaths
			.Should()
			.OnlyContain(p => p.StartsWith("/bundle/elasticsearch/", StringComparison.Ordinal) || p == "/bundle/registry.json");
	}

	private static string BundleYaml(string product, string target, string title) =>
		$"""
		products:
		- product: {product}
		  target: {target}
		  repo: {product}
		  owner: elastic
		entries:
		- title: {title}
		  type: enhancement
		  products:
		  - product: {product}
		    target: {target}
		  prs:
		  - "100"
		""";

	private sealed class CdnEnvironment(string cdn) : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) => name == ChangelogCdn.BaseUrlEnvironmentVariable ? cdn : null;
		public bool IsRunningOnCI => false;
	}

	private sealed class RecordingHandler : HttpMessageHandler
	{
		private readonly List<string> _hosts = [];
		public IReadOnlyList<string> Hosts => _hosts;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			_hosts.Add(request.RequestUri!.Host);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
		}
	}

	private sealed class NotFoundHandler : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
	}
}
