// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Text;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation.Assembler;
using Elastic.Documentation.Assembler.Building;
using Elastic.Documentation.Assembler.Navigation;
using Elastic.Documentation.Assembler.Sourcing;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Navigation.Assembler;
using Elastic.Documentation.Navigation.Floating;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Serialization;
using Elastic.Documentation.Versions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Fakes;

/// <summary>Collects what the build reports, so a test can snapshot it.</summary>
public sealed class CapturingDiagnosticsOutput : IDiagnosticsOutput
{
	private readonly List<Diagnostic> _diagnostics = [];

	public IReadOnlyCollection<Diagnostic> Diagnostics
	{
		get
		{
			lock (_diagnostics)
				return [.. _diagnostics];
		}
	}

	public void Write(Diagnostic diagnostic)
	{
		lock (_diagnostics)
			_diagnostics.Add(diagnostic);
	}
}

/// <summary>What <see cref="InMemoryAssemblerSite.BuildAsync"/> produced.</summary>
public sealed record InMemoryAssemblerSiteResult(
	MockFileSystem FileSystem,
	string OutputRoot,
	SiteNavigation? BuiltNavigation,
	IReadOnlyCollection<Diagnostic> Diagnostics,
	string[] Files,
	int LinkIndexRequests,
	int ReleaseNotesRequests,
	IFileSystem? OutputFileSystem = null,
	ScratchFolder? Scratch = null
) : IDisposable
{
	/// <summary>The file system that holds the output: the mock, or the physical one when the output went to a scratch folder.</summary>
	public IFileSystem Output => OutputFileSystem ?? FileSystem;

	/// <summary>The site navigation. A build the stamp skipped creates none.</summary>
	public SiteNavigation Navigation =>
		BuiltNavigation ?? throw new InvalidOperationException("The build did not create the site navigation.");

	/// <summary>The site's output folder, <c>docs/</c> below the output root as the <c>prod</c> environment's path prefix puts it.</summary>
	public string SiteRoot => $"{OutputRoot}/docs";

	public string Read(string relativePath) => Output.File.ReadAllText($"{SiteRoot}/{relativePath}").Replace("\r\n", "\n");

	/// <summary>Removes the scratch folder, if the output went to one.</summary>
	public void Dispose() => Scratch?.Dispose();
}

/// <summary>
/// Builds an assembled site of a few fake repositories in memory by calling <see cref="AssemblerBuildService.BuildAll"/>
/// itself. What it would reach outside the file system is replaced through <see cref="AssemblerBuildSeams"/>: the link index
/// comes from <see cref="FakeSiteContent"/>, the release notes CDN answers 404 and the checkouts have a fixed commit.
/// </summary>
public static class InMemoryAssemblerSite
{
	public const string Environment = "prod";

	// the mock resolves these against its own drive, like the paths FakeSiteContent writes; a real path would take the drive of the runner
	public const string CheckoutRoot = "/checkouts";
	public const string OutputRoot = "/output";

	public static ConfigurationContext CreateConfigurationContext(
		MockFileSystem fileSystem,
		FakeSiteContent content,
		ProductCatalog? products = null
	)
	{
		foreach (var (name, yaml) in content.ConfigFiles)
			fileSystem.AddFile(Path.Join(ConfigurationFileProvider.AppDataConfigurationDirectory, name), new MockFileData(yaml));
		foreach (var name in new[] { "versions.yml", "products.yml", "legacy-url-mappings.yml", "search.yml", "related-learning.yml" })
			fileSystem.AddFile(Path.Join(ConfigurationFileProvider.AppDataConfigurationDirectory, name), new MockFileData(string.Empty));
		fileSystem.AddFile(
			Path.Join(ConfigurationFileProvider.AppDataConfigurationDirectory, "related-learning.yml"),
			new MockFileData("links: {}\n")
		);
		fileSystem.AddFile(Path.Join(ConfigurationFileProvider.AppDataConfigurationDirectory, "git-ref.txt"), new MockFileData("fake"));
		var provider = new ConfigurationFileProvider(
			NullLoggerFactory.Instance,
			new ConfigurationFileSystem(fileSystem),
			skipPrivateRepositories: false,
			ConfigurationSource.Remote
		);
		// BuildAll reports the catalog's findings, so every well-known system is defined; the narrative only uses stack and serverless
		var versions = content.Versions ?? FakeVersions.Fixed;
		var basis = FakeConfiguration.CreateContext(fileSystem, versions);
		return new ConfigurationContext
		{
			Endpoints = basis.Endpoints,
			ConfigurationFileProvider = provider,
			Catalog = new GlobalCatalog(versions, products ?? basis.Catalog.Products, basis.Catalog.LegacyUrlMappings),
			SearchTuning = basis.SearchTuning
		};
	}

