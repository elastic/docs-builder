// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using Actions.Core.Services;
using Amazon.S3;
using Amazon.S3.Transfer;
using AwesomeAssertions;
using Elastic.Codex;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Deploying.Synchronization;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Testing;
using FakeItEasy;
using Microsoft.Extensions.Logging;
using Nullean.Snapshots;

namespace Elastic.Documentation.Deploying.Tests;

public class SyncPlanLoaderTests
{
	private sealed class CapturingCollector() : DiagnosticsCollector([])
	{
		private readonly List<Diagnostic> _diagnostics = [];

		public IReadOnlyCollection<Diagnostic> Diagnostics => _diagnostics;

		public override void Write(Diagnostic diagnostic)
		{
			IncrementSeverityCount(diagnostic);
			_diagnostics.Add(diagnostic);
		}
	}

	private static readonly SyncPlan RealShapedPlan = new()
	{
		DeleteThresholdDefault = null,
		ExcludePatterns = [],
		RemoteListingCompleted = true,
		TotalSourceFiles = 3,
		TotalRemoteFiles = 3,
		TotalSyncRequests = 3,
		DeleteRequests = [new DeleteRequest { DestinationPath = "docs/delete.md" }],
		AddRequests = [new AddRequest { LocalPath = "/out/docs/add.md", DestinationPath = "docs/add.md" }],
		UpdateRequests = [],
		SkipRequests = [new SkipRequest { LocalPath = "/out/docs/skip.md", DestinationPath = "docs/skip.md" }]
	};

	[Test]
	public void Load_APlanItWrote_IsLoaded()
	{
		var loaded = SyncPlanLoader.Load(SyncPlan.Serialize(RealShapedPlan));

		loaded.Value.Should().BeOfType<SyncPlanLoaded>().Which.Plan.Should().BeEquivalentTo(RealShapedPlan);
	}

	[Test]
	[Arguments("{ not json")]
	[Arguments("null")]
	[Arguments("{}")]
	[Arguments("")]
	public void Load_AMalformedPlan_IsReportedNotThrown(string json) =>
		SyncPlanLoader.Load(json).Value.Should().BeOfType<SyncPlanMalformed>().Which.Problem.Should().NotBeNullOrWhiteSpace();

	[Test]
	public void Load_ARealShapedPlan_Validates() =>
		new DocsSyncPlanValidator(new LoggerFactory()).Validate(RealShapedPlan).Valid.Should().BeTrue();

	[Test]
	[Arguments("{ not json")]
	[Arguments("null")]
	public async Task Apply_AMalformedPlan_FailsWithOneErrorAndNoStackTrace(string planJson)
	{
		var outputDir = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "codex", "docs");
		var planPath = Path.Join(outputDir, "sync-plan.json");
		var fs = new MockFileSystem(
			new Dictionary<string, MockFileData> { { planPath, new MockFileData(planJson) } },
			new MockFileSystemOptions { CurrentDirectory = outputDir }
		);
		var s3 = A.Fake<IAmazonS3>();
		var xfer = A.Fake<ITransferUtility>();
		var collector = new CapturingCollector();
		var configFile = fs.FileInfo.New(Path.Join(Paths.WorkingDirectoryRoot.FullName, "codex.yml"));
		var context = new CodexContext(
			new CodexConfiguration { Environment = "dev" },
			configFile,
			collector,
			CheckoutsFileSystem.FromWorkingDirectory(fs),
			null,
			outputDir
		);
		var svc = new IncrementalDeployService(new LoggerFactory(), A.Fake<ICoreService>(), s3, xfer);

		var ok = await svc.Apply(collector, context, "fake-bucket", planPath, Cancel.None);

		ok.Should().BeFalse();
		collector.Diagnostics.Should().ContainSingle().Which.Severity.Should().Be(Severity.Error);
		collector.Diagnostics.Single().Message.Should().NotContain("   at ");
		collector
			.Diagnostics
			.ToSnapshotText(firstLineOnly: true)
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/.artifacts/codex/docs/sync-plan.json Plan file is not a valid sync plan, regenerate it with the plan command"
			);
		A.CallTo(s3).MustNotHaveHappened();
		A.CallTo(xfer).MustNotHaveHappened();
	}
}
