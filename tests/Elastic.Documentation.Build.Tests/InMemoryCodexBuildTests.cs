// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using AwesomeAssertions;
using CsCheck;
using Elastic.Codex;
using Elastic.Codex.Building;
using Elastic.Codex.Sourcing;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Nullean.Snapshots;

namespace Elastic.Documentation.Build.Tests;

/// <summary>
/// A codex of two documentation sets built in memory through the real <see cref="CodexBuildService"/>: the checkouts, the output and
/// the link index all live in a <see cref="MockFileSystem"/> or a fake, so the build reads no clone, writes no real folder and
/// makes no network call.
/// </summary>
public class InMemoryCodexBuildTests
{
	private static readonly string Clones = Path.GetFullPath("/codex/clone");
	private static readonly string Output = Path.GetFullPath("/codex/out");
	private static readonly string CodexFile = Path.GetFullPath("/codex/codex.yml");

	private static readonly string[] Repositories = ["apm-agent", "standalone"];

	/// <summary>Fails the test when the build asks the link index for anything: neither docset declares cross links.</summary>
	private sealed class LinkIndexMustNotBeRead : ILinkIndexReader
	{
		public string RegistryUrl => "https://link-index.example.test";

		public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default) =>
			throw new InvalidOperationException("The link index was read.");

