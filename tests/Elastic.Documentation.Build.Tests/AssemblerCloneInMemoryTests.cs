// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Assembler;
using Elastic.Documentation.Assembler.Sourcing;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Testing.Worlds;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The assembler's clone step runs on a mock file system: the link index names the commits, a fake git writes the files, and the checkouts are read back.</summary>
public class AssemblerCloneInMemoryTests
{
	[Test]
	public async Task CloneAll_ThenGetAll_ChecksOutEveryRepositoryOfTheLinkIndexWithoutGit()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var content = FakeRepositories.Default;
		var fileSystem = new MockFileSystem();
		var collector = new CapturingCollector();
		var configurationContext = InMemoryAssemblerSite.CreateConfigurationContext(fileSystem, content);
		var assemblyConfiguration = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var checkoutsFileSystem = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New(InMemoryAssemblerSite.CheckoutRoot),
			output: fileSystem.DirectoryInfo.New(InMemoryAssemblerSite.OutputRoot),
			inner: fileSystem,
			extraRoots: [InMemoryAssemblerSite.OutputRoot]
		);
		var context = new AssembleContext(
			assemblyConfiguration,
			configurationContext,
			InMemoryAssemblerSite.Environment,
			collector,
			checkoutsFileSystem,
			InMemoryAssemblerSite.CheckoutRoot,
			InMemoryAssemblerSite.OutputRoot,
			new MockEnvironmentVariables()
		);
		var git = new FakeGitRepositoryFactory(content);
		var sourcer = new AssemblerRepositorySourcer(
			NullLoggerFactory.Instance,
			context,
			gitFactory: git,
			linkIndexReader: new FakeLinkIndexReader(content)
		);

		var cloned = await sourcer.CloneAll(fetchLatest: false, assumeCloned: false, ctx: ct);
		var read = sourcer.GetAll();

		collector.Captured.Where(d => d.Severity == Elastic.Documentation.Diagnostics.Severity.Error).Should().BeEmpty();
		cloned.Checkouts.Select(c => c.Repository.Name).Order(StringComparer.Ordinal).Should().Equal(content.Repositories);
		read.Checkouts.Select(c => c.Repository.Name).Order(StringComparer.Ordinal).Should().Equal(content.Repositories);
		read.Checkouts.Should().OnlyContain(c => c.HeadReference == FakeSiteContent.CommitSha);
		foreach (var repository in content.Repositories)
			foreach (var path in content.FilesOf(repository).Keys)
				fileSystem
					.File
					.Exists($"{InMemoryAssemblerSite.CheckoutRoot}/{repository}/docs/{path}")
					.Should()
					.BeTrue($"{repository}/{path}");
		git.Origins.Should().NotBeEmpty();
		cloned
			.Checkouts
			.Should()
			.OnlyContain(c => git.FetchedWithoutBlobs[c.Directory.FullName] == (c.Repository.CheckoutStrategy == CheckoutStrategy.Partial));
		cloned.Checkouts.Should().Contain(c => c.Repository.CheckoutStrategy == CheckoutStrategy.Partial);
	}
}
