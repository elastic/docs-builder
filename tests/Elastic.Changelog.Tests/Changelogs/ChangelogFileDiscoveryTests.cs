// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using FakeItEasy;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// Discovery skips bundles and keeps entries. An entry whose text mentions <c>entries:</c> and <c>products:</c> is still an entry.
/// These tests use the in-memory file system only.
/// </summary>
public class ChangelogFileDiscoveryTests : ChangelogTestBase
{
	private readonly string _dir;

	// language=yaml
	private const string EntryMentioningBundleKeys =
		"""
		title: Document the bundle layout
		type: feature
		description: |
		  A bundle lists entries:
		    - file: a.yaml
		  and its products:
		    - product: elasticsearch
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/1001
		""";

	// language=yaml
	private const string Bundle =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		entries:
		  - file:
		      name: 1001.yaml
		      checksum: abc
		""";

	// language=yaml
	private const string BundleWhoseEntriesMentionTheWords =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		entries:
		  - title: Document the bundle layout
		    type: feature
		    description: |
		      A bundle lists entries:
		      and its products:
		""";

	public ChangelogFileDiscoveryTests() => _dir = Directory();

	private string Directory()
	{
		var dir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir);
		return dir;
	}

	private void Write(string name, string content) => FileSystem.File.WriteAllText(FileSystem.Path.Join(_dir, name), content);

	private async Task<string[]> Discover(string output = "out.yaml")
	{
		var discovery = new ChangelogFileDiscovery(FileSystem, NullLogger.Instance);
		var files = await discovery.DiscoverChangelogFilesAsync(
			_dir,
			FileSystem.Path.Join(_dir, output),
			TestContext.Current!.Execution.CancellationToken
		);
		return [.. files.OrThrow().Select(FileSystem.Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)!];
	}

	[Test]
	public async Task Discover_EntryMentioningBundleKeysInItsText_IsKept()
	{
		Write("1001.yaml", EntryMentioningBundleKeys);

		(await Discover()).Should().Equal("1001.yaml");
	}

	[Test]
	public async Task Discover_BundlesAndAmends_AreSkipped()
	{
		Write("1001.yaml", EntryMentioningBundleKeys);
		Write("9.3.0.yaml", Bundle);
		Write("9.3.0.amend-1.yaml", Bundle);
		Write("9.3.1.yml", BundleWhoseEntriesMentionTheWords);

		(await Discover()).Should().Equal("1001.yaml");
	}

	[Test]
	public async Task Discover_TheOutputFile_IsSkipped()
	{
		Write("1001.yaml", EntryMentioningBundleKeys);
		Write("out.yaml", EntryMentioningBundleKeys);

		(await Discover()).Should().Equal("1001.yaml");
	}

	[Test]
	public async Task Discover_FileThatIsNotYamlAndMentionsBundleKeys_IsStillSkipped()
	{
		Write("broken.yaml", "entries: [\nproducts:\n  - {");
		Write("plain.yaml", "title: [unclosed\n");

		(await Discover()).Should().Equal("plain.yaml");
	}

	[Test]
	public async Task BundleAll_EntryMentioningBundleKeys_IsBundled()
	{
		Write("1001.yaml", EntryMentioningBundleKeys);
		var output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem);

		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments { Directory = _dir, All = true, Output = output },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		(await FileSystem.File.ReadAllTextAsync(output, TestContext.Current!.Execution.CancellationToken)).Should().Contain(
			"Document the bundle layout"
		);
	}

	[Test]
	public async Task RemoveAll_EntryMentioningBundleKeys_IsRemoved()
	{
		Write("1001.yaml", EntryMentioningBundleKeys);
		Write("9.3.0.yaml", Bundle);
		var service = new ChangelogRemoveService(LoggerFactory, FileSystem);

		var result = await service.RemoveChangelogs(
			Collector,
			new ChangelogRemoveArguments { Directory = _dir, All = true },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		FileSystem.File.Exists(FileSystem.Path.Join(_dir, "1001.yaml")).Should().BeFalse();
		FileSystem.File.Exists(FileSystem.Path.Join(_dir, "9.3.0.yaml")).Should().BeTrue();
	}

	[Test]
	[Arguments(typeof(IOException))]
	[Arguments(typeof(UnauthorizedAccessException))]
	public async Task Discover_FileThatCannotBeRead_IsUnreadableNamingEveryUnreadableFile(Type failure)
	{
		Write("1001.yaml", EntryMentioningBundleKeys);
		Write("1002.yaml", EntryMentioningBundleKeys);
		Write("1003.yaml", EntryMentioningBundleKeys);
		var unreadable = FileSystem.Path.Join(_dir, "1002.yaml");
		var file = A.Fake<IFile>(o => o.Wrapping(FileSystem.File));
		_ = A.CallTo(() => file.ReadAllTextAsync(unreadable, A<CancellationToken>._)).Throws(
			(Exception)Activator.CreateInstance(failure, "denied")!
		);
		var fileSystem = A.Fake<IChangelogFileSystem>(o => o.Wrapping(FileSystem));
		_ = A.CallTo(() => fileSystem.File).Returns(file);

		var result = await new ChangelogFileDiscovery(fileSystem, NullLogger.Instance).DiscoverChangelogFilesAsync(
			_dir,
			FileSystem.Path.Join(_dir, "out.yaml"),
			TestContext.Current!.Execution.CancellationToken
		);

		(result is Unreadable<IReadOnlyList<string>>).Should().BeTrue();
		result
			.Findings()
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.Match<Diagnostic>(
				d => d.Severity == Severity.Error && d.File == unreadable && d.Message.Contains("'1002.yaml'") && d.Message.Contains(
					"denied"
				)
			);
	}
}
