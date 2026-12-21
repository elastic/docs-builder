// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Assembler.Building;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Isolated;
using Elastic.Documentation.Search;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The assembler build reports the findings of the search tuning rules, once, through its collector; the isolated build reports none.</summary>
public class SearchTuningReportingTests
{
	private static readonly SearchTuning Incomplete = SearchTuning.None with
	{
		Rules =
		[
			new QueryRule { RuleId = "r1", Type = QueryRuleType.Pinned, Criteria = [], Actions = new QueryRuleActions { Ids = ["x"] } }
		]
	};

	private static IConfigurationContext Context(MockFileSystem fs)
	{
		var context = TestHelpers.CreateConfigurationContext(fs, TestHelpers.CompleteVersioningSystems());
		return new ConfigurationContext
		{
			Catalog = context.Catalog,
			Endpoints = context.Endpoints,
			ConfigurationFileProvider = context.ConfigurationFileProvider,
			SearchTuning = Incomplete
		};
	}

	[Test]
	public async Task AssemblerBuild_SearchFindings_AreReportedOnce()
	{
		var fs = new MockFileSystem(new MockFileSystemOptions { CurrentDirectory = Paths.WorkingDirectoryRoot.FullName });
		var configContext = Context(fs);
		var assemblyConfig = AssemblyLoader.Create(configContext.ConfigurationFileProvider);
		var collector = new DiagnosticsCollector([]);
		var service = new AssemblerBuildService(
			new TestLoggerFactory(),
			assemblyConfig,
			configContext,
			new NullCoreService(),
			MockEnvironmentVariables.CreateLocal()
		);

		try
		{
			_ = await service.BuildAll(
				collector,
				new AssemblerBuildOptions { AssumeBuild = false },
				CheckoutsFileSystem.FromWorkingDirectory(fs),
				TestContext.Current!.Execution.CancellationToken
			);
		}
		catch (Exception)
		{
			// the build has no checkouts to build; the findings are written before it looks for them
		}

		collector.Warnings.Should().Be(1);
	}

	[Test]
	public async Task IsolatedBuild_SearchFindings_AreNotReported()
	{
		var fs = new MockFileSystem(
			new Dictionary<string, MockFileData>
			{
				["docs/docset.yml"] = new MockFileData("project: test\ntoc:\n- file: index.md\n"),
				["docs/index.md"] = new MockFileData("# Home")
			},
			new MockFileSystemOptions { CurrentDirectory = Paths.WorkingDirectoryRoot.FullName }
		);
		_ = fs.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, ".git"));
		var invocation = fs.DirectoryInfo.New(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs"));
		var service = new IsolatedBuildService(
			new TestLoggerFactory(),
			Context(fs),
			new NullCoreService(),
			MockEnvironmentVariables.CreateLocal(),
			new IsolatedBuildSeams { ReleaseNotesHandler = new ReleaseNotesNotPublishedHandler() }
		);
		var collector = new DiagnosticsCollector([]);

		try
		{
			_ = await service.BuildFrom(
				collector,
				new IsolatedBuildOptions(),
				DocumentationFileSystem.Resolve(invocation, new DocumentationScopeOptions { Inner = fs }),
				TestContext.Current!.Execution.CancellationToken
			);
		}
		catch (Exception)
		{
			// only the assembler build reports search tuning findings
		}

		collector.Warnings.Should().Be(0);
	}
}
