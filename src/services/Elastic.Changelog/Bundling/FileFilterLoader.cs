// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Changelog.Bundling;

/// <summary>
/// Loads changelog file paths for the <c>--files</c> / path-list filter.
/// Values may be changelog YAML paths or a newline-delimited path-list file.
/// </summary>
public class FileFilterLoader(IFileSystem fileSystem)
{
	/// <summary>
	/// Resolves <paramref name="files"/> into changelog YAML paths that exist on disk.
	/// </summary>
	/// <param name="baseDirectory">
	/// Optional directory used to resolve basename-only or relative paths that are not found from the current directory.
	/// </param>
	public async Task<FileFilterResult> LoadFilesAsync(IDiagnosticsCollector collector, string[]? files, string? baseDirectory, Cancel ctx)
	{
		var resolved = new List<string>();

		if (files is not { Length: > 0 })
			return new FileFilterResult { IsValid = true, FilePaths = resolved };

		foreach (var rawValue in files)
		{
			if (string.IsNullOrWhiteSpace(rawValue))
				continue;

			var value = FilterLoaderUtilities.ExpandTilde(rawValue);
			if (IsPathListFile(value))
			{
				if (!await ReadPathListFileAsync(collector, value, baseDirectory, resolved, ctx))
					return new FileFilterResult { IsValid = false, FilePaths = resolved };
				continue;
			}

			var path = ResolveChangelogPath(value, baseDirectory);
			if (path == null)
			{
				EmitMissingFileError(collector, value, "--files");
				return new FileFilterResult { IsValid = false, FilePaths = resolved };
			}

			if (!IsYamlExtension(path))
			{
				collector.EmitError(
					path,
					$"--files values must be changelog YAML paths (.yaml/.yml) or a newline-delimited path list file. Found: {value}"
				);
				return new FileFilterResult { IsValid = false, FilePaths = resolved };
			}

			resolved.Add(path);
		}

		if (resolved.Count == 0)
		{
			collector.EmitError(string.Empty, "No changelog file paths were resolved from --files");
			return new FileFilterResult { IsValid = false, FilePaths = resolved };
		}

		return new FileFilterResult { IsValid = true, FilePaths = resolved };
	}

	/// <summary>
	/// Resolves <paramref name="files"/> into changelog entry file names for CDN-pool matching.
	/// Values may be changelog YAML paths — reduced to their file name, without requiring local
	/// existence, because the entries may exist only in S3 — or a newline-delimited path-list file
	/// (which must exist locally to be read).
	/// </summary>
	public async Task<FileFilterResult> LoadFileNamesAsync(IDiagnosticsCollector collector, string[]? files, Cancel ctx)
	{
		var names = new List<string>();

		if (files is not { Length: > 0 })
			return new FileFilterResult { IsValid = true, FilePaths = names };

		foreach (var rawValue in files)
		{
			if (string.IsNullOrWhiteSpace(rawValue))
				continue;

			var value = FilterLoaderUtilities.ExpandTilde(rawValue);
			if (IsPathListFile(value))
			{
				if (!await ReadPathListNamesAsync(collector, value, names, ctx))
					return new FileFilterResult { IsValid = false, FilePaths = names };
				continue;
			}

			if (LooksLikeHttpUrl(value) || !IsYamlExtension(value))
			{
				collector.EmitError(
					value,
					$"--files values must be changelog YAML paths (.yaml/.yml) or a newline-delimited path list file. Found: {rawValue}"
				);
				return new FileFilterResult { IsValid = false, FilePaths = names };
			}

			if (!TryAddEntryName(collector, value, value, names))
				return new FileFilterResult { IsValid = false, FilePaths = names };
		}

		if (names.Count == 0)
		{
			collector.EmitError(string.Empty, "No changelog file names were resolved from --files");
			return new FileFilterResult { IsValid = false, FilePaths = names };
		}

		return new FileFilterResult { IsValid = true, FilePaths = names };
	}

	/// <summary>
	/// Reads a newline-delimited path list and appends resolved changelog paths to <paramref name="resolved"/>.
	/// </summary>
	public async Task<bool> ReadPathListFileAsync(
		IDiagnosticsCollector collector,
		string listFilePath,
		string? baseDirectory,
		List<string> resolved,
		Cancel ctx
	)
	{
		var read = (await ReadListLinesAsync(listFilePath, ctx)).Report(collector);
		// Unreadable: the empty file is reported, and the filter is invalid.
		if (read is not Loaded<string[]> loaded)
			return false;

		foreach (var line in loaded.Value)
		{
			if (!ValidatePathListLine(collector, listFilePath, line))
				return false;

			var path = ResolveChangelogPath(line, baseDirectory);
			if (path == null)
			{
				EmitMissingFileError(collector, line, "--files");
				return false;
			}

			resolved.Add(path);
		}

		return true;
	}

