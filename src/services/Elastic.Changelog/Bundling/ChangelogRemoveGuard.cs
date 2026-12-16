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

	/// <summary>True when the file, or a folder between it and the directory, is a link that leads out of the directory.</summary>
	private bool EscapesThroughLink(string root, string fullPath)
	{
		for (var current = fullPath; current != null && !PathComparer.Equals(current, root); current = fileSystem.Path.GetDirectoryName(
			current
		))
		{
			var target = TryResolveLink(current);
			if (target != null && !IsUnder(root, target))
				return true;
		}

		return false;
	}

	private string? TryResolveLink(string path)
	{
		try
		{
			IFileSystemInfo info = fileSystem.Directory.Exists(path) ? fileSystem.DirectoryInfo.New(path) : fileSystem.FileInfo.New(path);
			if (info.LinkTarget == null)
				return null;
			var target = info.ResolveLinkTarget(returnFinalTarget: true);
			return target == null ? null : fileSystem.Path.GetFullPath(target.FullName);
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

	// macOS and Windows file systems are case-insensitive by default.
	private static StringComparison PathComparison =>
		OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

	private static StringComparer PathComparer =>
		OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
