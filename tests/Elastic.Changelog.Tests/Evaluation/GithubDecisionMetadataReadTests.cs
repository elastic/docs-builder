// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.Tests.Changelogs;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;

namespace Elastic.Changelog.Tests.Evaluation;

public class GithubDecisionMetadataReadTests() : ChangelogTestBase()
{
	private static readonly string Root = Paths.WorkingDirectoryRoot.FullName;

	private string MetadataPath =>
		RunnerTempFileSystem.Path.GetFullPath(
			RunnerTempFileSystem.Path.Combine(Root, GithubDecisionMetadataWriter.ArtifactDir, GithubDecisionMetadataWriter.MetadataFilename)
		);

	private GithubDecisionMetadataWriter Writer => new(LoggerFactory, RunnerTempFileSystem);

	private static GithubDecisionMetadata Metadata(int prNumber = 42, bool commentOnSuccess = false) =>
		new()
		{
			PrNumber = prNumber,
			HeadRef = "feature/test",
			HeadSha = "abc123",
			Status = "proceed",
			IsFork = false,
			CanCommit = true,
			MaintainerCanModify = false,
			CommentOnSuccess = commentOnSuccess
		};

	private void WriteRaw(string content)
	{
		_ = RunnerTempFileSystem.Directory.CreateDirectory(RunnerTempFileSystem.Path.GetDirectoryName(MetadataPath)!);
		RunnerTempFileSystem.File.WriteAllText(MetadataPath, content);
	}

	[Test]
	public async Task ReadAsync_WrittenFile_IsLoaded()
	{
		await Writer.WriteAsync(Collector, Metadata(), CancellationToken.None);

		var read = await Writer.ReadAsync(MetadataPath, CancellationToken.None);

		read.Value.Should().BeOfType<Loaded<GithubDecisionMetadata>>().Which.Value.PrNumber.Should().Be(42);
	}

	[Test]
	public async Task ReadAsync_NoFile_IsMissing() =>
		(await Writer.ReadAsync(MetadataPath, CancellationToken.None)).Value.Should().BeOfType<Missing>();

	[Test]
	[Arguments("{ not json")]
	[Arguments("null")]
	public async Task ReadAsync_FileThatCannotBeUsed_IsUnreadable(string content)
	{
		WriteRaw(content);

		var read = await Writer.ReadAsync(MetadataPath, CancellationToken.None);

		read
			.Value
			.Should()
			.BeOfType<Unreadable<GithubDecisionMetadata>>()
			.Which
			.Findings
			.Should()
			.ContainSingle()
			.Which
			.File
			.Should()
			.Be(MetadataPath);
	}

	[Test]
	public async Task WriteAsync_UnreadableExistingFile_IsLeftAloneAndReportedAsAnError()
	{
		WriteRaw("{ not json");

		await Writer.WriteAsync(Collector, Metadata(commentOnSuccess: false), CancellationToken.None);

		RunnerTempFileSystem.File.ReadAllText(MetadataPath).Should().Be("{ not json");
		var error = Collector.Diagnostics.Should().ContainSingle().Which;
		error.Severity.Should().Be(Severity.Error);
		error.File.Should().Be(MetadataPath);
	}

	[Test]
	public async Task WriteAsync_NoExistingFile_Writes()
	{
		await Writer.WriteAsync(Collector, Metadata(commentOnSuccess: false), CancellationToken.None);

		Collector.Diagnostics.Should().BeEmpty();
		(await Writer.ReadAsync(MetadataPath, CancellationToken.None)).ValueOrNull()!.PrNumber.Should().Be(42);
	}
}
