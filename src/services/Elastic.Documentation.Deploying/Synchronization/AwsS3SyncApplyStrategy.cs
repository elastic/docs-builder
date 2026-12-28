// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics;
using System.Diagnostics.Metrics;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ServiceDefaults.Telemetry;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Deploying.Synchronization;

public partial class AwsS3SyncApplyStrategy(
	ILoggerFactory logFactory,
	IAmazonS3 s3Client,
	ITransferUtility transferUtility,
	string bucketName,
	IDocsSyncContext context,
	IDiagnosticsCollector collector,
	IEnvironmentVariables? environment = null
) : IDocsSyncApplyStrategy
{
	private static readonly ActivitySource ApplyStrategyActivitySource = new(TelemetryConstants.AssemblerSyncInstrumentationName);

	// Meter for OpenTelemetry metrics
	private static readonly Meter SyncMeter = new(TelemetryConstants.AssemblerSyncInstrumentationName);

	// Deployment-level metrics (histograms for distribution analysis, counters for totals)
	// Note: Histograms require delta temporality to work with Elasticsearch
	// See Extensions.cs where MetricTemporalityPreference.Delta is configured
	private static readonly Histogram<double> FilesPerDeploymentHistogram = SyncMeter.CreateHistogram<double>(
		"docs.deployment.files.count",
		"files",
		"Number of files per deployment operation (added + updated + deleted + skipped)"
	);

	private static readonly Counter<double> FilesTotalCounter = SyncMeter.CreateCounter<double>(
		"docs.deployment.files.total",
		"files",
		"Total number of files in deployment (added + updated + deleted + skipped)"
	);

	private static readonly Counter<double> FilesAddedCounter = SyncMeter.CreateCounter<double>(
		"docs.sync.files.added.total",
		"files",
		"Total number of files added to S3"
	);

	private static readonly Counter<double> FilesUpdatedCounter = SyncMeter.CreateCounter<double>(
		"docs.sync.files.updated.total",
		"files",
		"Total number of files updated in S3"
	);

	private static readonly Counter<double> FilesDeletedCounter = SyncMeter.CreateCounter<double>(
		"docs.sync.files.deleted.total",
		"files",
		"Total number of files deleted from S3"
	);

	private static readonly Counter<double> FilesSkippedCounter = SyncMeter.CreateCounter<double>(
		"docs.sync.files.skipped.total",
		"files",
		"Total number of files skipped (unchanged)"
	);

	private static readonly Histogram<double> FileSizeHistogram = SyncMeter.CreateHistogram<double>(
		"docs.sync.file.size",
		"By",
		"Distribution of file sizes synced to S3"
	);

	private static readonly Counter<double> FilesByExtensionCounter = SyncMeter.CreateCounter<double>(
		"docs.sync.files.by_extension",
		"files",
		"File operations grouped by extension"
	);

	private static readonly Histogram<double> SyncDurationHistogram = SyncMeter.CreateHistogram<double>(
		"docs.sync.duration",
		"s",
		"Duration of sync operations"
	);

	private readonly ILogger<AwsS3SyncApplyStrategy> _logger = logFactory.CreateLogger<AwsS3SyncApplyStrategy>();

	private void DisplayProgress(object? sender, UploadDirectoryProgressArgs args) => LogProgress(_logger, args);

	[LoggerMessage(EventId = 2, Level = LogLevel.Debug, Message = "{Args}")]
	private static partial void LogProgress(ILogger logger, UploadDirectoryProgressArgs args);

	[LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "File operation: {Operation} | Path: {FilePath} | Size: {FileSize} bytes")]
	private static partial void LogFileOperation(ILogger logger, string operation, string filePath, long fileSize);

	public async Task Apply(SyncPlan plan, Cancel ctx = default)
	{
		var sw = Stopwatch.StartNew();

		using var applyActivity = ApplyStrategyActivitySource.StartActivity("sync apply", ActivityKind.Client);
		var env = environment ?? SystemEnvironmentVariables.Instance;
		if (env.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
		{
			_ = applyActivity?.SetTag("cicd.pipeline.name", env.GetEnvironmentVariable("GITHUB_WORKFLOW") ?? "unknown");
			_ = applyActivity?.SetTag("cicd.pipeline.run.id", env.GetEnvironmentVariable("GITHUB_RUN_ID") ?? "unknown");
			_ = applyActivity?.SetTag("cicd.pipeline.run.attempt", env.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT") ?? "unknown");
		}

		var addCount = plan.AddRequests.Count;
		var updateCount = plan.UpdateRequests.Count;
		var deleteCount = plan.DeleteRequests.Count;
		var skipCount = plan.SkipRequests.Count;
		var totalFiles = addCount + updateCount + deleteCount + skipCount;

		// Add aggregate metrics to span
		_ = applyActivity?.SetTag("docs.sync.files.added", addCount);
		_ = applyActivity?.SetTag("docs.sync.files.updated", updateCount);
		_ = applyActivity?.SetTag("docs.sync.files.deleted", deleteCount);
		_ = applyActivity?.SetTag("docs.sync.files.skipped", skipCount);
		_ = applyActivity?.SetTag("docs.sync.files.total", totalFiles);

		// Record deployment-level metrics (always emit, even if 0)
		// Histogram for distribution analysis (p50, p95, p99)
		FilesPerDeploymentHistogram.Record(totalFiles);

		// Record per-operation histograms (for distribution analysis by operation type)
		FilesPerDeploymentHistogram.Record(addCount, [new("operation", "add")]);
		FilesPerDeploymentHistogram.Record(updateCount, [new("operation", "update")]);
		FilesPerDeploymentHistogram.Record(deleteCount, [new("operation", "delete")]);
		FilesPerDeploymentHistogram.Record(skipCount, [new("operation", "skip")]);

		// Counter for simple totals and rates
		FilesTotalCounter.Add(totalFiles);

		// Record counter versions for easy dashboard queries (always emit, even if 0)
		FilesAddedCounter.Add(addCount);
		FilesUpdatedCounter.Add(updateCount);
		FilesDeletedCounter.Add(deleteCount);
		FilesSkippedCounter.Add(skipCount);

		_logger.LogInformation(
			"Deployment sync: {TotalFiles} files ({AddCount} added, {UpdateCount} updated, {DeleteCount} deleted, {SkipCount} skipped) in {Environment}",
			totalFiles,
			addCount,
			updateCount,
			deleteCount,
			skipCount,
			context.EnvironmentName
		);

		await Upload(plan, ctx);
		await Delete(plan, ctx);

		// Record sync duration (both histogram for distribution and counter for total)
		SyncDurationHistogram.Record(sw.Elapsed.TotalSeconds);
	}

	private async Task Upload(SyncPlan plan, Cancel ctx)
	{
		var uploadRequests = plan.AddRequests.Cast<UploadRequest>().Concat(plan.UpdateRequests).ToList();

		// Always create activity span (even if 0 files) for consistent tracing
		using var uploadActivity = ApplyStrategyActivitySource.StartActivity("upload files", ActivityKind.Client);
		_ = uploadActivity?.SetTag("docs.sync.upload.count", uploadRequests.Count);

		if (uploadRequests.Count > 0)
		{
			var addCount = plan.AddRequests.Count;
			var updateCount = plan.UpdateRequests.Count;

			_logger.LogInformation("Starting to process {AddCount} new files and {UpdateCount} updated files", addCount, updateCount);

			var addPaths = plan.AddRequests.Select(r => r.LocalPath).ToHashSet();
			var tempDir = Path.Join(context.WriteFileSystem.Path.GetTempPath(), context.WriteFileSystem.Path.GetRandomFileName());
			_ = context.WriteFileSystem.Directory.CreateDirectory(tempDir);
			// Files with an explicit Content-Type are staged in sibling directories, one per type, so each
			// directory upload carries its own type. The SDK shares one Headers collection across all per-file
			// requests of a directory upload, so setting ContentType per file would leak it onto other files.
			var typedDirs = new Dictionary<string, string>();
			try
			{
				_logger.LogInformation("Copying {Count} files to temp directory", uploadRequests.Count);
				foreach (var upload in uploadRequests)
				{
					var operation = addPaths.Contains(upload.LocalPath) ? "add" : "update";
					var fileSize = context.WriteFileSystem.FileInfo.New(upload.LocalPath).Length;
					var extension = Path.GetExtension(upload.DestinationPath).ToLowerInvariant();

					FileSizeHistogram.Record(fileSize);
					if (!string.IsNullOrEmpty(extension))
						FilesByExtensionCounter.Add(1, new("operation", operation), new("extension", extension));
					LogFileOperation(_logger, operation, upload.DestinationPath, fileSize);

					var stagingDir = tempDir;
					if (ExplicitContentType(upload.DestinationPath) is { } contentType)
					{
						if (!typedDirs.TryGetValue(contentType, out stagingDir))
							typedDirs[contentType] = stagingDir = $"{tempDir}-{typedDirs.Count}";
					}

					var destPath = context.WriteFileSystem.Path.Join(stagingDir, upload.DestinationPath);
					var destDirPath = context.WriteFileSystem.Path.GetDirectoryName(destPath)!;
					_ = context.WriteFileSystem.Directory.CreateDirectory(destDirPath);
					context.WriteFileSystem.File.Copy(upload.LocalPath, destPath);
				}
				_logger.LogInformation("Uploading {Count} files to S3 bucket {BucketName}", uploadRequests.Count, bucketName);
				var uploads = typedDirs.Select(kv => (Directory: kv.Value, ContentType: (string?)kv.Key)).Prepend(
					(Directory: tempDir, ContentType: null)
				);
				foreach (var (directory, contentType) in uploads)
				{
					if (
						!context.WriteFileSystem.Directory.Exists(directory)
						|| !context.WriteFileSystem.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Any()
					)
						continue;
					var directoryRequest = new TransferUtilityUploadDirectoryRequest
					{
						BucketName = bucketName,
						Directory = directory,
						SearchPattern = "*",
						SearchOption = SearchOption.AllDirectories,
						UploadFilesConcurrently = true
					};
					if (contentType is not null)
						directoryRequest.ContentType = contentType;
					directoryRequest.UploadDirectoryProgressEvent += DisplayProgress;
					_logger.LogDebug("Starting directory upload from {Directory}", directory);
					await transferUtility.UploadDirectoryAsync(directoryRequest, ctx);
				}
				_logger.LogInformation(
					"Successfully uploaded {Count} files ({AddCount} added, {UpdateCount} updated)",
					uploadRequests.Count,
					addCount,
					updateCount
				);
			}
			finally
			{
				// Clean up temp directories
				foreach (var directory in typedDirs.Values.Prepend(tempDir))
				{
					if (context.WriteFileSystem.Directory.Exists(directory))
						context.WriteFileSystem.Directory.Delete(directory, true);
				}
			}
		}
	}

	/// <summary>
	/// Explicit Content-Type for extensions the SDK guesses wrong. It has no <c>.yaml</c> or <c>.md</c> entry,
	/// so those would be stored as application/octet-stream and browsers would download them.
	/// YAML uses text/plain because browsers render it inline, unlike application/yaml.
	/// Markdown gets its own type so CloudFront can serve it as stored instead of forcing text/markdown on every
	/// response, error pages included.
	/// </summary>
	public static string? ExplicitContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
	{
		".json" => "application/json",
		".yaml" or ".yml" => "text/plain; charset=utf-8",
		".md" => "text/markdown; charset=utf-8",
		_ => null
	};

	private async Task Delete(SyncPlan plan, Cancel ctx)
	{
		var deleteCount = 0;
		var deleteRequests = plan.DeleteRequests;

		// Always create activity span (even if 0 files) for consistent tracing
		using var deleteActivity = ApplyStrategyActivitySource.StartActivity("delete files", ActivityKind.Client);
		_ = deleteActivity?.SetTag("docs.sync.delete.count", deleteRequests.Count);

		if (deleteRequests.Count > 0)
		{
			_logger.LogInformation("Starting to delete {Count} files from S3 bucket {BucketName}", deleteRequests.Count, bucketName);

			// Emit file-level metrics (low cardinality) and logs for each file
			foreach (var delete in deleteRequests)
			{
				var extension = Path.GetExtension(delete.DestinationPath).ToLowerInvariant();

				// Record by extension (low cardinality)
				if (!string.IsNullOrEmpty(extension))
				{
					FilesByExtensionCounter.Add(1, new("operation", "delete"), new("extension", extension));
				}

				// Log individual file operations for detailed analysis
				LogFileOperation(_logger, "delete", delete.DestinationPath, 0);
			}

			// Process deletes in batches of 1000 (AWS S3 limit)
			foreach (var batch in deleteRequests.Chunk(1000))
			{
				var deleteObjectsRequest = new DeleteObjectsRequest
				{
					BucketName = bucketName,
					Objects = batch.Select(d => new KeyVersion { Key = d.DestinationPath }).ToList()
				};
				var response = await s3Client.DeleteObjectsAsync(deleteObjectsRequest, ctx);
				if (response.HttpStatusCode != System.Net.HttpStatusCode.OK)
				{
					_logger.LogError("Delete batch failed with status code {StatusCode}", response.HttpStatusCode);
					foreach (var error in response.DeleteErrors)
					{
						_logger.LogError("Failed to delete {Key}: {Message}", error.Key, error.Message);
						collector.EmitError(error.Key, $"Failed to delete: {error.Message}");
					}
				}
				else
				{
					deleteCount += batch.Length;
					_logger.LogInformation(
						"Deleted {BatchCount} files ({CurrentCount}/{TotalCount})",
						batch.Length,
						deleteCount,
						deleteRequests.Count
					);
				}
			}

			_logger.LogInformation("Successfully deleted {Count} files", deleteCount);
		}
	}
}
