// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Testing.Worlds;
using Elastic.Markdown.IO;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Markdown.Tests;

/// <summary>
/// A documentation set built from a generated <see cref="DocsetSpec"/> with nothing on disk and nothing read from the
/// process: the pages live in a mock file system and the <see cref="BuildContext"/> takes the loaded definition, so no
/// <c>docset.yml</c> is read from it either.
/// </summary>
public sealed class DocsWorld
{
	private DocsWorld(CapturingCollector collector, BuildContext context, DocumentationGenerator generator)
	{
		Collector = collector;
		Context = context;
		Generator = generator;
	}

	public CapturingCollector Collector { get; }
	public BuildContext Context { get; }
	public DocumentationGenerator Generator { get; }

	public static async Task<DocsWorld> CreateAsync(DocsetSpec spec, bool navigationPreview, Cancel ctx)
	{
		var fileSystem = new MockFileSystem();
		var root = fileSystem.Path.Join(fileSystem.Path.GetPathRoot(Environment.CurrentDirectory)!, "world");
		_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.Join(root, ".git"));
		var docs = fileSystem.Directory.CreateDirectory(fileSystem.Path.Join(root, "docs"));
		foreach (var (path, markdown) in spec.Pages)
		{
			var full = fileSystem.Path.Join(docs.FullName, path);
			_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(full)!);
			fileSystem.File.WriteAllText(full, markdown);
		}

		var collector = new CapturingCollector();
		var definition = DocumentationSetLoader.LoadAndResolve(collector, spec.Yaml, docs);
		var docFs = DocumentationFileSystem.Resolve(
			docs,
			new DocumentationScopeOptions { Inner = fileSystem, ConfigurationFile = fileSystem.Path.Join(docs.FullName, "docset.yml") }
		);
		var context = new BuildContext(
			collector,
			docFs,
			TestHelpers.CreateConfigurationContext(fileSystem),
			definition,
			EmptyEnvironmentVariables.Instance
		);
		context.OverrideFeatures(f => f.With("navigation-preview", navigationPreview));
		var set = new DocumentationSet(context, NullLoggerFactory.Instance, NoopCrossLinkResolver.Instance);
		var generator = new DocumentationGenerator(set, NullLoggerFactory.Instance);
		await generator.ResolveDirectoryTree(ctx);
		return new DocsWorld(collector, context, generator);
	}
}
