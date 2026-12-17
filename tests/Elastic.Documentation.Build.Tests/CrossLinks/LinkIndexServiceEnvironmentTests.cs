// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.InboundLinks;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests.CrossLinks;

/// <summary>The local links check reads CI from the environment it is given and its link index from the reader it is given.</summary>
public class LinkIndexServiceEnvironmentTests
{
	private sealed class UnreadLinkIndex : ILinkIndexReader
	{
		public string RegistryUrl => "https://link-index.example.test";
		public Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default) => throw new InvalidOperationException("read");
		public Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken = default) =>
			throw new InvalidOperationException("read");
	}

	private static MockFileSystem Repository()
	{
		var fileSystem = new MockFileSystem();
		fileSystem.AddFile("/repo/.git/config", new MockFileData("[remote \"origin\"]\n\turl = git@github.com:elastic/example.git\n"));
		fileSystem.AddFile("/repo/.git/HEAD", new MockFileData("ref: refs/heads/main\n"));
		fileSystem.AddFile("/repo/docs/docset.yml", new MockFileData("project: example\n"));
		return fileSystem;
	}

	[Test]
	public async Task CheckWithLocalLinksJson_OnCIWithoutTheFile_SkipsTheValidation()
	{
		var collector = new DiagnosticsCollector([]);
		var service = new LinkIndexService(
			NullLoggerFactory.Instance,
			Repository(),
			new UnreadLinkIndex(),
			MockEnvironmentVariables.CreateCI()
		);

		var ok = await service.CheckWithLocalLinksJson(collector, path: "/repo", ctx: TestContext.Current!.Execution.CancellationToken);

		ok.Should().BeTrue();
		collector.Errors.Should().Be(0);
	}
}
