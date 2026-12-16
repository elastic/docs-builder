// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using AwesomeAssertions;
using Elastic.Codex;
using Elastic.Codex.Building;
using Elastic.Codex.Sourcing;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.LegacyUrlMappings;
using Elastic.Documentation.Configuration.Products;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Search;
using Elastic.Documentation.Testing.Worlds;
using Elastic.Documentation.Versions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Navigation.Tests.Codex;

/// <summary>The codex build runs through <see cref="CodexBuildService.BuildAll"/> on a mock file system, with its link index, link cache and changelog CDN served from memory.</summary>
public class CodexBuildServiceInMemoryTests : CodexNavigationTestBase
{
	private static readonly string[] Repositories = ["apm-agent", "uptime"];

	private sealed class EmptyLinkIndexReader : ILinkIndexReader
	{
		public string RegistryUrl => "https://link-index.example.test/link-index.json";

		public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default) =>
			Task.FromResult(new LinkRegistry { Repositories = [] });

		public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) =>
			throw new InvalidOperationException($"No links.json is published at '{key}'.");
	}

	private sealed class NothingPublishedHandler : HttpMessageHandler
	{
		private readonly List<Uri> _requests = [];

		public IReadOnlyList<Uri> Requests
		{
			get
			{
				lock (_requests)
					return [.. _requests];
			}
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			lock (_requests)
				_requests.Add(request.RequestUri!);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
		}
	}

	private static ConfigurationContext CreateConfigurationContext(MockFileSystem fileSystem) =>
		new()
		{
			Endpoints = new DocumentationEndpoints { Elasticsearch = ElasticsearchEndpoint.Default },
			ConfigurationFileProvider = new ConfigurationFileProvider(NullLoggerFactory.Instance, new ConfigurationFileSystem(fileSystem)),
			Catalog = new GlobalCatalog(
				new VersioningSystemCatalog
				{
					VersioningSystems = new Dictionary<VersioningSystemId, VersioningSystem>
					{
						[VersioningSystemId.Stack] = new()
						{
							Id = VersioningSystemId.Stack,
							Current = new SemVersion(9, 0, 0),
							Base = new SemVersion(9, 0, 0)
						}
					}
				},
				new ProductCatalog { Products = FrozenDictionary<string, Product>.Empty },
				new LegacyUrlMappingCatalog { Mappings = [] }
			),
			SearchTuning = new SearchTuning { Synonyms = [], Rules = [], DiminishTerms = [] }
		};

	[Test]
	public async Task BuildAll_OnAMockFileSystem_WritesEveryDocumentationSetWithoutTheNetwork()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var fileSystem = new MockFileSystem();
		var checkouts = new List<CodexCheckout>();
		foreach (var name in Repositories)
		{
			var repository = fileSystem.Directory.CreateDirectory($"/checkouts/{name}");
			_ = fileSystem.Directory.CreateDirectory($"/checkouts/{name}/.git");
			fileSystem.AddFile($"/checkouts/{name}/docs/docset.yml", new MockFileData($"project: '{name}'\ntoc:\n  - file: index.md\n"));
			fileSystem.AddFile($"/checkouts/{name}/docs/index.md", new MockFileData($"# {name}\n\nWelcome to {name}.\n"));
			checkouts.Add(
				new CodexCheckout(
					CodexDocumentationSetReference.ForRepository(name, "main", "docs", null, null),
					repository,
					fileSystem.DirectoryInfo.New($"/checkouts/{name}/docs"),
					fileSystem.FileInfo.New($"/checkouts/{name}/docs/docset.yml"),
					"0000000000000000000000000000000000000000"
				)
			);
		}

		var collector = new CapturingCollector();
		var cfs = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New("/checkouts"),
			output: fileSystem.DirectoryInfo.New("/output"),
			inner: fileSystem
		);
		var context = new CodexContext(
			new CodexConfiguration { Title = "Test Codex", SitePrefix = "/docs" },
			fileSystem.FileInfo.New("/codex.yml"),
			collector,
			cfs,
			"/checkouts",
			"/output"
		);
		var handler = new NothingPublishedHandler();
		using var environment = new CodexBuildEnvironment(
			new EmptyLinkIndexReader(),
			new EmptyLinkIndexReader(),
			new ApplicationDataFileSystem(fileSystem),
			handler
		);
		var service = new CodexBuildService(NullLoggerFactory.Instance, CreateConfigurationContext(fileSystem), environment);

		_ = await service.BuildAll(context, new CodexCloneResult(checkouts, new LinkRegistry { Repositories = [] }), cfs, ct);

		collector.Captured.Where(d => d.Severity == Severity.Error).Select(d => $"{d.File} {d.Message}").Should().BeEmpty();
		foreach (var name in Repositories)
			fileSystem.File.Exists($"/output/docs/r/{name}/index.html").Should().BeTrue(name);
		fileSystem.File.Exists("/output/docs/index.html").Should().BeTrue("the codex landing page");
		// every documentation set asks the CDN for its product, and the handler is the only thing that answers
		handler.Requests.Should().NotBeEmpty().And.OnlyContain(r => r.AbsolutePath.EndsWith("/registry.json", StringComparison.Ordinal));
	}
}
