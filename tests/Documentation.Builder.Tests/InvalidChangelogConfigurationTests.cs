// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions.TestingHelpers;
using Actions.Core.Services;
using AwesomeAssertions;
using Documentation.Builder.Commands;
using Documentation.Builder.Commands.ReleaseAutomation;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Search;
using Elastic.Documentation.Versions;
using FakeItEasy;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nullean.Snapshots;

namespace Documentation.Builder.Tests;

/// <summary>
/// An invalid changelog.yml is a global precondition: a command that reads it reports the loader's errors once, exits non-zero
/// and does nothing else. Each test runs one command against an in-memory file system and no network.
/// </summary>
public class InvalidChangelogConfigurationTests
{
	// The loader's only finding: the retired top-level key. Anything the command did after the load would add to or repeat it.
	private const string InvalidConfiguration = """
		block:
		  create:
		    exclude: ">non-issue"
		""";

	private sealed class RecordingCollector() : DiagnosticsCollector([])
	{
		private readonly List<Diagnostic> _diagnostics = [];
		public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

		public override void Write(Diagnostic diagnostic)
		{
			IncrementSeverityCount(diagnostic);
			_diagnostics.Add(diagnostic);
		}

		public override DiagnosticsCollector StartAsync(Cancel ctx) => this;
		public override Task StopAsync(Cancel cancellationToken) => Task.CompletedTask;
	}

