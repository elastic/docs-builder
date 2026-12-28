// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Isolated;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Fakes;

/// <summary>What <see cref="FakeIsolatedSite.BuildAsync"/> produced.</summary>
public sealed record FakeIsolatedSiteResult(
	MockFileSystem FileSystem,
	string OutputRoot,
	IReadOnlyCollection<Diagnostic> Diagnostics,
	string[] Files
);

/// <summary>
/// Builds one repository of a <see cref="FakeWorld"/> as a single documentation set in memory through the real
/// <see cref="IsolatedBuildService"/>, the build behind <c>docs-builder</c> with no command.
/// </summary>
public static class FakeIsolatedSite
{
	public const string OutputRoot = "/docset/out";
	private const string Root = "/docset";

	/// <param name="world">The world to take the documentation set from; build it without cross links, as nothing resolves them here.</param>
	/// <param name="repository">The repository to build. Defaults to the first product's.</param>
	public static async Task<FakeIsolatedSiteResult> BuildAsync(FakeWorld world, string? repository, Cancel ctx)
	{
		repository ??= world.Products.Products.Keys.Order(StringComparer.Ordinal).First();
		var fileSystem = new MockFileSystem();
		fileSystem.AddFile($"{Root}/.git/HEAD", new MockFileData("ref: refs/heads/main\n"));
		foreach (var (path, content) in world.Content.FilesOf(repository))
			fileSystem.AddFile($"{Root}/docs/{path}", new MockFileData(content));

		var output = new CapturingDiagnosticsOutput();
		var collector = new DiagnosticsCollector([output]);
		_ = collector.StartAsync(ctx);

		var configurationContext = InMemoryAssemblerSite.CreateConfigurationContext(fileSystem, world.Content, world.Products);
		var service = new IsolatedBuildService(
			NullLoggerFactory.Instance,
			configurationContext,
			new NoOpCoreService(),
			new FakeEnvironmentVariables(),
			new IsolatedBuildSeams
			{
				LinkIndexReader = new FakeLinkIndexReader(world.Content),
				ApplicationData = new ApplicationDataFileSystem(fileSystem),
				ReleaseNotesHandler = new ReleaseNotesNotPublishedHandler()
			}
		);
		var docFs = DocumentationFileSystem.Resolve(
			fileSystem.DirectoryInfo.New($"{Root}/docs"),
			new DocumentationScopeOptions { Inner = fileSystem, InnerWrite = fileSystem, Output = OutputRoot }
		);
		_ = await service.BuildFrom(collector, new IsolatedBuildOptions { SkipApi = true }, docFs, ctx);
		await collector.StopAsync(ctx);

		var files = !fileSystem.Directory.Exists(OutputRoot)
			? []
			: fileSystem
				.Directory
				.EnumerateFiles(OutputRoot, "*", SearchOption.AllDirectories)
				.Select(f => fileSystem.Path.GetRelativePath(OutputRoot, f).Replace('\\', '/'))
				.Order(StringComparer.Ordinal)
				.ToArray();
		return new FakeIsolatedSiteResult(fileSystem, OutputRoot, output.Diagnostics, files);
	}
}
