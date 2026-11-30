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
				hint  elasticsearch 9.3.0 has a published bundle. After upload the scrubber attaches the note to it, unless that bundle's entries carry no `file` annotations (a legacy or hand-authored bundle), which the scrubber skips.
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
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"hint  Could not tell whether elasticsearch 9.3.0 is released: Could not fetch the changelog registry from https://d10xozp44eyz7q.cloudfront.net/bundle/elasticsearch/registry.json: Response status code does not indicate success: 500 (Internal Server Error)."
			);
	}

	[Test]
	public async Task CreateNote_MalformedRegistry_StillWritesNoteAndHints()
	{
		var fetcher = new CdnChangelogFetcher(
			LoggerFactory,
			FileSystem,
			StubBundleRegistryHandler.WithRegistryBody("""{ "schema_version": 1, "bundles": [ null ] }""")
		);
		var service = new ChangelogCreationService(
			LoggerFactory,
			ConfigurationContext,
			FileSystem,
			MockGitHubService,
			releaseStatusFetcher: fetcher
		);
		var outputDir = CreateOutputDirectory();

		var result = await service.CreateNote(Collector, NoteFor("9.3.0", outputDir), TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		FileSystem.Directory.GetFiles(outputDir, "*.yml").Should().HaveCount(1);
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"hint  Could not tell whether elasticsearch 9.3.0 is released: The changelog registry at https://d10xozp44eyz7q.cloudfront.net/bundle/elasticsearch/registry.json has a missing or invalid bundle list."
			);
	}

	[Test]
	public async Task CreateNote_ProductListedInSeveralArguments_ReadsTheRegistryOnceAndHintsEachReleaseOnce()
	{
		var handler = new StubBundleRegistryHandler(("9.3.0.yaml", "9.3.0"));
		var service = new ChangelogCreationService(
			LoggerFactory,
			ConfigurationContext,
			FileSystem,
			MockGitHubService,
			releaseStatusFetcher: new CdnChangelogFetcher(LoggerFactory, FileSystem, handler)
		);
		var input = NoteFor("9.3.0|9.4.0", CreateOutputDirectory()) with
		{
			Products =
			[
				new ProductArgument { Product = "elasticsearch", Target = "9.3.0|9.4.0", Lifecycle = "ga" },
				new ProductArgument { Product = "elasticsearch", Target = "9.4.0|9.5.0", Lifecycle = "beta" }
			]
		};

		var result = await service.CreateNote(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		handler.RequestedPaths.Should().Equal("/bundle/elasticsearch/registry.json");
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			hint  elasticsearch 9.3.0 has a published bundle. After upload the scrubber attaches the note to it, unless that bundle's entries carry no `file` annotations (a legacy or hand-authored bundle), which the scrubber skips.
			hint  elasticsearch 9.4.0 has no published bundle yet: the note is included when that release is bundled.
			hint  elasticsearch 9.5.0 has no published bundle yet: the note is included when that release is bundled.
			"""
			);
	}

	[Test]
	public async Task CreateNote_SeveralVersionsOfOneProduct_ReadsTheRegistryOnce()
	{
		var handler = new StubBundleRegistryHandler(("9.3.0.yaml", "9.3.0"));
		var service = new ChangelogCreationService(
			LoggerFactory,
			ConfigurationContext,
			FileSystem,
			MockGitHubService,
			releaseStatusFetcher: new CdnChangelogFetcher(LoggerFactory, FileSystem, handler)
		);

		var result = await service.CreateNote(
			Collector,
			NoteFor("9.3.0|9.4.0|9.5.0", CreateOutputDirectory()),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		handler.RequestedPaths.Should().Equal("/bundle/elasticsearch/registry.json");
		Collector.Diagnostics.Should().HaveCount(3);
	}

	[Test]
	[NotInParallel]
	public async Task CreateNote_InvalidCdnUrl_StillWritesNoteAndSaysTheCheckDidNotRun()
	{
		var previous = Environment.GetEnvironmentVariable(ChangelogCdn.BaseUrlEnvironmentVariable);
		Environment.SetEnvironmentVariable(ChangelogCdn.BaseUrlEnvironmentVariable, "not a url");
		try
		{
			var handler = new StubBundleRegistryHandler(("9.3.0.yaml", "9.3.0"));
			var service = new ChangelogCreationService(
				LoggerFactory,
				ConfigurationContext,
				FileSystem,
				MockGitHubService,
				releaseStatusFetcher: new CdnChangelogFetcher(LoggerFactory, FileSystem, handler)
			);
			var outputDir = CreateOutputDirectory();

			var result = await service.CreateNote(Collector, NoteFor("9.3.0", outputDir), TestContext.Current!.Execution.CancellationToken);

			result.Should().BeTrue();
			FileSystem.Directory.GetFiles(outputDir, "*.yml").Should().HaveCount(1);
			handler.RequestedPaths.Should().BeEmpty();
			Collector
				.Diagnostics
				.ToSnapshotText()
				.Should()
				.MatchInlineSnapshot(
					"hint  Could not check whether the releases are published: DOCS_BUILDER_CHANGELOG_CDN is not an absolute http(s) URL."
				);
		}
		finally
		{
			Environment.SetEnvironmentVariable(ChangelogCdn.BaseUrlEnvironmentVariable, previous);
		}
	}

	private static CreateChangelogArguments NoteFor(string versions, string outputDir) =>
		new()
		{
			Title = "Known issue with aggregations",
			Type = "known-issue",
			Products = [new ProductArgument { Product = "elasticsearch", Target = versions, Lifecycle = "ga" }],
			Output = outputDir,
			IsNote = true
		};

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
