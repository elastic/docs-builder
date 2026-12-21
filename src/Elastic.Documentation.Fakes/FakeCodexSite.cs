// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.IO.Abstractions.TestingHelpers;
using Elastic.Codex;
using Elastic.Codex.Building;
using Elastic.Codex.Sourcing;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Fakes;

/// <summary>What <see cref="FakeCodexSite.BuildAsync"/> produced.</summary>
public sealed record FakeCodexSiteResult(
	MockFileSystem FileSystem,
	string OutputRoot,
	IReadOnlyCollection<Diagnostic> Diagnostics,
	string[] Files
);

/// <summary>
/// Builds a codex of the repositories of a <see cref="FakeWorld"/> in memory through the real <see cref="CodexBuildService"/>: the
/// checkouts, the output and the link index live in a <see cref="MockFileSystem"/> or a fake. The repositories are spread over
/// <c>groups</c> groups. Cross links between repositories are not resolved by a codex, so build the world with
/// <see cref="FakeWorldBuilder.WithoutCrossLinks"/>.
/// </summary>
public static class FakeCodexSite
{
	public const string CloneRoot = "/codex/clone";
	public const string OutputRoot = "/codex/out";
	private const string CodexFile = "/codex/codex.yml";

	public static async Task<FakeCodexSiteResult> BuildAsync(FakeWorld world, int groups, Cancel ctx)
	{
		var fileSystem = new MockFileSystem();
		var repositories = world.Products.Products.Keys.Order(StringComparer.Ordinal).ToArray();
		var groupIds = Enumerable.Range(1, Math.Max(1, groups)).Select(g => $"group-{g}").ToArray();
		var checkouts = repositories.Select(
			(name, index) => Checkout(fileSystem, world, name, groupIds[index % groupIds.Length], index)
		).ToArray();

		var output = new CapturingDiagnosticsOutput();
		var collector = new DiagnosticsCollector([output]);
		_ = collector.StartAsync(ctx);

		var configurationContext = InMemoryAssemblerSite.CreateConfigurationContext(fileSystem, world.Content, world.Products);
		var codexFileSystem = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New(CloneRoot),
			fileSystem.DirectoryInfo.New(OutputRoot),
			fileSystem
		);
		var configuration = CodexSiteLoader.Load(CodexYaml(groupIds), CodexFile).OrThrow();
		var context = new CodexContext(
			configuration,
			fileSystem.FileInfo.New(CodexFile),
			collector,
			codexFileSystem,
			CloneRoot,
			OutputRoot
		);

		using var environment = new CodexBuildEnvironment(
			new UnreachableLinkIndex(),
			new UnreachableLinkIndex(),
			new ApplicationDataFileSystem(fileSystem),
			new ReleaseNotesNotPublishedHandler()
		);
		var service = new CodexBuildService(NullLoggerFactory.Instance, configurationContext, environment);
		_ = await service.BuildAll(context, new CodexCloneResult(checkouts, new LinkRegistry { Repositories = [] }), codexFileSystem, ctx);
		await collector.StopAsync(ctx);

		var files = !fileSystem.Directory.Exists(OutputRoot)
			? []
			: fileSystem
				.Directory
				.EnumerateFiles(OutputRoot, "*", SearchOption.AllDirectories)
				.Select(f => fileSystem.Path.GetRelativePath(OutputRoot, f).Replace('\\', '/'))
				.Order(StringComparer.Ordinal)
				.ToArray();
		return new FakeCodexSiteResult(fileSystem, OutputRoot, output.Diagnostics, files);
	}

	private static CodexCheckout Checkout(MockFileSystem fileSystem, FakeWorld world, string name, string group, int index)
	{
		var repository = $"{CloneRoot}/{name}";
		fileSystem.AddFile($"{repository}/.git/HEAD", new MockFileData("ref: refs/heads/main\n"));
		foreach (var (path, content) in world.Content.FilesOf(name))
			fileSystem.AddFile($"{repository}/docs/{path}", new MockFileData(content));
		return new CodexCheckout(
			CodexDocumentationSetReference.ForRepository(name, "main", "docs", group, null),
			fileSystem.DirectoryInfo.New(repository),
			fileSystem.DirectoryInfo.New($"{repository}/docs"),
			fileSystem.FileInfo.New($"{repository}/docs/docset.yml"),
			index.ToString("D40", CultureInfo.InvariantCulture)
		);
	}

	private static string CodexYaml(IEnumerable<string> groupIds) =>
		"title: Fake Codex\nsite_prefix: /docs\nenvironment: dev\ngroups:\n"
			+ string.Concat(groupIds.Select(id => $"  - id: {id}\n    name: {id}\n"));
}

/// <summary>Fails the build when it asks the link index for anything: a codex of a world without cross links declares none.</summary>
internal sealed class UnreachableLinkIndex : ILinkIndexReader
{
	public string RegistryUrl => "https://link-index.example.test";

	public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default) =>
		throw new InvalidOperationException("The link index was read.");

	public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) =>
		throw new InvalidOperationException("The link index was read.");
}
