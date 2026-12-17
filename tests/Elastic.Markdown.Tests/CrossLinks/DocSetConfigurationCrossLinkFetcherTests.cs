// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Markdown.Tests.CrossLinks;

/// <summary>
/// What <see cref="DocSetConfigurationCrossLinkFetcher"/> records when a link index cannot be read. The reader is a fake,
/// and the <c>links.json</c> cache lives in a mock file system, so nothing leaves the process.
/// </summary>
public class DocSetConfigurationCrossLinkFetcherTests
{
	private sealed class FakeReader(Func<LinkRegistry> registry, Func<string, LinkManifest> links) : ILinkIndexReader
	{
		public string RegistryUrl => "https://registry.example.test";

		public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default) => Task.FromResult(registry());

		public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) => Task.FromResult(links(key));
	}

	private static LinkRegistry RegistryOf(params string[] repositories) =>
		new()
		{
			Repositories = repositories.ToDictionary(
				repository => repository,
				repository => new Dictionary<string, LinkRegistryEntry>
				{
					["main"] = new()
					{
						Repository = repository,
						Branch = "main",
						ETag = $"etag-{repository}",
						Path = $"elastic/{repository}/main/links.json",
						GitReference = "ref"
					}
				}
			)
		};

	private static LinkManifest LinksOf(string repository) =>
		LinkLoader.ReadManifest(
			$$"""
		{
		  "origin": { "branch": "main", "remote": "https://github.com/example-org/{{repository}}", "ref": "abc" },
		  "url_path_prefix": "/elastic/{{repository}}/tree/main",
		  "cross_links": [],
		  "links": { "index.md": {} }
		}
		""",
			"links.json"
		);

	private static ConfigurationFile Configuration(params string[] crossLinks)
	{
		var yaml = "project: test\ncross_links:\n"
			+ string.Join('\n', crossLinks.Select(link => $"  - {link}"))
			+ "\ntoc:\n- file: index.md\n";
		var fileSystem = new MockFileSystem(
			new Dictionary<string, MockFileData> { ["docs/docset.yml"] = new(yaml), ["docs/index.md"] = new("# Test") },
			new MockFileSystemOptions { CurrentDirectory = Paths.WorkingDirectoryRoot.FullName }
		);
		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var context = new BuildContext(
			new TestDiagnosticsCollector(),
			TestHelpers.CreateDocumentationFileSystem(fileSystem),
			configurationContext
		);
		return context.Configuration;
	}

	private static Task<FetchedCrossLinks> FetchAsync(ConfigurationFile configuration, ILinkIndexReader reader) =>
		new DocSetConfigurationCrossLinkFetcher(
			NullLoggerFactory.Instance,
			configuration,
			reader,
			fileSystem: new ApplicationDataFileSystem(new MockFileSystem())
		).FetchCrossLinks(TestContext.Current!.Execution.CancellationToken);

	[Test]
	public async Task FetchCrossLinks_WhenTheRegistryCannotBeFetched_RecordsARegistryFailureForEveryRepository()
	{
		var reader = new FakeReader(() => throw new InvalidOperationException("offline"), LinksOf);

		var fetched = await FetchAsync(Configuration("alpha", "beta"), reader);

		fetched.IsComplete.Should().BeFalse();
		fetched.FetchFailures.Keys.Should().BeEquivalentTo(["alpha", "beta"]);
		fetched.FetchFailures.Values.Should().AllBeOfType<RegistryUnavailable>().And.OnlyContain(failure => failure.Reason == "offline");
		new CrossLinkResolver(fetched).Resolve(new Uri("alpha://index.md", UriKind.Absolute)).ResolvedUri().Should().NotBeNull();
	}

	/// <summary>
	/// Law: the registry hints of a build are those of the repositories it declares. The registry holds every repository, so a legacy entry of one this
	/// build never reads would add the same hint to every build.
	/// </summary>
	[Test]
	[Arguments("alpha", false)]
	[Arguments("zeta", true)]
	public async Task FetchCrossLinks_ALegacyRegistryEntry_IsHintedOnlyWhenTheBuildDeclaresItsRepository(string declared, bool hinted)
	{
		var registry = RegistryOf("alpha", "zeta");
		registry.Repositories["zeta"]["main"] = registry.Repositories["zeta"]["main"] with
		{
			GitReference = LinkRegistryEntry.UnknownGitReference
		};
		var reader = new FakeReader(() => registry, LinksOf);

		var fetched = await FetchAsync(Configuration(declared), reader);

		fetched.LinkHints.Select(h => h.RuleId).Contains(LinkRegistryConstraints.Ids.RegistryEntryGitRefKnown).Should().Be(hinted);
		fetched.LinkHints.Should().OnlyContain(h => h.Severity == Severity.Hint);
	}

	[Test]
	public async Task FetchCrossLinks_ThreeRepositoriesWithAFailingMiddleOne_LoadsTheOthersAndNamesTheFailure()
	{
		var reader = new FakeReader(
			() => RegistryOf("alpha", "beta", "gamma"),
			key => key.Contains("beta", StringComparison.Ordinal)
				? throw new InvalidOperationException("links.json missing")
				: LinksOf(key.Contains("alpha", StringComparison.Ordinal) ? "alpha" : "gamma")
		);

		var fetched = await FetchAsync(Configuration("alpha", "beta", "gamma"), reader);

		fetched.FetchFailures.Keys.Should().BeEquivalentTo(["beta"]);
		fetched.FetchFailures["beta"].Should().BeOfType<RepositoryUnavailable>().Which.Reason.Should().Be("links.json missing");
		fetched.LinkIndexEntries.Keys.Should().BeEquivalentTo(["alpha", "gamma"]);
	}

	[Test]
	public async Task FetchCrossLinks_ARepositoryTheRegistryDoesNotList_IsReportedAsNotInTheIndex()
	{
		var reader = new FakeReader(() => RegistryOf("alpha"), LinksOf);

		var fetched = await FetchAsync(Configuration("alpha", "missing"), reader);

		fetched
			.FetchFailures["missing"]
			.Should()
			.BeOfType<RepositoryUnavailable>()
			.Which
			.Reason
			.Should()
			.Be("Repository missing not found in link index");
		fetched.LinkIndexEntries.Keys.Should().BeEquivalentTo(["alpha"]);
	}

	[Test]
	public async Task FetchCrossLinks_WhenOneRepositoryFails_TheOthersStillLoad()
	{
		var reader = new FakeReader(
			() => RegistryOf("alpha", "beta"),
			key => key.Contains("beta", StringComparison.Ordinal)
				? throw new InvalidOperationException("links.json missing")
				: LinksOf("alpha")
		);

		var fetched = await FetchAsync(Configuration("alpha", "beta"), reader);

		fetched.IsComplete.Should().BeFalse();
		fetched.FetchFailures.Keys.Should().BeEquivalentTo(["beta"]);
		fetched.FetchFailures["beta"].Should().BeOfType<RepositoryUnavailable>();
		fetched.LinkReferences["alpha"].Links.Should().ContainKey("index.md");

		var resolver = new CrossLinkResolver(fetched);
		resolver.Resolve(new Uri("alpha://index.md", UriKind.Absolute)).ResolvedUri().Should().NotBeNull();
		resolver.UnvalidatedRepositories.Should().BeEmpty();
		_ = resolver.Resolve(new Uri("beta://index.md", UriKind.Absolute));
		resolver.UnvalidatedRepositories.Should().BeEquivalentTo(["beta"]);
	}

	[Test]
	public async Task FetchCrossLinks_WhenARepositoryReadIsCancelled_PropagatesTheCancellation()
	{
		var reader = new FakeReader(() => RegistryOf("alpha"), _ => throw new OperationCanceledException());

		var act = () => FetchAsync(Configuration("alpha"), reader);

		_ = await act.Should().ThrowAsync<OperationCanceledException>();
	}

	[Test]
	public async Task FetchCrossLinks_WhenARepositoryIsDeclaredTwice_KeepsTheFirstEntryAsLoaded()
	{
		var reader = new FakeReader(() => RegistryOf("alpha"), _ => LinksOf("alpha"));

		var fetched = await FetchAsync(Configuration("alpha", "alpha"), reader);

		fetched.IsComplete.Should().BeTrue();
		fetched.FetchFailures.Should().BeEmpty();
		fetched.LinkReferences["alpha"].Links.Should().ContainKey("index.md");
	}
}
