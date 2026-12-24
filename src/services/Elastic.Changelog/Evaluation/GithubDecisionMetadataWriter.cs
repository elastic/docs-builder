// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Microsoft.Extensions.Logging;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// Writes <see cref="GithubDecisionMetadata"/> to the conventional decision-artifact location
/// (<c>.artifacts/changelog-decision/metadata.json</c>) so a downstream <c>workflow_run</c> job can
/// pick it up for comment rendering.
/// <para>
/// The path is relative to the working root managed by <see cref="RunnerTempFileSystem"/>.
/// <c>.artifacts</c> is already allow-listed as a hidden folder by that file system, so no additional
/// scope configuration is needed.
/// </para>
/// </summary>
internal class GithubDecisionMetadataWriter(ILoggerFactory logFactory, IRunnerTempFileSystem fileSystem)
{
	/// <summary>
	/// Conventional artifact directory, relative to the checkout root.
	/// Consumers (action.yml files, docs) should reference this constant rather than hard-coding the path.
	/// </summary>
	internal const string ArtifactDir = ".artifacts/changelog-decision";

	/// <summary>The metadata filename within <see cref="ArtifactDir"/>.</summary>
	internal const string MetadataFilename = "metadata.json";

	private readonly ILogger _logger = logFactory.CreateLogger<GithubDecisionMetadataWriter>();

	/// <summary>
	/// Serialises <paramref name="metadata"/> to <c>.artifacts/changelog-decision/metadata.json</c>
	/// in the current working directory. An existing file that cannot be read is an error and is left untouched:
	/// overwriting it would lose what an earlier gate decided.
	/// </summary>
	internal async Task WriteAsync(IDiagnosticsCollector collector, GithubDecisionMetadata metadata, Cancel ctx)
	{
		// The comment job builds a link from this path, so it must not carry the runner's checkout location.
		metadata = metadata with { ConfigFile = RepoRelative(metadata.ConfigFile) };

		var dir = fileSystem.Path.GetFullPath(ArtifactDir);
		_ = fileSystem.Directory.CreateDirectory(dir);

		var path = fileSystem.Path.Combine(dir, MetadataFilename);
		switch (await CarryForward(metadata, path, ctx))
		{
			case Unreadable<GithubDecisionMetadata> unreadable:
				{
					var reason = string.Join(" ", unreadable.Findings.Select(f => f.Message));
					collector.EmitError(
						path,
						$"The decision metadata that an earlier check wrote could not be read ({reason}). It was left as it is and this result was not recorded. Delete the file or re-run the checks from the start."
					);
					return;
				}
			case Loaded<GithubDecisionMetadata> loaded:
				metadata = loaded.Value;
				break;
		}

		var json = JsonSerializer.Serialize(metadata, GithubDecisionMetadataJsonContext.Default.GithubDecisionMetadata);
		await fileSystem.File.WriteAllTextAsync(path, json, ctx);
		_logger.LogInformation("Wrote decision metadata to {Path}", path);
	}

	/// <summary>
	/// Each gate overwrites the file, but the release-note outcome and the opt-in flag are decided by the first gate that knows them,
	/// so a later write that doesn't set them must not erase them. The same holds for the note and amend summaries.
	/// </summary>
	private async Task<LoadResult<GithubDecisionMetadata>> CarryForward(GithubDecisionMetadata metadata, string path, Cancel ctx)
	{
		if (metadata.Outcome is not null && metadata.CommentOnSuccess && metadata.Notes is not null && metadata.Amends is not null)
			return new Loaded<GithubDecisionMetadata>(metadata, []);

		return await ReadAsync(path, ctx) switch
		{
			Loaded<GithubDecisionMetadata> { Value.PrNumber: var prNumber } loaded when prNumber == metadata.PrNumber =>
				new Loaded<GithubDecisionMetadata>(Merge(metadata, loaded.Value), []),
			Loaded<GithubDecisionMetadata> => new Loaded<GithubDecisionMetadata>(metadata, []),
			Missing => new Loaded<GithubDecisionMetadata>(metadata, []),
			// Never overwrite on the strength of an unreadable read: the earlier gate's outcome would be lost.
			Unreadable<GithubDecisionMetadata> unreadable => unreadable
		};
	}

	private static GithubDecisionMetadata Merge(GithubDecisionMetadata metadata, GithubDecisionMetadata existing) =>
		metadata with
		{
			Outcome = metadata.Outcome ?? existing.Outcome,
			CommentOnSuccess = metadata.CommentOnSuccess || existing.CommentOnSuccess,
			Notes = metadata.Notes ?? existing.Notes,
			Amends = metadata.Amends ?? existing.Amends
		};

	/// <summary>Returns <paramref name="path"/> relative to the working directory when it lies inside it, otherwise unchanged.</summary>
	private string? RepoRelative(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !fileSystem.Path.IsPathRooted(path))
			return path;

		var relative = fileSystem.Path.GetRelativePath(fileSystem.Path.GetFullPath("."), path);
		return relative.StartsWith("..", StringComparison.Ordinal) || fileSystem.Path.IsPathRooted(relative)
			? path
			: relative.Replace('\\', '/');
	}

	/// <summary>
	/// Reads the metadata file from the conventional location: <see cref="Missing"/> when the file is absent,
	/// <see cref="Unreadable{T}"/> when it cannot be parsed or read.
	/// </summary>
	internal async Task<ReadResult<GithubDecisionMetadata>> ReadAsync(string metadataPath, Cancel ctx)
	{
		try
		{
			var json = await fileSystem.File.ReadAllTextAsync(metadataPath, ctx);
			// A file holding the JSON literal null deserializes to null and used to be reported as absent without a log line.
			return JsonSerializer.Deserialize(json, GithubDecisionMetadataJsonContext.Default.GithubDecisionMetadata) is { } metadata
				? new Loaded<GithubDecisionMetadata>(metadata, [])
				: new Unreadable<GithubDecisionMetadata>([Warning(metadataPath, "The file holds no metadata.")]);
		}
		catch (FileNotFoundException)
		{
			_logger.LogInformation("Decision metadata not found at {Path}", metadataPath);
			return new Missing();
		}
		catch (DirectoryNotFoundException)
		{
			_logger.LogInformation("Decision metadata not found at {Path}", metadataPath);
			return new Missing();
		}
		catch (Exception ex) when (ex is IOException or JsonException)
		{
			_logger.LogWarning(ex, "Failed to read decision metadata from {Path}", metadataPath);
			return new Unreadable<GithubDecisionMetadata>([Warning(metadataPath, ex.Message)]);
		}
	}

	private static Diagnostic Warning(string path, string message) => new() { Severity = Severity.Warning, File = path, Message = message };
}