	private sealed class NoEnvironment : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) => null;
		public bool IsRunningOnCI => false;
	}

	private sealed class Harness
	{
		private readonly string _root = Paths.WorkingDirectoryRoot.FullName;

		public RecordingCollector Collector { get; } = new();
		public ILoggerFactory Logs { get; } = NullLoggerFactory.Instance;
		public ICoreService Core { get; } = A.Fake<ICoreService>();
		public IConfigurationContext Context { get; }
		public ChangelogFileSystem FileSystem { get; }
		public MockFileSystem Mock { get; }
		public string ConfigPath { get; }
		public FileInfo Config => new(ConfigPath);

		public Harness()
		{
			Mock = new MockFileSystem(new MockFileSystemOptions { CurrentDirectory = _root });
			FileSystem = ChangelogFileSystem.FromWorkingDirectory(Mock);
			ConfigPath = FileSystem.Path.Join(_root, "docs", "changelog.yml");
			FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(ConfigPath)!);
			FileSystem.File.WriteAllText(ConfigPath, InvalidConfiguration);
			Context = CreateContext(Mock);
			FilesAtStart = FilesNow();
		}

		public string Diagnostics() =>
			string.Join(
				'\n',
				Collector.Diagnostics.Select(d => $"{d.Severity} {d.File?.Replace(_root, "{root}").Replace('\\', '/')} {d.Message}")
			);

		public IReadOnlyList<string> FilesAtStart { get; private set; } = [];

		public IReadOnlyList<string> FilesNow() => [.. Mock.AllFiles.Order(StringComparer.Ordinal)];

		private static ConfigurationContext CreateContext(MockFileSystem mock)
		{
			var versions = new VersioningSystemCatalog
			{
				VersioningSystems = new Dictionary<VersioningSystemId, VersioningSystem>
				{
					[VersioningSystemId.Stack] = new()
					{
						Id = VersioningSystemId.Stack,
						Current = new SemVersion(9, 2, 0),
						Base = new SemVersion(9, 2, 0)
					}
				}
			};
			var products = new Dictionary<string, Product>
			{
				["elasticsearch"] = new()
				{
					Id = "elasticsearch",
					DisplayName = "Elasticsearch",
					VersioningSystem = versions.GetVersioningSystem(VersioningSystemId.Stack)
				}
			};
			return new ConfigurationContext
			{
				Endpoints = new DocumentationEndpoints { Elasticsearch = ElasticsearchEndpoint.Default },
				ConfigurationFileProvider = new ConfigurationFileProvider(
					NullLoggerFactory.Instance,
					CheckoutsFileSystem.FromWorkingDirectory(mock)
				),
				Catalog = new GlobalCatalog(
					versions,
					new ProductCatalog { Products = products.ToFrozenDictionary() },
					new LegacyUrlMappingCatalog { Mappings = [] }
				),
				SearchTuning = new SearchTuning { Synonyms = [], Rules = [], DiminishTerms = [] }
			};
		}
	}

	private static void AssertStopped(Harness h, int exitCode)
	{
		exitCode.Should().Be(1);
		h
			.Diagnostics()
			.Should()
			.MatchInlineSnapshot(
				"Error {root}/docs/changelog.yml 'block' is no longer supported. Rename to 'rules'. See changelog.example.yml."
			);
		h.FilesNow().Should().BeEquivalentTo(h.FilesAtStart, "nothing is written or deleted on the strength of an invalid configuration");
		A.CallTo(h.Core).MustNotHaveHappened();
	}

	private static CancellationToken Token => TestContext.Current!.Execution.CancellationToken;

	[Test]
	public async Task Add_InvalidConfiguration_StopsWithTheLoadersErrorsOnce()
	{
		var h = new Harness();
		var commands = new ChangelogAddCommands(h.Logs, h.Collector, h.Context) { FileSystem = h.FileSystem };

		AssertStopped(h, await commands.Add(prs: "1", config: h.Config, title: "Title", type: "feature", ct: Token));
	}

	[Test]
	public async Task File_InvalidConfiguration_StopsWithTheLoadersErrorsOnce()
	{
		var h = new Harness();
		var commands = new ChangelogFileCommands(h.Logs, h.Collector, h.Context, h.Core, new NoEnvironment()) { FileSystem = h.FileSystem };

		AssertStopped(
			h,
			await commands.Generate(
				1,
				h.Config,
				owner: "acme",
				repo: "widgets",
				prTitle: "Title",
				prLabels: "bug",
				headRef: "main",
				headSha: "abc",
				ct: Token
			)
		);
	}

	[Test]
	public async Task Upload_InvalidConfiguration_StopsWithTheLoadersErrorsOnce()
	{
		var h = new Harness();
		var commands = new ChangelogCiCommands(h.Logs, h.Collector, h.Context, new NoEnvironment()) { FileSystem = h.FileSystem };

		AssertStopped(h, await commands.Upload("changelog", target: "s3", s3BucketName: "bucket", config: h.Config, ct: Token));
	}

	[Test]
	public async Task Remove_ReleaseVersionWithInvalidConfiguration_StopsBeforeAskingGitHub()
	{
		var h = new Harness();
		var commands = new ChangelogCommands(h.Logs, h.Collector, h.Context, h.Core, new NoEnvironment()) { FileSystem = h.FileSystem };

		AssertStopped(h, await commands.Remove(releaseVersion: "v1.0.0", config: h.Config, ct: Token));
	}

	[Test]
	public async Task Bundle_ReleaseVersionWithInvalidConfiguration_StopsBeforeAskingGitHub()
	{
		var h = new Harness();
		var commands = new ChangelogCommands(h.Logs, h.Collector, h.Context, h.Core, new NoEnvironment()) { FileSystem = h.FileSystem };

		AssertStopped(h, await commands.Bundle(releaseVersion: "v1.0.0", config: h.Config, noCache: true, ct: Token));
	}

	[Test]
	public async Task ReleaseAdhoc_InvalidConfiguration_StopsWithTheLoadersErrorsOnce()
	{
		var h = new Harness();
		var commands = new ReleaseCommands(h.Logs, h.Collector, h.Context, h.Core) { FileSystem = h.FileSystem };

		AssertStopped(h, await commands.Adhoc("acme/widgets", "v1.0.0", h.Config, ct: Token));
	}

	[Test]
	public async Task ReleaseNote_InvalidConfiguration_StopsWithTheLoadersErrorsOnce()
	{
		var h = new Harness();
		var commands = new ReleaseCommands(h.Logs, h.Collector, h.Context, h.Core) { FileSystem = h.FileSystem };

		AssertStopped(h, await commands.Note(config: h.Config, title: "Title", type: "feature", ct: Token));
	}
}