	/// <summary>
	/// Reads a newline-delimited path list and appends the entry file names to <paramref name="names"/>,
	/// without requiring the listed paths to exist locally (CDN-pool matching).
	/// </summary>
	private async Task<bool> ReadPathListNamesAsync(IDiagnosticsCollector collector, string listFilePath, List<string> names, Cancel ctx)
	{
		var read = (await ReadListLinesAsync(listFilePath, ctx)).Report(collector);
		// Unreadable: the empty file is reported, and the filter is invalid.
		if (read is not Loaded<string[]> loaded)
			return false;

		foreach (var line in loaded.Value)
		{
			if (!ValidatePathListLine(collector, listFilePath, line))
				return false;

			if (!TryAddEntryName(collector, line, listFilePath, names))
				return false;
		}

		return true;
	}

	/// <summary>The non-blank lines of a path list file. A file without any is <see cref="Unreadable{T}"/>, with the error that says so.</summary>
	private async Task<LoadResult<string[]>> ReadListLinesAsync(string listFilePath, Cancel ctx)
	{
		var content = await fileSystem.File.ReadAllTextAsync(listFilePath, ctx);
		var lines = content
			.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Where(l => !string.IsNullOrWhiteSpace(l))
			.ToArray();

		if (lines.Length == 0)
			return new Unreadable<string[]>([
				new Diagnostic { Severity = Severity.Error, File = listFilePath, Message = "Path list file is empty" }
			]);

		return new Loaded<string[]>(lines, []);
	}

	private bool ValidatePathListLine(IDiagnosticsCollector collector, string listFilePath, string line)
	{
		if (LooksLikeHttpUrl(line))
		{
			collector.EmitError(listFilePath, $"Path list file must contain changelog YAML paths (.yaml/.yml), not URLs. Found: {line}");
			return false;
		}

		if (!IsYamlExtension(line))
		{
			collector.EmitError(listFilePath, $"Path list file must contain changelog YAML paths (.yaml/.yml). Found: {line}");
			return false;
		}

		return true;
	}

	private bool TryAddEntryName(IDiagnosticsCollector collector, string value, string diagnosticSource, List<string> names)
	{
		var name = fileSystem.Path.GetFileName(value.Trim());
		if (string.IsNullOrWhiteSpace(name))
		{
			collector.EmitError(diagnosticSource, $"Could not derive a changelog entry file name from: {value}");
			return false;
		}

		names.Add(name);
		return true;
	}

	private bool IsPathListFile(string value)
	{
		if (!fileSystem.File.Exists(value))
			return false;

		// An existing .yaml/.yml file is a changelog entry, not a path list.
		if (IsYamlExtension(value))
			return false;

		return true;
	}

	private string? ResolveChangelogPath(string value, string? baseDirectory)
	{
		var expanded = FilterLoaderUtilities.ExpandTilde(value);
		if (fileSystem.File.Exists(expanded))
			return expanded;

		if (!string.IsNullOrWhiteSpace(baseDirectory))
		{
			var joined = fileSystem.Path.Join(baseDirectory, expanded);
			if (fileSystem.File.Exists(joined))
				return joined;
		}

		return null;
	}

	private void EmitMissingFileError(IDiagnosticsCollector collector, string file, string optionName)
	{
		var currentDir = fileSystem.Directory.GetCurrentDirectory();
		collector.EmitError(
			file,
			$"File does not exist. Current directory: {currentDir}. " +
				$"Tip: Repeat {optionName} for each file, or use comma-separated values (e.g., {optionName} \"file1.yaml,file2.yaml\"). " +
				"Paths support tilde (~) expansion and can be relative or absolute."
		);
	}

	internal static bool IsYamlExtension(string path)
	{
		var ext = Path.GetExtension(path);
		return ext.Equals(".yaml", StringComparison.OrdinalIgnoreCase) || ext.Equals(".yml", StringComparison.OrdinalIgnoreCase);
	}

	private static bool LooksLikeHttpUrl(string value) =>
		value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Result of loading file-path filter values.</summary>
public record FileFilterResult
{
	public required bool IsValid { get; init; }
	public required IReadOnlyList<string> FilePaths { get; init; }
}
