// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;

namespace Elastic.Documentation.Build.Tests;

public class BuildContextDefinitionTests
{
	[Test]
	public void BuildContext_FromADefinition_TakesItWithoutReadingDocsetYml()
	{
		var fileSystem = new MockFileSystem();
		var root = fileSystem.Path.Join(fileSystem.Path.GetPathRoot(Environment.CurrentDirectory)!, "world");
		_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.Join(root, ".git"));
		var docs = fileSystem.Directory.CreateDirectory(fileSystem.Path.Join(root, "docs"));
		var collector = new DiagnosticsCollector([]);
		var definition = DocumentationSetLoader.LoadAndResolve(collector, "project: lorem\ntoc:\n  - file: index.md\n", docs);
		var documentationFileSystem = DocumentationFileSystem.Resolve(
			docs,
			new DocumentationScopeOptions { Inner = fileSystem, ConfigurationFile = fileSystem.Path.Join(docs.FullName, "docset.yml") }
		);

		var context = new BuildContext(collector, documentationFileSystem, TestHelpers.CreateConfigurationContext(fileSystem), definition);

		fileSystem
			.File
			.Exists(context.ConfigurationPath.FullName)
			.Should()
			.BeFalse("no docset.yml was written, the definition is all there is");
		context.Definition.Should().BeSameAs(definition);
		context.Configuration.Project.Should().Be("lorem");
	}

	[Test]
	public void EmitCrossLink_TwoContextsSharingACollector_EachKeepsItsOwnLinks()
	{
		var fileSystem = new MockFileSystem();
		var collector = new DiagnosticsCollector([]);

		BuildContext Create(string name)
		{
			var root = fileSystem.Path.Join(fileSystem.Path.GetPathRoot(Environment.CurrentDirectory)!, name);
			_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.Join(root, ".git"));
			var docs = fileSystem.Directory.CreateDirectory(fileSystem.Path.Join(root, "docs"));
			var definition = DocumentationSetLoader.LoadAndResolve(collector, "project: lorem\ntoc:\n  - file: index.md\n", docs);
			var documentationFileSystem = DocumentationFileSystem.Resolve(
				docs,
				new DocumentationScopeOptions { Inner = fileSystem, ConfigurationFile = fileSystem.Path.Join(docs.FullName, "docset.yml") }
			);
			return new BuildContext(collector, documentationFileSystem, TestHelpers.CreateConfigurationContext(fileSystem), definition);
		}

		var first = Create("first");
		var second = Create("second");

		first.EmitCrossLink("elasticsearch://a.md");
		second.EmitCrossLink("kibana://b.md");

		first.CrossLinks.Should().BeEquivalentTo(["elasticsearch://a.md"]);
		second.CrossLinks.Should().BeEquivalentTo(["kibana://b.md"]);
		collector.CrossLinks.Should().BeEquivalentTo(["elasticsearch://a.md", "kibana://b.md"]);
	}
}
