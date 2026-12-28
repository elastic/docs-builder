// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Abstractions.TestingHelpers;
using Actions.Core.Services;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Assembler;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Deploying;
using Elastic.Documentation.Deploying.Synchronization;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Integrations.S3;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.ServiceDefaults.Telemetry;
using FakeItEasy;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Elastic.Documentation.Deploying.Tests;

public class DocsSyncTests
{
	[Test]
	public async Task TestPlan()
	{
		// Arrange
		IReadOnlyCollection<IDiagnosticsOutput> diagnosticsOutputs = [];
		var collector = new DiagnosticsCollector(diagnosticsOutputs);
		var mockS3Client = A.Fake<IAmazonS3>();
		var fileSystem = new MockFileSystem(
			new Dictionary<string, MockFileData>
			{
				{ "docs/add1.md", new MockFileData("# New Document 1") },
				{ "docs/add2.md", new MockFileData("# New Document 2") },
				{ "docs/add3.md", new MockFileData("# New Document 3") },
				{ "docs/skip.md", new MockFileData("# Skipped Document") },
				{ "docs/update.md", new MockFileData("# Existing Document") },
			},
			new MockFileSystemOptions { CurrentDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly"), }
		);

		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var config = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var assembleFs = CheckoutsFileSystem.FromWorkingDirectory(fileSystem);
		var context = new AssembleContext(
			config,
			configurationContext,
			"dev",
			collector,
			assembleFs,
			null,
			Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly")
		);
		A.CallTo(() => mockS3Client.ListObjectsV2Async(A<ListObjectsV2Request>._, A<Cancel>._)).Returns(new ListObjectsV2Response
		{
			S3Objects =
			[
				new S3Object { Key = "docs/delete.md" },
				new S3Object
				{
					Key = "docs/skip.md",
					ETag = "\"69048c0964c9577a399b138b706a467a\""
				}, // This is the result of CalculateS3ETag
				new S3Object { Key = "docs/update.md", ETag = "\"existing-etag\"" }
			]
		});
		var planStrategy = new AwsS3SyncPlanStrategy(new LoggerFactory(), mockS3Client, "fake", context);

		// Act
		var plan = await planStrategy.Plan(null, [], Cancel.None);

		// Assert

		plan.TotalRemoteFiles.Should().Be(3);

		plan.TotalSourceFiles.Should().Be(5);
		plan.TotalSyncRequests.Should().Be(6); //including skip on server

		plan.AddRequests.Count.Should().Be(3);
		plan.AddRequests.Should().Contain(i => i.DestinationPath == "docs/add1.md");
		plan.AddRequests.Should().Contain(i => i.DestinationPath == "docs/add2.md");
		plan.AddRequests.Should().Contain(i => i.DestinationPath == "docs/add3.md");

		plan.UpdateRequests.Count.Should().Be(1);
		plan.UpdateRequests.Should().Contain(i => i.DestinationPath == "docs/update.md");

		plan.SkipRequests.Count.Should().Be(1);
		plan.SkipRequests.Should().Contain(i => i.DestinationPath == "docs/skip.md");

		plan.DeleteRequests.Count.Should().Be(1);
		plan.DeleteRequests.Should().Contain(i => i.DestinationPath == "docs/delete.md");
	}

	[Test]
	public async Task TestPlan_RetainsRecentHashedAssetsInsteadOfDeletingThem()
	{
		IReadOnlyCollection<IDiagnosticsOutput> diagnosticsOutputs = [];
		var collector = new DiagnosticsCollector(diagnosticsOutputs);
		var mockS3Client = A.Fake<IAmazonS3>();
		var fileSystem = new MockFileSystem(
			new Dictionary<string, MockFileData> { { "docs/_static/main-newhash0.js", new MockFileData("new") } },
			new MockFileSystemOptions { CurrentDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly"), }
		);
		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var config = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var context = new AssembleContext(
			config,
			configurationContext,
			"dev",
			collector,
			CheckoutsFileSystem.FromWorkingDirectory(fileSystem),
			null,
			Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly")
		);
		var start = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
		var remote = Enumerable
			.Range(0, 11)
			.Select(i => new S3Object { Key = $"docs/_static/main-old{i:D5}.js", LastModified = start.AddDays(i) })
			.Append(new S3Object { Key = "docs/_static/styles.css", LastModified = start })
			.ToList();
		A.CallTo(() => mockS3Client.ListObjectsV2Async(A<ListObjectsV2Request>._, A<Cancel>._)).Returns(new ListObjectsV2Response
		{
			S3Objects = remote
		});
		var planStrategy = new AwsS3SyncPlanStrategy(new LoggerFactory(), mockS3Client, "fake", context);

		var plan = await planStrategy.Plan(null, [], Cancel.None);

		plan.AddRequests.Should().ContainSingle(i => i.DestinationPath == "docs/_static/main-newhash0.js");
		plan.RetainedPaths.Should().HaveCount(10);
		plan.RetainedPaths.Should().NotContain("docs/_static/main-old00000.js");
		plan
			.DeleteRequests
			.Select(i => i.DestinationPath)
			.Should()
			.BeEquivalentTo("docs/_static/main-old00000.js", "docs/_static/styles.css");
		plan.TotalSyncRequests.Should().Be(3);
	}

	[Test]
	[Arguments(0, 10_000, 10_000, 0, 10_000, 0.2, false)]
	[Arguments(8_000, 10_000, 10_000, 0, 2000, 0.2, true)]
	[Arguments(7900, 10_000, 10_000, 0, 2100, 0.2, false)]
	[Arguments(10_000, 0, 10_000, 10_000, 0, 0.2, true)]
	[Arguments(2000, 0, 2000, 2000, 0, 0.2, true)]
	// When total files to sync is lower than 100 we enforce a minimum ratio of 0.8
	[Arguments(20, 40, 40, 0, 20, 0.2, true)]
	[Arguments(19, 100, 100, 0, 81, 0.2, false)]
	// When total files to sync is lower than 1000 we enforce a minimum ratio of 0.5
	[Arguments(200, 400, 400, 0, 200, 0.2, true)]
	[Arguments(199, 1000, 1000, 0, 801, 0.2, false)]
	public async Task ValidateAdditionsPlan(
		int localFiles,
		int remoteFiles,
		int totalFilesToSync,
		int totalFilesToAdd,
		int totalFilesToRemove,
		float deleteThreshold,
		bool valid
	)
	{
		var (validator, _, plan) = await SetupS3SyncContextSetup(localFiles, remoteFiles, deleteThreshold);

		// Assert

		plan.TotalSourceFiles.Should().Be(localFiles);
		plan.TotalSyncRequests.Should().Be(totalFilesToSync);

		plan.AddRequests.Count.Should().Be(totalFilesToAdd);
		plan.DeleteRequests.Count.Should().Be(totalFilesToRemove);

		var validationResult = validator.Validate(plan);
		if (plan.TotalSyncRequests <= 100)
			validationResult.DeleteThreshold.Should().Be(Math.Max(deleteThreshold, 0.8f));
		else if (plan.TotalSyncRequests <= 1000)
			validationResult.DeleteThreshold.Should().Be(Math.Max(deleteThreshold, 0.5f));

		validationResult
			.Valid
			.Should()
			.Be(valid, $"Delete ratio is {validationResult.DeleteRatio} when maximum is {validationResult.DeleteThreshold}");
	}

	[Test]
	[Arguments(10_000, 0, 10_000, 0, 0, 0.2, true)]
	[Arguments(2000, 0, 2000, 0, 0, 0.2, true)]
	[Arguments(0, 10_000, 10_000, 0, 10_000, 0.2, false)]
	[Arguments(0, 10_000, 10_000, 0, 10_000, 1.0, false)]
	[Arguments(20, 10_000, 10_000, 20, 9980, 0.2, false)]
	[Arguments(20, 10_000, 10_000, 20, 9980, 1.0, true)]
	[Arguments(8_000, 10_000, 10_000, 8000, 2000, 0.2, true)]
	[Arguments(7900, 10_000, 10_000, 7900, 2100, 0.2, false)]
	public async Task ValidateUpdatesPlan(
		int localFiles,
		int remoteFiles,
		int totalFilesToSync,
		int totalFilesToUpdate,
		int totalFilesToRemove,
		float deleteThreshold,
		bool valid
	)
	{
		var (validator, _, plan) = await SetupS3SyncContextSetup(localFiles, remoteFiles, deleteThreshold, "different-etag");

		// Assert

		plan.TotalSourceFiles.Should().Be(localFiles);
		plan.TotalSyncRequests.Should().Be(totalFilesToSync);

		plan.UpdateRequests.Count.Should().Be(totalFilesToUpdate);
		plan.DeleteRequests.Count.Should().Be(totalFilesToRemove);

		var validationResult = validator.Validate(plan);
		if (plan.TotalSyncRequests <= 100)
			validationResult.DeleteThreshold.Should().Be(Math.Max(deleteThreshold, 0.8f));
		else if (plan.TotalSyncRequests <= 1000)
			validationResult.DeleteThreshold.Should().Be(Math.Max(deleteThreshold, 0.5f));

		validationResult
			.Valid
			.Should()
			.Be(valid, $"Delete ratio is {validationResult.DeleteRatio} when maximum is {validationResult.DeleteThreshold}");
	}

	private static async Task<(DocsSyncPlanValidator validator, AwsS3SyncPlanStrategy planStrategy, SyncPlan plan)> SetupS3SyncContextSetup(
		int localFiles,
		int remoteFiles,
		float? deleteThreshold = null,
		string etag = "etag"
	)
	{
		// Arrange
		IReadOnlyCollection<IDiagnosticsOutput> diagnosticsOutputs = [];
		var collector = new DiagnosticsCollector(diagnosticsOutputs);
		var mockS3Client = A.Fake<IAmazonS3>();
		var fileSystem = new MockFileSystem(new MockFileSystemOptions
		{
			CurrentDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly"),
		});
		foreach (var i in Enumerable.Range(0, localFiles))
			fileSystem.AddFile($"docs/file-{i}.md", new MockFileData($"# Local Document {i}"));

		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var config = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var assembleFs2 = CheckoutsFileSystem.FromWorkingDirectory(fileSystem);
		var context = new AssembleContext(
			config,
			configurationContext,
			"dev",
			collector,
			assembleFs2,
			null,
			Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly")
		);

		var s3Objects = new List<S3Object>();
		foreach (var i in Enumerable.Range(0, remoteFiles))
		{
			s3Objects.Add(new S3Object { Key = $"docs/file-{i}.md", ETag = etag });
		}

		A.CallTo(() => mockS3Client.ListObjectsV2Async(A<ListObjectsV2Request>._, A<Cancel>._)).Returns(new ListObjectsV2Response
		{
			S3Objects = s3Objects
		});

		var mockEtagCalculator = A.Fake<IS3EtagCalculator>();
		A.CallTo(() => mockEtagCalculator.CalculateS3ETag(A<string>._, A<Cancel>._)).Returns("etag");
		var planStrategy = new AwsS3SyncPlanStrategy(new LoggerFactory(), mockS3Client, "fake", context, mockEtagCalculator);

		// Act
		var plan = await planStrategy.Plan(deleteThreshold, [], Cancel.None);
		var validator = new DocsSyncPlanValidator(new LoggerFactory());
		return (validator, planStrategy, plan);
	}

	// NotInParallel: this test subscribes the OTel in-memory exporter to the global activity source;
	// concurrent tests that also call Apply() emit activities that bleed into this exporter.
	[Test]
	[NotInParallel(nameof(AwsS3SyncApplyStrategy))] // TestApply asserts on spans from a process-wide ActivitySource
	public async Task TestApply()
	{
		// Arrange
		IReadOnlyCollection<IDiagnosticsOutput> diagnosticsOutputs = [];
		var collector = new DiagnosticsCollector(diagnosticsOutputs);
		var moxS3Client = A.Fake<IAmazonS3>();
		var moxTransferUtility = A.Fake<ITransferUtility>();
		var fileSystem = new MockFileSystem(
			new Dictionary<string, MockFileData>
			{
				{ "docs/add1.md", new MockFileData("# New Document 1") },
				{ "docs/add2.md", new MockFileData("# New Document 2") },
				{ "docs/add3.md", new MockFileData("# New Document 3") },
				{ "docs/skip.md", new MockFileData("# Skipped Document") },
				{ "docs/update.md", new MockFileData("# Existing Document") },
			},
			new MockFileSystemOptions { CurrentDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly"), }
		);
		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var config = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var checkoutDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly");
		var assembleFs3 = CheckoutsFileSystem.FromWorkingDirectory(fileSystem);
		var context = new AssembleContext(config, configurationContext, "dev", collector, assembleFs3);
		var plan = new SyncPlan
		{
			RemoteListingCompleted = true,
			DeleteThresholdDefault = null,
			ExcludePatterns = [],
			TotalRemoteFiles = 0,
			TotalSourceFiles = 5,
			TotalSyncRequests = 6,
			AddRequests =
			[
				new AddRequest { LocalPath = "docs/add1.md", DestinationPath = "docs/add1.md" },
				new AddRequest { LocalPath = "docs/add2.md", DestinationPath = "docs/add2.md" },
				new AddRequest { LocalPath = "docs/add3.md", DestinationPath = "docs/add3.md" }
			],
			UpdateRequests = [new UpdateRequest { LocalPath = "docs/update.md", DestinationPath = "docs/update.md" }],
			SkipRequests = [new SkipRequest { LocalPath = "docs/skip.md", DestinationPath = "docs/skip.md" }],
			DeleteRequests = [new DeleteRequest { DestinationPath = "docs/delete.md" }]
		};
		A.CallTo(() => moxS3Client.DeleteObjectsAsync(A<DeleteObjectsRequest>._, A<Cancel>._)).Returns(new DeleteObjectsResponse
		{
			HttpStatusCode = System.Net.HttpStatusCode.OK
		});
		var uploadRequests = new ConcurrentBag<TransferUtilityUploadRequest>();
		A
			.CallTo(() => moxTransferUtility.UploadAsync(A<TransferUtilityUploadRequest>._, A<Cancel>._))
			.Invokes((TransferUtilityUploadRequest request, Cancel _) => uploadRequests.Add(request))
			.Returns(Task.CompletedTask);

		// Configure OpenTelemetry to capture telemetry
		var exportedActivities = new List<Activity>();
		using var tracerProvider = Sdk
			.CreateTracerProviderBuilder()
			.AddSource(TelemetryConstants.AssemblerSyncInstrumentationName)
			.AddInMemoryExporter(exportedActivities)
			.Build();

		var applier = new AwsS3SyncApplyStrategy(new LoggerFactory(), moxS3Client, moxTransferUtility, "fake", context, collector);

		// Act
		await applier.Apply(plan, Cancel.None);

		// Assert - File operations
		uploadRequests.Count.Should().Be(4); // 3 add requests + 1 update request
		uploadRequests.Should().OnlyContain(r => r.BucketName == "fake");
		uploadRequests.Should().OnlyContain(r => r.PartSize == S3EtagCalculator.PartSize);
		uploadRequests.Select(r => r.Key).Should().BeEquivalentTo(["docs/add1.md", "docs/add2.md", "docs/add3.md", "docs/update.md"]);
		uploadRequests.Select(r => r.FilePath).Should().NotContain("docs/skip.md");

		A.CallTo(() => moxS3Client.DeleteObjectsAsync(A<DeleteObjectsRequest>._, A<Cancel>._)).MustHaveHappenedOnceExactly();

		A.CallTo(() => moxTransferUtility.UploadAsync(A<TransferUtilityUploadRequest>._, A<Cancel>._)).MustHaveHappened();
		A.CallTo(
			() => moxTransferUtility.UploadDirectoryAsync(A<TransferUtilityUploadDirectoryRequest>._, A<Cancel>._)
		).MustNotHaveHappened();

		// Assert - Telemetry spans are created
		exportedActivities.Should().Contain(a => a.DisplayName == "sync apply");
		exportedActivities.Should().Contain(a => a.DisplayName == "upload files");
		exportedActivities.Should().Contain(a => a.DisplayName == "delete files");

		// Assert - Telemetry tags contain correct aggregate counts
		var syncActivity = exportedActivities.First(a => a.DisplayName == "sync apply");
		var tagObjects = syncActivity.TagObjects.ToList();
		tagObjects.Should().Contain(
			t => t.Key == "docs.sync.files.added" && Convert.ToInt64(t.Value, System.Globalization.CultureInfo.InvariantCulture) == 3
		);
		tagObjects.Should().Contain(
			t => t.Key == "docs.sync.files.updated" && Convert.ToInt64(t.Value, System.Globalization.CultureInfo.InvariantCulture) == 1
		);
		tagObjects.Should().Contain(
			t => t.Key == "docs.sync.files.deleted" && Convert.ToInt64(t.Value, System.Globalization.CultureInfo.InvariantCulture) == 1
		);
		tagObjects.Should().Contain(
			t => t.Key == "docs.sync.files.skipped" && Convert.ToInt64(t.Value, System.Globalization.CultureInfo.InvariantCulture) == 1
		);
		tagObjects.Should().Contain(
			t => t.Key == "docs.sync.files.total" && Convert.ToInt64(t.Value, System.Globalization.CultureInfo.InvariantCulture) == 6
		);
	}

	[Test]
	[NotInParallel(nameof(AwsS3SyncApplyStrategy))]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Apply_TagsTheSpanWithTheCiRunOfTheInjectedEnvironmentOnly(bool inGitHubActions)
	{
		var collector = new DiagnosticsCollector([]);
		var fileSystem = new MockFileSystem(
			new Dictionary<string, MockFileData>(),
			new MockFileSystemOptions { CurrentDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly") }
		);
		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var context = new AssembleContext(
			AssemblyLoader.Create(configurationContext.ConfigurationFileProvider),
			configurationContext,
			"dev",
			collector,
			CheckoutsFileSystem.FromWorkingDirectory(fileSystem)
		);
		var plan = new SyncPlan
		{
			RemoteListingCompleted = true,
			DeleteThresholdDefault = null,
			ExcludePatterns = [],
			TotalRemoteFiles = 0,
			TotalSourceFiles = 0,
			TotalSyncRequests = 0,
			AddRequests = [],
			UpdateRequests = [],
			SkipRequests = [],
			DeleteRequests = []
		};
		var exportedActivities = new List<Activity>();
		using var tracerProvider = Sdk
			.CreateTracerProviderBuilder()
			.AddSource(TelemetryConstants.AssemblerSyncInstrumentationName)
			.AddInMemoryExporter(exportedActivities)
			.Build();
		var environment = new CiEnvironment(inGitHubActions);
		var applier = new AwsS3SyncApplyStrategy(
			new LoggerFactory(),
			A.Fake<IAmazonS3>(),
			A.Fake<ITransferUtility>(),
			"fake",
			context,
			collector,
			environment
		);

		await applier.Apply(plan, Cancel.None);

		var tags = exportedActivities
			.First(a => a.DisplayName == "sync apply")
			.TagObjects
			.ToDictionary(t => t.Key, t => t.Value?.ToString());
		if (inGitHubActions)
		{
			tags["cicd.pipeline.name"].Should().Be("Deploy docs");
			tags["cicd.pipeline.run.id"].Should().Be("12345");
			tags["cicd.pipeline.run.attempt"].Should().Be("2");
		}
		else
			tags.Keys.Should().NotContain(k => k.StartsWith("cicd.", StringComparison.Ordinal));
	}

	private sealed class CiEnvironment(bool inGitHubActions) : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) =>
			inGitHubActions
				? name switch
				{
					"GITHUB_ACTIONS" => "true",
					"GITHUB_WORKFLOW" => "Deploy docs",
					"GITHUB_RUN_ID" => "12345",
					"GITHUB_RUN_ATTEMPT" => "2",
					_ => null
				}
				: null;

		public bool IsRunningOnCI => inGitHubActions;
	}

	[Test]
	[NotInParallel(nameof(AwsS3SyncApplyStrategy))]
	public async Task TestApply_DeleteRequests_ChunksDeletesAtS3Limit()
	{
		IReadOnlyCollection<IDiagnosticsOutput> diagnosticsOutputs = [];
		var collector = new DiagnosticsCollector(diagnosticsOutputs);
		var moxS3Client = A.Fake<IAmazonS3>();
		var moxTransferUtility = A.Fake<ITransferUtility>();
		var fileSystem = new MockFileSystem(new MockFileSystemOptions
		{
			CurrentDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly"),
		});
		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var config = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var assembleFs = CheckoutsFileSystem.FromWorkingDirectory(fileSystem);
		var context = new AssembleContext(config, configurationContext, "dev", collector, assembleFs);
		var plan = new SyncPlan
		{
			RemoteListingCompleted = true,
			DeleteThresholdDefault = null,
			ExcludePatterns = [],
			TotalRemoteFiles = 1001,
			TotalSourceFiles = 1,
			TotalSyncRequests = 1001,
			AddRequests = [],
			UpdateRequests = [],
			SkipRequests = [],
			DeleteRequests = Enumerable.Range(0, 1001).Select(i => new DeleteRequest { DestinationPath = $"docs/delete-{i}.md" }).ToArray()
		};
		var deleteBatches = new ConcurrentBag<DeleteObjectsRequest>();
		A
			.CallTo(() => moxS3Client.DeleteObjectsAsync(A<DeleteObjectsRequest>._, A<Cancel>._))
			.Invokes((DeleteObjectsRequest request, Cancel _) => deleteBatches.Add(request))
			.Returns(new DeleteObjectsResponse { HttpStatusCode = System.Net.HttpStatusCode.OK });

		var applier = new AwsS3SyncApplyStrategy(new LoggerFactory(), moxS3Client, moxTransferUtility, "fake", context, collector);

		await applier.Apply(plan, Cancel.None);

		deleteBatches.Count.Should().Be(2);
		deleteBatches.Should().OnlyContain(r => r.Objects.Count <= 1000);
	}

	[Test]
	[NotInParallel(nameof(AwsS3SyncApplyStrategy))]
	public async Task Apply_UploadFailure_ReturnsFalse()
	{
		IReadOnlyCollection<IDiagnosticsOutput> diagnosticsOutputs = [];
		var collector = new DiagnosticsCollector(diagnosticsOutputs);
		var mockS3Client = A.Fake<IAmazonS3>();
		var mockTransferUtility = A.Fake<ITransferUtility>();
		var githubActionsService = A.Fake<ICoreService>();
		var outputDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly");
		var fileSystem = new MockFileSystem(
			new Dictionary<string, MockFileData> { { Path.Join(outputDirectory, "docs/add1.md"), new MockFileData("# New Document 1") } },
			new MockFileSystemOptions { CurrentDirectory = outputDirectory, }
		);
		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var config = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var assembleFs = CheckoutsFileSystem.FromWorkingDirectory(fileSystem);
		var context = new AssembleContext(config, configurationContext, "dev", collector, assembleFs);
		var plan = new SyncPlan
		{
			RemoteListingCompleted = true,
			DeleteThresholdDefault = null,
			ExcludePatterns = [],
			TotalRemoteFiles = 0,
			TotalSourceFiles = 1,
			TotalSyncRequests = 1,
			AddRequests = [new AddRequest { LocalPath = Path.Join(outputDirectory, "docs/add1.md"), DestinationPath = "docs/add1.md" }],
			UpdateRequests = [],
			SkipRequests = [],
			DeleteRequests = []
		};
		var planPath = Path.Join(outputDirectory, "sync-plan.json");
		await fileSystem.File.WriteAllTextAsync(planPath, SyncPlan.Serialize(plan), CancellationToken.None);
		A.CallTo(() => mockTransferUtility.UploadAsync(A<TransferUtilityUploadRequest>._, A<Cancel>._)).Throws(
			new AmazonS3Exception("Access denied")
		);
		var service = new IncrementalDeployService(new LoggerFactory(), githubActionsService, mockS3Client, mockTransferUtility);

		var applyOk = await service.Apply(collector, context, "fake", planPath, Cancel.None);

		applyOk.Should().BeFalse();
		collector.Errors.Should().Be(1);
	}

	[Test]
	[NotInParallel(nameof(AwsS3SyncApplyStrategy))]
	public async Task Apply_SetsContentTypeOnTypedUploads()
	{
		// Arrange
		IReadOnlyCollection<IDiagnosticsOutput> diagnosticsOutputs = [];
		var collector = new DiagnosticsCollector(diagnosticsOutputs);
		var moxTransferUtility = A.Fake<ITransferUtility>();
		var fileSystem = new MockFileSystem(
			new Dictionary<string, MockFileData>
			{
				{ "docs/api/es.yaml", new MockFileData("openapi: 3.1.0") },
				{ "docs/api/es.json", new MockFileData("{}") },
				{ "docs/index.md", new MockFileData("# Index") },
				{ "docs/index.html", new MockFileData("<h1>Index</h1>") },
			},
			new MockFileSystemOptions { CurrentDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly"), }
		);
		var configurationContext = TestHelpers.CreateConfigurationContext(fileSystem);
		var config = AssemblyLoader.Create(configurationContext.ConfigurationFileProvider);
		var context = new AssembleContext(
			config,
			configurationContext,
			"dev",
			collector,
			CheckoutsFileSystem.FromWorkingDirectory(fileSystem)
		);
		var plan = new SyncPlan
		{
			RemoteListingCompleted = true,
			DeleteThresholdDefault = null,
			ExcludePatterns = [],
			TotalRemoteFiles = 0,
			TotalSourceFiles = 4,
			TotalSyncRequests = 4,
			AddRequests =
			[
				new AddRequest { LocalPath = "docs/api/es.yaml", DestinationPath = "docs/api/es.yaml" },
				new AddRequest { LocalPath = "docs/api/es.json", DestinationPath = "docs/api/es.json" },
				new AddRequest { LocalPath = "docs/index.md", DestinationPath = "docs/index.md" },
				new AddRequest { LocalPath = "docs/index.html", DestinationPath = "docs/index.html" }
			],
			UpdateRequests = [],
			SkipRequests = [],
			DeleteRequests = []
		};
		var uploads = new ConcurrentBag<TransferUtilityUploadRequest>();
		A
			.CallTo(() => moxTransferUtility.UploadAsync(A<TransferUtilityUploadRequest>._, A<Cancel>._))
			.Invokes((TransferUtilityUploadRequest request, Cancel _) => uploads.Add(request))
			.Returns(Task.CompletedTask);
		var applier = new AwsS3SyncApplyStrategy(new LoggerFactory(), A.Fake<IAmazonS3>(), moxTransferUtility, "fake", context, collector);

		// Act
		await applier.Apply(plan, Cancel.None);

		// Assert
		uploads.Should().HaveCount(4);
		var byKey = uploads.ToDictionary(u => u.Key, u => u.ContentType);
		byKey["docs/api/es.yaml"].Should().Be("text/plain; charset=utf-8");
		byKey["docs/api/es.json"].Should().Be("application/json");
		byKey["docs/index.md"].Should().Be("text/markdown; charset=utf-8");
		byKey["docs/index.html"].Should().BeNull();
	}
}
