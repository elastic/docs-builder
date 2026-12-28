// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using Elastic.Documentation.Assembler.Sourcing;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// Git repositories that run no git: a checkout writes the files of the fake repository named after the working directory
/// into its <c>docs</c> folder, and the head is the reference last checked out.
/// </summary>
public sealed class FakeGitRepositoryFactory(FakeSiteContent siteContent) : IGitRepositoryFactory
{
	private readonly ConcurrentDictionary<string, string> _heads = new(StringComparer.Ordinal);
	private readonly FakeSiteContent _siteContent = siteContent;

	/// <summary>The origins the repositories were given, by working directory.</summary>
	public ConcurrentDictionary<string, string> Origins { get; } = new(StringComparer.Ordinal);

	/// <summary>Whether the last fetch of a repository, by working directory, left out the file contents.</summary>
	public ConcurrentDictionary<string, bool> FetchedWithoutBlobs { get; } = new(StringComparer.Ordinal);

	public IGitRepository Create(IDiagnosticsCollector collector, IDirectoryInfo workingDirectory, TimeSpan? cloneTimeout = null) =>
		new FakeGitRepository(this, workingDirectory);

	private sealed class FakeGitRepository(FakeGitRepositoryFactory factory, IDirectoryInfo directory) : IGitRepository
	{
		private IFileSystem FileSystem => directory.FileSystem;
		private string GitFolder => FileSystem.Path.Join(directory.FullName, ".git");

		public void Init() => FileSystem.Directory.CreateDirectory(GitFolder);

		public bool IsInitialized() => FileSystem.Directory.Exists(GitFolder);

		public string GetCurrentCommit() =>
			factory._heads.TryGetValue(directory.FullName, out var head)
				? head
				: throw new InvalidOperationException($"'{directory.FullName}' has nothing checked out.");

		public void GitAddOrigin(string origin) => factory.Origins[directory.FullName] = origin;

		public bool Pull(string branch) => true;

		public bool Fetch(string reference, bool omitBlobs = false)
		{
			factory.FetchedWithoutBlobs[directory.FullName] = omitBlobs;
			return true;
		}

		public void EnableSparseCheckout(string[] folders) { }

		public void DisableSparseCheckout() { }

		public void Checkout(string reference)
		{
			foreach (var (path, markdown) in factory._siteContent.FilesOf(directory.Name))
			{
				var full = FileSystem.Path.Join(directory.FullName, "docs", path);
				_ = FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(full)!);
				FileSystem.File.WriteAllText(full, markdown);
			}
			factory._heads[directory.FullName] = reference;
		}
	}
}
