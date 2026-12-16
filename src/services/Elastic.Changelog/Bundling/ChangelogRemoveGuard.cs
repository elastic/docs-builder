// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;

namespace Elastic.Changelog.Bundling;

/// <summary>A file <c>changelog remove</c> refuses to delete, and why.</summary>
public record RemoveGuardViolation(string File, string Message);

/// <summary>
/// Decides which files <c>changelog remove</c> may delete: only files under the resolved directory
/// (subdirectories included), and never the changelog configuration file.
/// </summary>
public class ChangelogRemoveGuard(IFileSystem fileSystem)
{
	private const int MaxLinkDepth = 16;
	private static readonly string[] ConfigFileNames = ["changelog.yml", "changelog.yaml"];

	/// <summary>Returns one violation per offending file; an empty list means every file may be deleted.</summary>
	/// <param name="files">The files selected for deletion.</param>
	/// <param name="directory">The resolved changelog directory.</param>
	/// <param name="configPaths">Paths that identify the changelog configuration file, such as <c>--config</c>.</param>
	public IReadOnlyList<RemoveGuardViolation> Check(IEnumerable<string> files, string directory, IEnumerable<string?> configPaths)
	{
		var root = fileSystem.Path.GetFullPath(directory);
		var configs = configPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => fileSystem.Path.GetFullPath(p!)).ToList();

		var violations = new List<RemoveGuardViolation>();
		foreach (var file in files)
		{
			var full = fileSystem.Path.GetFullPath(file);
			if (IsConfigFile(full, configs))
				violations.Add(
					new RemoveGuardViolation(file, "This is the changelog configuration file, not a changelog entry. Nothing was removed.")
				);
			else if (!IsUnder(root, full) || EscapesThroughLink(root, full))
				violations.Add(new RemoveGuardViolation(file, $"This file is outside the directory {root}. Nothing was removed."));
		}

		return violations;
	}

	private bool IsConfigFile(string fullPath, List<string> configs)
	{
		var name = fileSystem.Path.GetFileName(fullPath);
		return ConfigFileNames.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))
			|| configs.Any(c => PathComparer.Equals(c, fullPath));
	}

	/// <summary>True when the file, once every link on its path is followed, lies outside the directory.</summary>
	private bool EscapesThroughLink(string root, string fullPath) =>
		Canonical(fullPath) is not { } real || !IsUnder(Canonical(root) ?? root, real);

	/// <summary>
	/// The path with every link on it resolved, folder by folder, so a link whose target passes through another link is followed too.
	/// Returns null when a link cannot be followed or the chain is too long, which callers treat as outside.
	/// </summary>
	private string? Canonical(string fullPath, int depth = 0)
	{
		if (depth > MaxLinkDepth)
			return null;

		var current = fileSystem.Path.GetPathRoot(fullPath) ?? string.Empty;
		var rest = fullPath[current.Length..];
		foreach (var part in rest.Split(
			[fileSystem.Path.DirectorySeparatorChar, fileSystem.Path.AltDirectorySeparatorChar],
			StringSplitOptions.RemoveEmptyEntries
		))
		{
			current = fileSystem.Path.Join(current, part);
			var target = TryResolveLink(current);
			if (target == null)
				continue;
			if (target.Length == 0)
				return null;
			current = Canonical(target, depth + 1);
			if (current == null)
				return null;
		}

		return current;
	}

	private string? TryResolveLink(string path)
	{
		try
		{
			IFileSystemInfo info = fileSystem.Directory.Exists(path) ? fileSystem.DirectoryInfo.New(path) : fileSystem.FileInfo.New(path);
			// The stored target, relative to the folder holding the link when it is not absolute. Following it one step at a time
			// lets Canonical check every folder on the way, which a single final-target lookup would skip.
			if (info.LinkTarget is not { Length: > 0 } stored)
				return null;
			var parent = fileSystem.Path.GetDirectoryName(path) ?? string.Empty;
			return fileSystem.Path.GetFullPath(fileSystem.Path.IsPathRooted(stored) ? stored : fileSystem.Path.Join(parent, stored));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or NotImplementedException)
		{
			// A link that cannot be followed cannot be shown to stay inside the directory.
			return string.Empty;
		}
	}

	private bool IsUnder(string root, string fullPath)
	{
		var prefix = root.TrimEnd(fileSystem.Path.DirectorySeparatorChar, fileSystem.Path.AltDirectorySeparatorChar)
			+ fileSystem.Path.DirectorySeparatorChar;
		return fullPath.StartsWith(prefix, PathComparison);
	}

	// Containment compares case-sensitively on every platform. A case-insensitive match would let a sibling folder that differs only by
	// case pass on a case-sensitive volume, so a path typed in another case is refused rather than guessed at.
	private static StringComparison PathComparison => StringComparison.Ordinal;

	// A configuration file is refused on a case-insensitive match as well: refusing too much is safe here.
	private static StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
}
