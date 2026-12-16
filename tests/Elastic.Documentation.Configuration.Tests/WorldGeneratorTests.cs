// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.Testing.Worlds;

namespace Elastic.Documentation.Configuration.Tests;

/// <summary>The generators the world is built from produce inputs the real loaders accept, so a failure in a rendering test is about rendering.</summary>
public class WorldGeneratorTests
{
	private static IEnumerable<FileRef> Files(IEnumerable<ITableOfContentsItem> items) =>
		items.SelectMany(
			item => item is FileRef file ? [file, .. Files(file.Children)] : item is FolderRef folder ? Files(folder.Children) : []
		);

	[Test]
	public void Docsets_LoadWithoutFindings_AndTheTableOfContentsNamesEveryPage() =>
		DocsetGen.Docsets.Sample(
			docset =>
			{
				var fileSystem = new MockFileSystem();
				var root = fileSystem.Path.Join(fileSystem.Path.GetPathRoot(Environment.CurrentDirectory)!, "docs");
				_ = fileSystem.Directory.CreateDirectory(root);
				foreach (var (path, markdown) in docset.Pages)
				{
					var file = fileSystem.Path.Join(root, path);
					_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(file)!);
					fileSystem.File.WriteAllText(file, markdown);
				}
				var collector = new CapturingCollector();

				var definition = DocumentationSetLoader.LoadAndResolve(collector, docset.Yaml, fileSystem.DirectoryInfo.New(root));

				collector.Captured.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty(docset.Yaml);
				definition.Project.Should().Be(docset.Project);
				Files(definition.TableOfContents)
					.Select(f => f.PathRelativeToDocumentationSet.ToString())
					.Should()
					.BeEquivalentTo(docset.Pages.Keys);
			},
			iter: 50,
			seed: Gen.Seed.Single()
		);

	[Test]
	public void Codexes_ReadWithoutFindings() =>
		CodexGen.Configurations.Sample(
			yaml =>
			{
				var result = CodexSiteLoader.Load(yaml, "codex.yml");

				result.Findings().Should().BeEmpty(yaml);
			},
			iter: 50,
			seed: Gen.Seed.Single()
		);

	[Test]
	public void FeatureFlags_ReportEveryGeneratedValue_ReadFromAnEmptyEnvironment() =>
		FeatureFlagsGen.Values.Sample(
			values =>
			{
				var flags = new FeatureFlags([with(values)], EmptyEnvironmentVariables.Instance);

				flags.EnabledKeys().Should().Equal(values.Where(v => v.Value).Select(v => v.Key).Order(StringComparer.Ordinal));
			},
			iter: 50,
			seed: Gen.Seed.Single()
		);
}
