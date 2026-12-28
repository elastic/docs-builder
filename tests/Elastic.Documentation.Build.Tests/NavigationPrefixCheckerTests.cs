// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Assembler;
using Elastic.Documentation.Assembler.Navigation;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Links;
using Elastic.Documentation.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The navigation prefix check reads the local links file from the file system and the published links from the link index it is given.</summary>
public class NavigationPrefixCheckerTests
{
	private const string LocalLinks = "/work/.artifacts/docs/html/links.json";

	private static (NavigationPrefixChecker Checker, CapturingDiagnosticsOutput Output, DiagnosticsCollector Collector, FakeLinkIndexReader Index) Create(
		MockFileSystem fileSystem
	)
	{
		var content = FakeRepositories.Default;
		var configurationContext = InMemoryAssemblerSite.CreateConfigurationContext(fileSystem, content);
		var output = new CapturingDiagnosticsOutput();
		var collector = new DiagnosticsCollector([output]);
		var checkouts = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New("/checkouts"),
			output: fileSystem.DirectoryInfo.New("/output"),
			inner: fileSystem,
			extraRoots: ["/work"]
		);
		var context = new AssembleContext(
			AssemblyLoader.Create(configurationContext.ConfigurationFileProvider),
			configurationContext,
			InMemoryAssemblerSite.Environment,
			collector,
			checkouts,
			"/checkouts",
			"/output"
		);
		var index = new FakeLinkIndexReader(content);
		return (new NavigationPrefixChecker(
			NullLoggerFactory.Instance,
			context,
			index,
			new ApplicationDataFileSystem(fileSystem)
		), output, collector, index);
	}

	[Test]
	public async Task CheckAllPublishedLinks_ReadsTheLinkIndexItIsGiven()
	{
		var (checker, output, collector, index) = Create(new MockFileSystem());
		_ = collector.StartAsync(TestContext.Current!.Execution.CancellationToken);

		await checker.CheckAllPublishedLinks(collector, TestContext.Current!.Execution.CancellationToken);
		await collector.StopAsync(TestContext.Current!.Execution.CancellationToken);

		index.Requests.Should().BeGreaterThan(1);
		output.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
	}

	[Test]
	public async Task CheckWithLocalLinksJson_ReadsTheFileFromTheGivenFileSystem()
	{
		var fileSystem = new MockFileSystem();
		fileSystem.AddFile(
			LocalLinks,
			new MockFileData(
				"""
				{
				  "origin": { "name": "kibana", "branch": "main", "remote": "https://github.com/elastic/kibana", "ref": "abc" },
				  "url_path_prefix": "/elastic/kibana/tree/main",
				  "cross_links": [],
				  "links": { "index.md": {} }
				}
				"""
			)
		);
		var (checker, output, collector, index) = Create(fileSystem);
		_ = collector.StartAsync(TestContext.Current!.Execution.CancellationToken);

		await checker.CheckWithLocalLinksJson(collector, "kibana", LocalLinks, TestContext.Current!.Execution.CancellationToken);
		await collector.StopAsync(TestContext.Current!.Execution.CancellationToken);

		output.Diagnostics.Select(d => d.Message).Should().NotContain(m => m.Contains("not found", StringComparison.Ordinal));
		index.Requests.Should().BeGreaterThan(1);
	}
}