	private static async Task CloneAsync(
		FakeSiteContent content,
		IConfigurationContext configurationContext,
		AssemblyConfiguration assemblyConfiguration,
		IDiagnosticsCollector collector,
		CheckoutsFileSystem checkoutsFileSystem,
		ILinkIndexReader linkIndex,
		string outputRoot,
		Cancel ctx
	)
	{
		var context = new AssembleContext(
			assemblyConfiguration,
			configurationContext,
			Environment,
			collector,
			checkoutsFileSystem,
			CheckoutRoot,
			outputRoot,
			new FakeEnvironmentVariables()
		);
		var sourcer = new AssemblerRepositorySourcer(
			NullLoggerFactory.Instance,
			context,
			gitFactory: new FakeGitRepositoryFactory(content),
			linkIndexReader: linkIndex
		);
		_ = await sourcer.CloneAll(fetchLatest: false, assumeCloned: false, ctx: ctx);
	}

	public static async Task<InMemoryAssemblerSiteResult> BuildAsync(
		Cancel ctx,
		FakeSiteContent? content = null,
		MockFileSystem? fileSystem = null,
		bool assumeBuild = false,
		ProductCatalog? products = null
	) => await RunAsync(content, fileSystem, assumeBuild, products, cloneThroughGit: false, OutputStore.Memory, ctx);

	/// <summary>
	/// Builds the site after the real clone step ran on the world: the link index names the commits, a fake git writes the files of
	/// every repository, and the build reads the checkouts back, instead of the checkouts being written directly.
	/// </summary>
	public static async Task<InMemoryAssemblerSiteResult> BuildViaCloneAsync(
		Cancel ctx,
		FakeSiteContent? content = null,
		ProductCatalog? products = null,
		OutputStore store = OutputStore.Memory
	) => await RunAsync(content, null, assumeBuild: false, products, cloneThroughGit: true, store, ctx);

	private static async Task<InMemoryAssemblerSiteResult> RunAsync(
		FakeSiteContent? content,
		MockFileSystem? fileSystem,
		bool assumeBuild,
		ProductCatalog? products,
		bool cloneThroughGit,
		OutputStore store,
		Cancel ctx
	)
	{
		var scratch = store == OutputStore.Scratch ? new ScratchFolder() : null;
		try
		{
			return await RunAsync(content, fileSystem, assumeBuild, products, cloneThroughGit, scratch, ctx);
		}
		catch
		{
			scratch?.Dispose();
			throw;
		}
	}

	private static async Task<InMemoryAssemblerSiteResult> RunAsync(
		FakeSiteContent? content,
		MockFileSystem? fileSystem,
		bool assumeBuild,
		ProductCatalog? products,
		bool cloneThroughGit,
		ScratchFolder? scratch,
		Cancel ctx
	)
	{
		content ??= FakeRepositories.Default;
		fileSystem ??= new MockFileSystem();
		if (!cloneThroughGit)
		{
			content.WriteTo(fileSystem);
			fileSystem.AddFile(
				Path.Join(CheckoutRoot, CheckoutResult.LinkRegistrySnapshotFileName),
				new MockFileData(LinkJson.Serialize(content.LinkRegistry()))
			);
		}

		// the write scope of the build scopes this itself, and what is read back from the folder goes through a scope of its own
		IFileSystem? physical = scratch is null ? null : new FileSystem();
		var readBack = scratch?.Scoped();
		var outputRoot = scratch?.Path ?? OutputRoot;

		var output = new CapturingDiagnosticsOutput();
		var collector = new DiagnosticsCollector([output]);
		_ = collector.StartAsync(ctx);

		var configurationContext = CreateConfigurationContext(fileSystem, content, products);
		var assemblyConfiguration = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		// the CLI scopes to the working directory, which holds both folders
		var checkoutsFileSystem = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New(CheckoutRoot),
			output: fileSystem.DirectoryInfo.New(outputRoot),
			inner: fileSystem,
			extraRoots: [outputRoot]
		);
		// the clone step writes the link index snapshot next to the checkouts: only the build writes to the scratch folder
		var buildFileSystem = physical is null
			? checkoutsFileSystem
			: new CheckoutsFileSystem(
				fileSystem.DirectoryInfo.New(CheckoutRoot),
				output: physical.DirectoryInfo.New(outputRoot),
				inner: fileSystem,
				extraRoots: [outputRoot],
				writeInner: physical
			);

