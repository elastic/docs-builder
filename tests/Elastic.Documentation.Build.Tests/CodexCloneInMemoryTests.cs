// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Codex;
using Elastic.Codex.Sourcing;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The codex clone runs through the real <see cref="CodexCloneService"/> with a fake git: nothing starts a process.</summary>
public class CodexCloneInMemoryTests
{
	private static readonly string Clones = Path.GetFullPath("/codex/clone");
	private static readonly string CodexFile = Path.GetFullPath("/codex/codex.yml");

	private sealed class FakeGitFactory : ICodexGitRepositoryFactory
	{
		public ConcurrentBag<string> Fetched { get; } = [];

		public ICodexGitRepository Create(IDiagnosticsCollector collector, IDirectoryInfo workingDirectory) =>
			new FakeGit(this, workingDirectory);
	}

	private sealed class FakeGit(FakeGitFactory factory, IDirectoryInfo directory) : ICodexGitRepository
	{
		private bool _checkedOut;

		public string GetCurrentCommit() => "1".PadLeft(40, '0');
		public bool HasHead() =>
			_checkedOut || directory.FileSystem.File.Exists(directory.FileSystem.Path.Join(directory.FullName, "docs/docset.yml"));
		public void Init() => directory.FileSystem.Directory.CreateDirectory(directory.FileSystem.Path.Join(directory.FullName, ".git"));
		public bool IsInitialized() => directory.FileSystem.Directory.Exists(directory.FileSystem.Path.Join(directory.FullName, ".git"));
		public void GitAddOrigin(string origin) { }

		public void Fetch(string reference) => factory.Fetched.Add($"{directory.Name}@{reference}");

		public void Checkout(string reference)
		{
			var fs = directory.FileSystem;
			_ = fs.Directory.CreateDirectory(fs.Path.Join(directory.FullName, "docs"));
			fs.File.WriteAllText(
				fs.Path.Join(directory.FullName, "docs/docset.yml"),
				$"project: '{directory.Name}'\nregistry: dev\ntoc:\n  - file: index.md\n"
			);
			fs.File.WriteAllText(fs.Path.Join(directory.FullName, "docs/index.md"), $"# {directory.Name}\n");
			_checkedOut = true;
		}
	}

	private static LinkRegistryEntry Entry(string repository) =>
		new()
		{
			Repository = repository,
			Branch = "main",
			ETag = "etag",
			Path = $"elastic/{repository}/main/links.json",
			GitReference = $"ref-{repository}",
			UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
		};

	private sealed class Registry(params string[] repositories) : ILinkIndexReader
	{
		public string RegistryUrl => "https://link-index.example.test";

		public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default) =>
			Task.FromResult(new LinkRegistry
			{
				Repositories = repositories.ToDictionary(r => r, r => new Dictionary<string, LinkRegistryEntry> { ["main"] = Entry(r) })
			});

		public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) =>
			throw new InvalidOperationException(key);
	}

	[Test]
	public async Task CloneAll_ChecksOutEveryRepositoryOfTheLinkIndexWithoutGit()
	{
		var fileSystem = new MockFileSystem();
		var capturing = new CapturingDiagnosticsOutput();
		var collector = new DiagnosticsCollector([capturing]);
		_ = collector.StartAsync(TestContext.Current!.Execution.CancellationToken);
		var configuration = CodexSiteLoader.Load("title: Test Codex\nsite_prefix: /docs\nenvironment: dev\n", CodexFile).OrThrow();
		var codexFileSystem = new CheckoutsFileSystem(
			fileSystem.DirectoryInfo.New(Clones),
			fileSystem.DirectoryInfo.New("/codex/out"),
			fileSystem
		);
		var context = new CodexContext(configuration, fileSystem.FileInfo.New(CodexFile), collector, codexFileSystem, Clones, "/codex/out");
		var git = new FakeGitFactory();
		var service = new CodexCloneService(NullLoggerFactory.Instance, new Registry("alpha", "beta"), git);

		var result = await service.CloneAll(
			context,
			fetchLatest: false,
			assumeCloned: false,
			TestContext.Current!.Execution.CancellationToken
		);

		await collector.StopAsync(TestContext.Current!.Execution.CancellationToken);
		capturing.Diagnostics.Select(d => d.Message).Should().BeEmpty();
		result.Checkouts.Select(c => c.Reference.Name).Should().BeEquivalentTo(["alpha", "beta"]);
		git.Fetched.Should().BeEquivalentTo(["alpha@ref-alpha", "beta@ref-beta"]);
		fileSystem.File.Exists($"{Clones}/alpha/docs/docset.yml").Should().BeTrue();
	}
}