		public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) =>
			throw new InvalidOperationException("The link index was read.");
	}

	/// <summary>Answers every release notes CDN request with 404, as a product that has no release yet, and records the request.</summary>
	private sealed class CdnNotFound : HttpMessageHandler
	{
		public List<string> Requests { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			lock (Requests)
				Requests.Add(request.RequestUri!.AbsolutePath);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
		}
	}

	/// <summary>A public link index with one repository, <c>alpha</c>, that records what the build reads.</summary>
	private sealed class PublicLinkIndex : ILinkIndexReader
	{
		public List<string> Calls { get; } = [];

		public string RegistryUrl => "https://link-index.example.test";

		public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default)
		{
			Calls.Add("registry");
			return Task.FromResult(new LinkRegistry
			{
				Repositories = new Dictionary<string, Dictionary<string, LinkRegistryEntry>>
				{
					["alpha"] = new()
					{
						["main"] = new()
						{
							Repository = "alpha",
							Branch = "main",
							ETag = "etag-alpha",
							Path = "elastic/alpha/main/links.json",
							GitReference = "ref",
							UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
						}
					}
				}
			});
		}

		public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default)
		{
			Calls.Add($"links {key}");
			return Task.FromResult(
				LinkLoader.ReadManifest(
					"""
					{
					  "origin": { "name": "alpha", "branch": "main", "remote": "https://github.com/elastic/alpha", "ref": "abc" },
					  "url_path_prefix": "/elastic/alpha/tree/main",
					  "cross_links": [],
					  "links": { "index.md": {} }
					}
					""",
					"links.json"
				)
			);
		}
	}

	private sealed record Built(
		MockFileSystem FileSystem,
		IReadOnlyCollection<Diagnostic> Diagnostics,
		IReadOnlyList<string> CdnRequests,
		IReadOnlyList<string> PublicLinkIndexCalls
	)
	{
		public string[] Files =>
			[
				.. FileSystem
					.Directory
					.EnumerateFiles(Output, "*", SearchOption.AllDirectories)
					.Select(f => FileSystem.Path.GetRelativePath(Output, f).Replace('\\', '/'))
					.Where(f => !f.Contains("/_static/", StringComparison.Ordinal) && !f.StartsWith("_static/", StringComparison.Ordinal))
					.Order(StringComparer.Ordinal)
			];
	}

	private static async Task<Built> BuildAsync(
		Cancel ctx,
		string? brokenRepository = null,
		bool crossLinks = false,
		string[]? repositories = null
	)
	{
		repositories ??= Repositories;
		var fileSystem = new MockFileSystem();
		var references = repositories.Select(
			r => CodexDocumentationSetReference.ForRepository(r, "main", "docs", r == "apm-agent" ? "observability" : null, null)
		).ToArray();
		var checkouts = new List<CodexCheckout>();
		for (var index = 0; index < references.Length; index++)
		{
			var reference = references[index];
			var repository = $"{Clones}/{reference.Name}";
			fileSystem.AddFile($"{repository}/.git/HEAD", new MockFileData("ref: refs/heads/main\n"));
			var docset = reference.Name == brokenRepository
				? "project: [unterminated\n"
				: $"project: '{reference.Name}'\n{(crossLinks && reference.Name == "apm-agent" ? "cross_links:\n  - alpha\n" : "")}toc:\n  - file: index.md\n  - folder: guide\n    children:\n      - file: index.md\n      - file: setup.md\n";
			fileSystem.AddFile($"{repository}/docs/docset.yml", new MockFileData(docset));
			fileSystem.AddFile($"{repository}/docs/index.md", new MockFileData($"# {reference.Name}\n\nWelcome to {reference.Name}.\n"));
			fileSystem.AddFile(
				$"{repository}/docs/guide/index.md",
				new MockFileData($"# {reference.Name} guide\n\nRead [setup](setup.md).\n")
			);
			fileSystem.AddFile($"{repository}/docs/guide/setup.md", new MockFileData($"# {reference.Name} setup\n\nRun it.\n"));
			checkouts.Add(
				new CodexCheckout(
					reference,
					fileSystem.DirectoryInfo.New(repository),
					fileSystem.DirectoryInfo.New($"{repository}/docs"),
					fileSystem.FileInfo.New($"{repository}/docs/docset.yml"),
					index.ToString("D40", CultureInfo.InvariantCulture)
				)
			);
		}

		var capturing = new CapturingDiagnosticsOutput();
		var collector = new DiagnosticsCollector([capturing]);
		_ = collector.StartAsync(ctx);

		var configurationContext = InMemoryAssemblerSite.CreateConfigurationContext(fileSystem, FakeRepositories.Default);
		var codexFileSystem = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New(Clones),
			fileSystem.DirectoryInfo.New(Output),
			fileSystem
		);
		var configuration = CodexSiteLoader.Load(
			"title: Test Codex\nsite_prefix: /docs\nenvironment: dev\ngroups:\n  - id: observability\n    name: Observability\n",
			CodexFile
		).OrThrow();
		var context = new CodexContext(configuration, fileSystem.FileInfo.New(CodexFile), collector, codexFileSystem, Clones, Output);

		var cdn = new CdnNotFound();
		var publicLinkIndex = new PublicLinkIndex();
		using var environment = new CodexBuildEnvironment(
			crossLinks ? publicLinkIndex : new LinkIndexMustNotBeRead(),
			new LinkIndexMustNotBeRead(),
			new ApplicationDataFileSystem(fileSystem),
			cdn
		);
		var service = new CodexBuildService(NullLoggerFactory.Instance, configurationContext, environment);
		var result = await service.BuildAll(
			context,
			new CodexCloneResult(checkouts, new LinkRegistry { Repositories = [] }),
			codexFileSystem,
			ctx
		);
		await collector.StopAsync(ctx);
		_ = result;
		return new Built(fileSystem, capturing.Diagnostics, [.. cdn.Requests], [.. publicLinkIndex.Calls]);
	}

	private static readonly Lazy<Task<Built>> Site = new(() => BuildAsync(CancellationToken.None));

	[Test]
	public async Task Output_Tree_MatchesSnapshot() =>
		string
			.Join('\n', (await Site.Value).Files)
			.Should()
			.MatchInlineSnapshot(
				"""
		docs/g/observability/index.html
		docs/index.html
		docs/r/apm-agent.md
		docs/r/apm-agent/.doc.state
		docs/r/apm-agent/config/assembler.yml
		docs/r/apm-agent/config/legacy-url-mappings.yml
		docs/r/apm-agent/config/navigation.yml
		docs/r/apm-agent/config/products.yml
		docs/r/apm-agent/config/versions.yml
		docs/r/apm-agent/guide.md
		docs/r/apm-agent/guide/index.html
		docs/r/apm-agent/guide/setup.md
		docs/r/apm-agent/guide/setup/index.html
		docs/r/apm-agent/index.html
		docs/r/apm-agent/links.json
		docs/r/apm-agent/llm.zip
		docs/r/apm-agent/llms.txt
		docs/r/standalone.md
		docs/r/standalone/.doc.state
		docs/r/standalone/config/assembler.yml
		docs/r/standalone/config/legacy-url-mappings.yml
		docs/r/standalone/config/navigation.yml
		docs/r/standalone/config/products.yml
		docs/r/standalone/config/versions.yml
		docs/r/standalone/guide.md
		docs/r/standalone/guide/index.html
		docs/r/standalone/guide/setup.md
		docs/r/standalone/guide/setup/index.html
		docs/r/standalone/index.html
		docs/r/standalone/links.json
		docs/r/standalone/llm.zip
		docs/r/standalone/llms.txt
		"""
			);

	[Test]
	public async Task Diagnostics_OfAGoodBuild_AreEmpty() =>
		(await Site.Value).Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");

	[Test]
	public async Task ABrokenDocumentationSet_IsReported_AndTheOtherIsStillBuilt()
	{
		var built = await BuildAsync(CancellationToken.None, brokenRepository: "standalone");

		built
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error /codex/codex.yml Failed to load documentation set 'standalone': /codex/clone/standalone/docs/docset.yml: (Lin: 0, Col: 9, Chr: 9) - (Lin: 0, Col: 10, Chr: 10): Expected a Scalar token but found 'StartSequence'.
			error /codex/codex.yml Documentation set 'standalone' (repo_name: standalone) not found
			"""
			);
		built.Files.Should().Contain("docs/r/apm-agent/index.html");
		built.Files.Should().NotContain(f => f.StartsWith("docs/r/standalone/", StringComparison.Ordinal));
	}

	[Test]
	public async Task TheReleaseNotesOfARepository_AreRequestedThroughTheHandlerOfTheEnvironment() =>
		(await Site.Value)
			.CdnRequests
			.Should()
			.BeEquivalentTo([
				"/bundle/registry.json",
				"/bundle/apm-agent/registry.json",
				"/bundle/registry.json",
				"/bundle/standalone/registry.json"
			]);

	[Test]
	public async Task ACrossLinkToAPublicRepository_IsReadFromThePublicLinkIndexOfTheEnvironment()
	{
		var built = await BuildAsync(CancellationToken.None, crossLinks: true);

		built.PublicLinkIndexCalls.Should().Contain("registry");
		built.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
	}

	[Test]
	public async Task Build_OfAnyNumberOfRepositories_RendersEveryPageWithoutDiagnostics()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		await Gen.Int[1, 4].SampleAsync(
			async count =>
			{
				var repositories = Enumerable.Range(0, count).Select(i => $"repo-{i}").ToArray();

				var built = await BuildAsync(ct, repositories: repositories);

				built.Diagnostics.ToSnapshotText().Should().BeEmpty();
				foreach (var repository in repositories)
					built.Files.Should().Contain($"docs/r/{repository}/guide/setup/index.html");
			},
			iter: 4,
			seed: Gen.Seed.Single()
		);
	}
}
