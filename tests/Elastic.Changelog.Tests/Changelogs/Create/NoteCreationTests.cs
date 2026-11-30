// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Creation;
using Elastic.Documentation;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;
using FakeItEasy;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs.Create;

public class NoteCreationTests() : CreateChangelogTestBase()
{
	[Test]
	public async Task CreateNote_WithAllRequiredFields_WritesNoteFile()
	{
		var service = CreateService();
		var outputDir = CreateOutputDirectory();

		var input = new CreateChangelogArguments
		{
			Title = "Slow rollover fix",
			Type = "bug-fix",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Output = outputDir,
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);

		var files = FileSystem.Directory.GetFiles(outputDir, "*.yml");
		files.Should().HaveCount(1);
		FileSystem.Path.GetFileName(files[0]).Should().StartWith("note-");
		var content = await FileSystem.File.ReadAllTextAsync(files[0], TestContext.Current!.Execution.CancellationToken);
		content
			.WithoutSchemaComments()
			.Should()
			.MatchInlineSnapshot(
				"""
			type: bug-fix
			products:
			  - product: elasticsearch
			    versions:
			      - 9.2.0
			    lifecycle: ga
			title: Slow rollover fix
			"""
			);
	}

	[Test]
	public async Task CreateNote_ReleasedAndUnreleasedVersions_HintsWhereTheNoteLands()
	{
		var fetcher = new CdnChangelogFetcher(LoggerFactory, FileSystem, new StubBundleRegistryHandler(("9.3.0.yaml", "9.3.0")));
		var service = new ChangelogCreationService(
			LoggerFactory,
			ConfigurationContext,
			FileSystem,
			MockGitHubService,
			releaseStatusFetcher: fetcher
		);

		var input = new CreateChangelogArguments
		{
			Title = "Known issue with aggregations",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0|9.4.0", Lifecycle = "ga" }],
			Output = CreateOutputDirectory(),
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			hint  elasticsearch 9.3.0 is already released: once uploaded, the scrubber attaches this note to the published release.
			hint  elasticsearch 9.4.0 has no published bundle yet: the note is included when that release is bundled.
			"""
			);
	}

	[Test]
	public async Task CreateNote_RegistryUnavailable_StillWritesNote()
	{
		var fetcher = new CdnChangelogFetcher(
			LoggerFactory,
			FileSystem,
			new StubBundleRegistryHandler(System.Net.HttpStatusCode.InternalServerError)
		);
		var service = new ChangelogCreationService(
			LoggerFactory,
			ConfigurationContext,
			FileSystem,
			MockGitHubService,
			releaseStatusFetcher: fetcher
		);
		var outputDir = CreateOutputDirectory();

		var input = new CreateChangelogArguments
		{
			Title = "Known issue with aggregations",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }],
			Output = outputDir,
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileSystem.Directory.GetFiles(outputDir, "*.yml").Should().HaveCount(1);
	}

	[Test]
	public async Task CreateNote_ProductWithoutTarget_ReturnsError()
	{
		var service = CreateService();

		var input = new CreateChangelogArguments
		{
			Title = "Known issue",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "*", Lifecycle = "ga" }],
			Output = CreateOutputDirectory(),
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Product 'elasticsearch' must have at least one specific version for 'changelog note'. Use --products 'product version[|version2...] [lifecycle]' with a concrete version (for example, 'elasticsearch 9.3.0|9.4.0 ga' or 'cloud-serverless 2026-05-15')."
			);
	}

	[Test]
	public async Task CreateNote_EmptyTarget_ReturnsError()
	{
		var service = CreateService();

		var input = new CreateChangelogArguments
		{
			Title = "Known issue",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "", Lifecycle = "ga" }],
			Output = CreateOutputDirectory(),
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error  Product 'elasticsearch' must have at least one specific version for 'changelog note'. Use --products 'product version[|version2...] [lifecycle]' with a concrete version (for example, 'elasticsearch 9.3.0|9.4.0 ga' or 'cloud-serverless 2026-05-15')."
			);
	}

	[Test]
	public async Task CreateNote_NameOverridesSlug_UsesProvidedName()
	{
		var service = CreateService();
		var outputDir = CreateOutputDirectory();

		var input = new CreateChangelogArguments
		{
			Title = "Some very long title that would produce a different slug",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Output = outputDir,
			IsNote = true,
			NoteName = "tsdb-gap"
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		var files = FileSystem.Directory.GetFiles(outputDir, "*.yml");
		files.Should().HaveCount(1);
		FileSystem.Path.GetFileName(files[0]).Should().Be("note-tsdb-gap.yml");
	}

	[Test]
	public async Task CreateNote_TitleSlugIsFilename_WhenNameAbsent()
	{
		var service = CreateService();
		var outputDir = CreateOutputDirectory();

		var input = new CreateChangelogArguments
		{
			Title = "Fix slow rollover",
			Type = "bug-fix",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Output = outputDir,
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		var files = FileSystem.Directory.GetFiles(outputDir, "*.yml");
		files.Should().HaveCount(1);
		FileSystem.Path.GetFileName(files[0]).Should().Be("note-fix-slow-rollover.yml");
	}

	[Test]
	public async Task CreateNote_NumericPrWithoutOwnerRepo_ReturnsError()
	{
		var service = CreateService();

		var input = new CreateChangelogArguments
		{
			Title = "Known limitation",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }],
			Prs = ["12345"],
			Output = CreateOutputDirectory(),
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error  When --prs is specified as just a number, both --owner and --repo must be provided");
	}

	[Test]
	public async Task CreateNote_NumericIssueWithoutOwnerRepo_ReturnsError()
	{
		var service = CreateService();

		var input = new CreateChangelogArguments
		{
			Title = "Known limitation",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }],
			Issues = ["456"],
			Output = CreateOutputDirectory(),
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error  When --issues is specified as just a number, both --owner and --repo must be provided");
	}

	[Test]
	public async Task CreateNote_WithPrs_AllowedWithoutError()
	{
		var service = CreateService();
		var outputDir = CreateOutputDirectory();

		var input = new CreateChangelogArguments
		{
			Title = "Known limitation",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }],
			Prs = ["https://github.com/elastic/elasticsearch/pull/12345"],
			Output = outputDir,
			IsNote = true,
			NoteName = "known-limitation"
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		var files = FileSystem.Directory.GetFiles(outputDir, "*.yml");
		files.Should().HaveCount(1);
		FileSystem.Path.GetFileName(files[0]).Should().Be("note-known-limitation.yml");
		var content = await FileSystem.File.ReadAllTextAsync(files[0], TestContext.Current!.Execution.CancellationToken);
		content
			.WithoutSchemaComments()
			.Should()
			.MatchInlineSnapshot(
				"""
			prs:
			  - "https://github.com/elastic/elasticsearch/pull/12345"
			type: known-issue
			products:
			  - product: elasticsearch
			    versions:
			      - 9.3.0
			    lifecycle: ga
			title: Known limitation
			"""
			);
	}

	[Test]
	public async Task CreateNote_MixedNumericAndUrlPrWithoutOwnerRepo_ReturnsError()
	{
		var service = CreateService();

		var input = new CreateChangelogArguments
		{
			Title = "Known limitation",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }],
			Prs = ["12345", "https://github.com/elastic/elasticsearch/pull/999"],
			Output = CreateOutputDirectory(),
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error  When --prs contains any bare number, both --owner and --repo must be provided");
	}

	[Test]
	public async Task CreateNote_MixedNumericAndUrlIssueWithoutOwnerRepo_ReturnsError()
	{
		var service = CreateService();

		var input = new CreateChangelogArguments
		{
			Title = "Known limitation",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.3.0", Lifecycle = "ga" }],
			Issues = ["456", "https://github.com/elastic/elasticsearch/issues/789"],
			Output = CreateOutputDirectory(),
			IsNote = true
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error  When --issues contains any bare number, both --owner and --repo must be provided");
	}

	[Test]
	public async Task CreateNote_InCI_ExtractionDisabledByCli_ClearsCIDescription()
	{
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature: "type:feature"
			    bug-fix: "type:bug-fix"
			    breaking-change: "type:breaking-change"
			    known-issue:
			lifecycles:
			  - preview
			  - beta
			  - ga
			""";
		var configPath = await CreateConfigDirectory(configContent);

		var env = A.Fake<IEnvironmentVariables>();
		A.CallTo(() => env.IsRunningOnCI).Returns(true);
		A.CallTo(() => env.GetEnvironmentVariable("CHANGELOG_PR_NUMBER")).Returns(null);
		A.CallTo(() => env.GetEnvironmentVariable("CHANGELOG_TITLE")).Returns(null);
		A.CallTo(() => env.GetEnvironmentVariable("CHANGELOG_DESCRIPTION")).Returns("CI injected description that should be suppressed");
		A.CallTo(() => env.GetEnvironmentVariable("CHANGELOG_TYPE")).Returns(null);
		A.CallTo(() => env.GetEnvironmentVariable("CHANGELOG_OWNER")).Returns(null);
		A.CallTo(() => env.GetEnvironmentVariable("CHANGELOG_REPO")).Returns(null);
		A.CallTo(() => env.GetEnvironmentVariable("CHANGELOG_PRODUCTS")).Returns(null);

		var service = CreateService(env);
		var outputDir = CreateOutputDirectory();

		var input = new CreateChangelogArguments
		{
			Title = "Known memory leak",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = "9.2.0", Lifecycle = "ga" }],
			Config = configPath,
			Output = outputDir,
			IsNote = true,
			ExtractReleaseNotes = false
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue(
			$"Errors: {string.Join("; ", Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message))}"
		);
		Collector.Errors.Should().Be(0);
		var files = FileSystem.Directory.GetFiles(outputDir, "*.yml");
		files.Should().HaveCount(1);
		var content = await FileSystem.File.ReadAllTextAsync(files[0], TestContext.Current!.Execution.CancellationToken);
		content
			.WithoutSchemaComments()
			.Should()
			.MatchInlineSnapshot(
				"""
			type: known-issue
			products:
			  - product: elasticsearch
			    versions:
			      - 9.2.0
			    lifecycle: ga
			title: Known memory leak
			"""
			);
	}
}
