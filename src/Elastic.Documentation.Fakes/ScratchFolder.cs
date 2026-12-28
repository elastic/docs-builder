// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Nullean.ScopedFileSystem;

namespace Elastic.Documentation.Fakes;

/// <summary>Where a fake build keeps what it writes.</summary>
public enum OutputStore
{
	/// <summary>In the mock file system, next to the inputs. Everything the build writes stays in memory until the site is dropped.</summary>
	Memory,

	/// <summary>In a folder under the system temp folder, as a real build writes to disk, and removed when the site is disposed.</summary>
	Scratch
}

/// <summary>
/// A unique folder under the system temp folder, deleted when it is disposed and, if that never happens, when the process exits.
/// </summary>
public sealed class ScratchFolder : IDisposable
{
	private readonly IFileSystem _fileSystem;
	private int _disposed;

	public ScratchFolder(IFileSystem? fileSystem = null, string? parent = null)
	{
		_fileSystem = fileSystem ?? new FileSystem();
		Path = _fileSystem.Path.Join(parent ?? _fileSystem.Path.GetTempPath(), $"docs-fake-{Guid.NewGuid():N}");
		_ = _fileSystem.Directory.CreateDirectory(Path);
		AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
	}

	/// <summary>The full path of the folder.</summary>
	public string Path { get; }

	public bool Exists => _fileSystem.Directory.Exists(Path);

	/// <summary>The physical file system, limited to this folder: a path that leaves it is refused.</summary>
	public IFileSystem Scoped() =>
		new ScopedFileSystem(
			_fileSystem,
			new ScopedFileSystemOptions([Path])
			{
				AllowedHiddenFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".artifacts" },
				AllowedHiddenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
				{
					".doc.state",
					".pagefind-net-frontend-version"
				}
			}
		);

	private void OnProcessExit(object? sender, EventArgs e) => Dispose();

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 1)
			return;
		AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
		if (_fileSystem.Directory.Exists(Path))
			_fileSystem.Directory.Delete(Path, recursive: true);
	}
}