		SiteNavigation? navigation = null;
		var linkIndex = new FakeLinkIndexReader(content);
		var releaseNotes = new ReleaseNotesNotPublishedHandler();
		// the specs come from memory too, or the build would fetch them from the public distribution
		using var specs = content.Apis.Count > 0
			? new VersionIndexClient(
				new Uri("https://specs.example.test/"),
				new FakeOpenApiHandler(content.Apis),
				sleep: (_, _) => Task.CompletedTask
			)
			: null;
		var seams = new AssemblerBuildSeams
		{
			VersionIndexClient = specs,
			LinkIndexReader = linkIndex,
			ApplicationData = new ApplicationDataFileSystem(fileSystem),
			ReleaseNotesHandler = releaseNotes,
			CurrentCommit = (_, _) => FakeSiteContent.CommitSha,
			CheckoutDirectory = CheckoutRoot,
			OutputDirectory = outputRoot,
			NavigationBuilt = n => navigation = n
		};
		var service = new AssemblerBuildService(
			NullLoggerFactory.Instance,
			assemblyConfiguration,
			configurationContext,
			new NoOpCoreService(),
			new FakeEnvironmentVariables(),
			seams
		);
		var options = new AssemblerBuildOptions
		{
			Environment = Environment,
			AssumeBuild = assumeBuild,
			Exporters = new HashSet<Exporter>
			{
				Exporter.Html,
				Exporter.LLMText,
				Exporter.Configuration,
				Exporter.LinkMetadata,
				Exporter.Redirects
			}
		};

		if (cloneThroughGit)
			await CloneAsync(
				content,
				configurationContext,
				assemblyConfiguration,
				collector,
				checkoutsFileSystem,
				linkIndex,
				outputRoot,
				ctx
			);
		_ = await service.BuildAll(collector, options, buildFileSystem, ctx);
		// a build that stops at its first errors returns before it stops the collector: what was emitted is still in the channel
		await collector.StopAsync(ctx);

		var outputFileSystem = readBack ?? fileSystem;
		var files = !outputFileSystem.Directory.Exists(outputRoot)
			? []
			: outputFileSystem
				.Directory
				.EnumerateFiles(outputRoot, "*", SearchOption.AllDirectories)
				.Select(f => outputFileSystem.Path.GetRelativePath(outputRoot, f).Replace('\\', '/'))
				.Order(StringComparer.Ordinal)
				.ToArray();
		return new InMemoryAssemblerSiteResult(
			fileSystem,
			outputRoot,
			navigation,
			output.Diagnostics,
			files,
			linkIndex.Requests,
			releaseNotes.Requests,
			readBack,
			scratch
		);
	}
}

/// <summary>Serves the link index of <see cref="FakeSiteContent"/> from memory and records what the build asked for.</summary>
public sealed class FakeLinkIndexReader(FakeSiteContent content) : ILinkIndexReader
{
	private readonly IReadOnlyDictionary<string, LinkManifest> _manifests = content.LinkManifests();
	private int _requests;

	public int Requests => _requests;

	public string RegistryUrl => "https://link-index.example.test/link-index.json";

	public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default)
	{
		_ = Interlocked.Increment(ref _requests);
		return Task.FromResult(content.LinkRegistry());
	}

	public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default)
	{
		_ = Interlocked.Increment(ref _requests);
		return Task.FromResult(_manifests[key]);
	}
}

/// <summary>Answers every request with 404, as the release notes CDN does for a product without a release, and counts them.</summary>
public sealed class ReleaseNotesNotPublishedHandler : HttpMessageHandler
{
	private int _requests;

	public int Requests => _requests;

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancellationToken)
	{
		_ = Interlocked.Increment(ref _requests);
		return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
	}
}
