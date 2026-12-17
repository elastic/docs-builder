// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Assembler.Deploying;
using Elastic.Documentation.Assembler.Deploying.Redirects;
using Elastic.Documentation.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The redirects deploy reads the redirects file from the file system and hands it to the key value store it is given: no <c>aws</c> process runs.</summary>
public class DeployUpdateRedirectsServiceTests
{
	private sealed class RecordingStore : IRedirectsKeyValueStore
	{
		public List<(string Name, IReadOnlyDictionary<string, string> Redirects, bool NoDelete)> Updates { get; } = [];

		public void UpdateRedirects(string kvsName, IReadOnlyDictionary<string, string> sourcedRedirects, bool noDelete = false) =>
			Updates.Add((kvsName, sourcedRedirects, noDelete));
	}

	[Test]
	public async Task UpdateRedirects_HandsTheRedirectsOfTheFileToTheStoreOfTheEnvironment()
	{
		var fileSystem = new MockFileSystem();
		fileSystem.AddFile("/work/redirects.json", new MockFileData("""{ "/docs/old": "/docs/new" }"""));
		var store = new RecordingStore();
		var service = new DeployUpdateRedirectsService(NullLoggerFactory.Instance, fileSystem, store);
		var collector = new DiagnosticsCollector([]);

		var ok = await service.UpdateRedirects(
			collector,
			"prod",
			"/work/redirects.json",
			noDelete: true,
			ctx: TestContext.Current!.Execution.CancellationToken
		);

		ok.Should().BeTrue();
		var update = store.Updates.Should().ContainSingle().Which;
		update.Name.Should().Be("elastic-docs-v3-prod-redirects-kvs");
		update.Redirects.Should().Contain("/docs/old", "/docs/new");
		update.NoDelete.Should().BeTrue();
	}

	[Test]
	public async Task UpdateRedirects_WithoutARedirectsFile_IsAnErrorAndTouchesNoStore()
	{
		var store = new RecordingStore();
		var service = new DeployUpdateRedirectsService(NullLoggerFactory.Instance, new MockFileSystem(), store);
		var collector = new DiagnosticsCollector([]);

		var ok = await service.UpdateRedirects(
			collector,
			"prod",
			"/work/missing.json",
			ctx: TestContext.Current!.Execution.CancellationToken
		);

		ok.Should().BeFalse();
		store.Updates.Should().BeEmpty();
	}
}
