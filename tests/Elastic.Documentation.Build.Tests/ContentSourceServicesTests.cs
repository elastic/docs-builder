// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Assembler;
using Elastic.Documentation.Assembler.ContentSources;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Publishing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>
/// The CI services that decide whether a repository publishes (<c>content-source match</c>) and whether every configured
/// repository has published (<c>content-source validate</c>) run against the link index of a world, not the real bucket.
/// </summary>
public class ContentSourceServicesTests
{
	private static (ConfigurationContext Context, AssemblyConfiguration Configuration, CheckoutsFileSystem FileSystem) Create(
		FakeSiteContent content
	)
	{
		var fileSystem = new MockFileSystem();
		var context = InMemoryAssemblerSite.CreateConfigurationContext(fileSystem, content);
		var configuration = AssemblyLoader.Create(context.ConfigurationFileProvider);
		var checkouts = new CheckoutsFileSystem(fileSystem.DirectoryInfo.New(InMemoryAssemblerSite.CheckoutRoot), inner: fileSystem);
		return (context, configuration, checkouts);
	}

	[Test]
	public async Task ValidatePublishStatus_WhenEveryRepositoryIsInTheLinkIndex_Passes(CancellationToken ct)
	{
		var content = FakeRepositories.Default;
		var (context, configuration, fileSystem) = Create(content);
		var collector = new DiagnosticsCollector([]);
		var service = new RepositoryPublishValidationService(
			NullLoggerFactory.Instance,
			configuration,
			context,
			fileSystem,
			new FakeLinkIndexReader(content)
		);

		var valid = await service.ValidatePublishStatus(collector, ct);

		valid.Should().BeTrue();
		collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task ValidatePublishStatus_WhenARepositoryIsMissingFromTheLinkIndex_NamesIt(CancellationToken ct)
	{
		var content = FakeRepositories.Default;
		var (context, configuration, fileSystem) = Create(content);
		var collector = new DiagnosticsCollector([]);
		var service = new RepositoryPublishValidationService(
			NullLoggerFactory.Instance,
			configuration,
			context,
			fileSystem,
			new WithoutRepository(new FakeLinkIndexReader(content), configuration.AvailableRepositories.Keys.First())
		);

		var valid = await service.ValidatePublishStatus(collector, ct);

		valid.Should().BeFalse();
		collector.Errors.Should().BeGreaterThan(0);
	}

	[Test]
	public async Task ShouldBuild_OfAConfiguredRepositoryAndBranch_MatchesAndAsksOnlyTheFakeIndex(CancellationToken ct)
	{
		var content = FakeRepositories.Default;
		var (context, configuration, fileSystem) = Create(content);
		var reader = new FakeLinkIndexReader(content);
		var service = new RepositoryBuildMatchingService(
			NullLoggerFactory.Instance,
			configuration,
			context,
			new NoOpCoreService(),
			fileSystem,
			reader
		);
		var repository = configuration.AvailableRepositories.Values.First(r => r.GetBranch(ContentSource.Current) == "main");

		var matches = await service.ShouldBuild(new DiagnosticsCollector([]), $"elastic/{repository.Name}", "main", ct);

		matches.Should().BeTrue();
		reader.Requests.Should().Be(1);
	}

	[Test]
	public async Task ShouldBuild_OfABranchThatIsNotConfigured_DoesNotMatch(CancellationToken ct)
	{
		var content = FakeRepositories.Default;
		var (context, configuration, fileSystem) = Create(content);
		var service = new RepositoryBuildMatchingService(
			NullLoggerFactory.Instance,
			configuration,
			context,
			new NoOpCoreService(),
			fileSystem,
			new FakeLinkIndexReader(content)
		);

		var matches = await service.ShouldBuild(new DiagnosticsCollector([]), "elastic/docs-content", "no-such-branch-at-all", ct);

		matches.Should().BeFalse();
	}

	[Test]
	public async Task ShouldBuild_OfARepositoryThatIsNotOnboarded_BuildsItSpeculativelyOnMain(CancellationToken ct)
	{
		var content = FakeRepositories.Default;
		var (context, configuration, fileSystem) = Create(content);
		var service = new RepositoryBuildMatchingService(
			NullLoggerFactory.Instance,
			configuration,
			context,
			new NoOpCoreService(),
			fileSystem,
			new FakeLinkIndexReader(content)
		);

		var onMain = await service.ShouldBuild(new DiagnosticsCollector([]), "elastic/brand-new-repository", "main", ct);
		var onFeature = await service.ShouldBuild(new DiagnosticsCollector([]), "elastic/brand-new-repository", "feature/x", ct);

		onMain.Should().BeTrue();
		onFeature.Should().BeFalse();
	}

	private sealed class WithoutRepository(ILinkIndexReader inner, string repository) : ILinkIndexReader
	{
		public string RegistryUrl => inner.RegistryUrl;

		public async Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default)
		{
			var registry = await inner.GetRegistry(cancellationToken);
			return new LinkRegistry
			{
				Repositories = registry.Repositories.Where(r => r.Key != repository).ToDictionary(r => r.Key, r => r.Value)
			};
		}

		public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) =>
			inner.GetRepositoryLinks(key, cancellationToken);
	}
}
