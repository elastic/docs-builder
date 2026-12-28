// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Configuration;
using Nullean.ScopedFileSystem;
using static Elastic.Documentation.Extensions.IDirectoryInfoExtensions;

namespace Elastic.Documentation.FileSystems;

/// <summary>
/// Scope over a directory containing cloned documentation checkouts. No docset anchoring, no git
/// information — the assembler reads configuration and per-clone output, not a documentation set.
/// <para>
/// Use this for the assembler and changelog commands which work with a tree of clones.
/// Use <see cref="DocumentationFileSystem"/> when you have a single documentation set with a docset anchor.
/// </para>
/// </summary>
public class CheckoutsFileSystem : ScopedFileSystem, ICheckoutsFileSystem
{
	private static readonly FileSystem Physical = new();

	/// <param name="writeInner">
	/// The file system the write scope writes to, when it is not the one the checkouts are read from. A fake build keeps its inputs in memory
	/// and writes the site to a folder on disk.
	/// </param>
	public CheckoutsFileSystem(
		IDirectoryInfo root,
		IDirectoryInfo? output = null,
		IFileSystem? inner = null,
		IEnumerable<string>? extraRoots = null,
		IFileSystem? writeInner = null
	) : base(inner ?? Physical, BuildReadOptions(root, extraRoots))
	{
		InnerFileSystem = inner ?? Physical;
		InnerWriteFileSystem = writeInner ?? InnerFileSystem;
		Write = new DocumentationWriteFileSystem(root, output, InnerWriteFileSystem);
	}

	/// <summary>
	/// This instance as a read scope. Always prefer <c>.Read</c> at call sites over passing the
	/// instance directly — a slot that wants a read scope should say so, symmetrically with <c>.Write</c>.
	/// </summary>
	public CheckoutsFileSystem Read => this;

	/// <summary>The unscoped file system this scope wraps: the physical one unless a test supplied another.</summary>
	public IFileSystem InnerFileSystem { get; }

	/// <summary>The unscoped file system the write scope writes to: <see cref="InnerFileSystem"/> unless a fake build writes the site elsewhere.</summary>
	public IFileSystem InnerWriteFileSystem { get; }

	/// <summary>Write scope for this checkout tree.</summary>
	public DocumentationWriteFileSystem Write { get; }

	private static ScopedFileSystemOptions BuildReadOptions(IDirectoryInfo root, IEnumerable<string>? extraRoots)
	{
		var fs = root.FileSystem;
		var rootPath = root.FullName;
		var roots = new List<string> { rootPath };

		// On CI (and for codex checkouts) the checkouts directory lives inside AppData
		// (e.g. /home/runner/.local/share/elastic/docs-builder/checkouts/..., or
		// AppData/codex/clone/<repo>). AddDisjointRoot keeps whichever of the two is the outer
		// path rather than dropping AppData outright, so sibling AppData directories (e.g.
		// config-runtime) stay in scope even when root itself is nested inside AppData.
		roots.AddDisjointRoot(Paths.ApplicationData.FullName, fs);

		if (extraRoots is not null)
		{
			foreach (var extra in extraRoots)
				roots.AddDisjointRoot(extra, fs);
		}

		return new ScopedFileSystemOptions([.. roots])
		{
			AllowedHiddenFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".git", ".artifacts" },
			AllowedHiddenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				".git",
				".doc.state",
				".pagefind-net-frontend-version"
			}
		};
	}

	/// <summary>
	/// Creates a scope over the current working directory root. Suitable for assembler and navigation
	/// commands that operate on the local checkout tree without a specific docset anchor.
	/// </summary>
	/// <param name="inner">The underlying filesystem. Defaults to a new <see cref="FileSystem"/> when <see langword="null"/>.</param>
	public static CheckoutsFileSystem FromWorkingDirectory(IFileSystem? inner = null) =>
		new((inner ?? Physical).DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName), inner: inner);
}
