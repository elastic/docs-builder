// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Diagnostics;
using Microsoft.Extensions.Logging;
using SharpYaml;
using SharpYaml.Model;

namespace Elastic.Changelog.Bundling;

/// <summary>
/// Service for discovering changelog YAML files in a directory
/// </summary>
public class ChangelogFileDiscovery(IFileSystem fileSystem, ILogger logger)
{
	/// <summary>
	/// Discovers changelog YAML files in the specified directory, excluding bundle files and the output file.
	/// A file that cannot be read makes the result <see cref="Unreadable{T}"/>, with an error for every such file: a bundle or a removal
	/// built from the rest would silently leave it out.
	/// </summary>
	public async Task<LoadResult<IReadOnlyList<string>>> DiscoverChangelogFilesAsync(string directory, string outputPath, Cancel ctx)
	{
		var outputFileName = fileSystem.Path.GetFileName(outputPath);

		// Read all YAML files from directory
		var allYamlFiles = fileSystem
			.Directory
			.GetFiles(directory, "*.yaml", SearchOption.TopDirectoryOnly)
			.Concat(fileSystem.Directory.GetFiles(directory, "*.yml", SearchOption.TopDirectoryOnly))
			.ToList();

		var yamlFiles = new List<string>();
		var unreadable = new List<Diagnostic>();
		foreach (var filePath in allYamlFiles)
		{
			var fileName = fileSystem.Path.GetFileName(filePath);

			// Exclude the output file
			if (fileName.Equals(outputFileName, StringComparison.OrdinalIgnoreCase))
				continue;

			switch (await ReadAsync(filePath, fileName, ctx))
			{
				case Loaded<string> loaded when IsBundleFile(loaded.Value, fileName):
					continue;
				case Loaded<string>:
					yamlFiles.Add(filePath);
					break;
				case Unreadable<string> failed:
					unreadable.AddRange(failed.Findings);
					break;
			}
		}

		return unreadable.Count > 0 ? new Unreadable<IReadOnlyList<string>>(unreadable) : new Loaded<IReadOnlyList<string>>(yamlFiles, []);
	}

	private async Task<LoadResult<string>> ReadAsync(string filePath, string fileName, Cancel ctx)
	{
		try
		{
			return new Loaded<string>(await fileSystem.File.ReadAllTextAsync(filePath, ctx), []);
		}
		catch (Exception ex) when (ReadFailure.Matches(ex))
		{
			logger.LogDebug(ex, "Failed to read file {FileName} for bundle detection", fileName);
			return new Unreadable<string>([
				new Diagnostic
				{
					Severity = Severity.Error,
					File = filePath,
					Message = $"Couldn't read '{fileName}' ({ex.Message}). Check that you can open the file, then run the command again."
				}
			]);
		}
	}

	private bool IsBundleFile(string fileContent, string fileName)
	{
		// Cheap pre-check: a bundle's text always contains both words, so most entries never reach the YAML parse.
		if (!fileContent.Contains("entries:", StringComparison.Ordinal) || !fileContent.Contains("products:", StringComparison.Ordinal))
			return false;

		// A bundle has a top-level "entries" key; an entry's text can mention the word without being one.
		// A file that is not valid YAML keeps being skipped, as it was before the structural check.
		if (!(HasTopLevelEntries(fileContent) ?? true))
			return false;

		logger.LogDebug("Skipping bundle file: {FileName}", fileName);
		return true;
	}

	/// <summary>Whether the YAML document has a top-level <c>entries</c> key (the bundle shape), or <c>null</c> when it cannot be parsed.</summary>
	private static bool? HasTopLevelEntries(string content)
	{
		try
		{
			var documents = YamlStream.Load(new StringReader(content));
			if (documents.Count == 0 || documents[0].Contents is not YamlMapping mapping)
				return false;
			return mapping.Any(pair => pair.Key is YamlValue { Value: "entries" });
		}
		catch (Exception ex) when (ex is YamlException or InvalidOperationException or ArgumentException)
		{
			return null;
		}
	}
}
