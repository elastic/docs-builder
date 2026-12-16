// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Actions.Core.Services;
using Amazon.S3;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.Creation;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Uploading;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// An invalid <c>products</c> block fails the load. A command must stop with that error and never carry on with
/// the built-in defaults, which would hide the repository's labels and rules. A missing file still loads the defaults.
/// </summary>
public class InvalidProductsConfigTests : ChangelogTestBase
{
	private const string Unknown = "example-missing-product";

	private const string Types =
		"""
		pivot:
		  types:
		    feature: "type:feature"
		    bug-fix: "type:bug"
		    breaking-change: "type:breaking"
		    enhancement:
		    deprecation:
		    docs:
		    known-issue:
		    other:
		    regression:
		    security:
		""";

	private static readonly string ConfigPath = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs", "changelog.yml");
	private static readonly string MissingPath = Path.Join(Paths.WorkingDirectoryRoot.FullName, "nowhere", "changelog.yml");

	private static readonly string InvalidConfig = Types
		+ $"""

		products:
		  default:
		    - product: {Unknown}
		""";

	private static readonly string DefaultMessage =
		$"Product '{Unknown}' in products_config.default is not in the list of available products from config/products.yml.";

	private static CancellationToken Ct => TestContext.Current!.Execution.CancellationToken;

	private ChangelogConfigurationLoader Loader => new(LoggerFactory, ConfigurationContext, FileSystem);

	private async Task Write(string yaml)
	{
		FileSystem.Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
		await FileSystem.File.WriteAllTextAsync(ConfigPath, yaml, Ct);
	}

	private static readonly string EntryDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs", "changelog");

	private async Task<string> WriteEntry()
	{
		FileSystem.Directory.CreateDirectory(EntryDirectory);
		var path = Path.Join(EntryDirectory, "100.yaml");
		await FileSystem.File.WriteAllTextAsync(
			path,
			"""
			title: Elasticsearch feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			prs:
			  - https://github.com/elastic/elasticsearch/pull/100
			""",
			Ct
		);
		return path;
	}

	private void AssertFailedWith(string message) =>
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains(message));

	[Test]
	[Arguments("default-without-id", "products:\n  default:\n    - lifecycle: ga\n", "Default product in products_config.default must have a product ID")]
	[Arguments("default-unknown", "products:\n  default:\n    - product: example-missing-product\n", "Product 'example-missing-product' in products_config.default is not in the list of available products from config/products.yml.")]
	[Arguments("implies-unknown-key", "products:\n  implies:\n    example-missing-product: [kibana]\n", "Product 'example-missing-product' in products_config.implies is not in the list of available products from config/products.yml.")]
	[Arguments("implied-unknown", "products:\n  implies:\n    elasticsearch: [example-missing-product]\n", "Product 'example-missing-product' implied by 'elasticsearch' in products_config.implies is not in the list of available products from config/products.yml.")]
	[Arguments("available-unknown", "products:\n  available: [elasticsearch, example-missing-product]\n", "Product 'example-missing-product' in changelog.yml is not in the list of available products from config/products.yml.")]
	public async Task Load_InvalidProductsBlock_FailsTheLoadWithTheSameMessage(string scenario, string products, string message)
	{
		await Write(Types + "\n" + products);

		var config = (await Loader.LoadChangelogConfiguration(Collector, ConfigPath, Ct)).ValueOrNull();

		config.Should().BeNull(scenario);
		AssertFailedWith(message);
	}

	[Test]
	public async Task Load_ValidProductsBlock_StillLoads()
	{
		await Write(Types + "\nproducts:\n  available: [elasticsearch]\n  default:\n    - product: kibana\n");

		var config = (await Loader.LoadChangelogConfiguration(Collector, ConfigPath, Ct)).ValueOrNull();

		config.Should().NotBeNull();
		config!.ProductsConfiguration!.Default!.Single().Product.Should().Be("kibana");
		Collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task Load_NoFile_FallsBackToDefaults()
	{
		var config = (await Loader.LoadChangelogConfiguration(Collector, MissingPath, Ct)).ValueOrNull();

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task EvaluatePr_InvalidProductsBlock_FailsWithoutDefaults()
	{
		await Write(InvalidConfig);
		var core = A.Fake<ICoreService>();
		var service = new ChangelogPrEvaluationService(
			LoggerFactory,
			ConfigurationContext,
			A.Fake<IGitHubPrService>(),
			core,
			RunnerTempFileSystem
		);

		var result = await service.EvaluatePr(
			Collector,
			new EvaluatePrArguments
			{
				Config = ConfigPath,
				Owner = "elastic",
				Repo = "test-repo",
				PrNumber = 42,
				PrTitle = "Fix something",
				PrLabels = ["type:feature"],
				HeadRef = "feature/test",
				HeadSha = "abc123",
				EventAction = "opened"
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
		A.CallTo(() => core.SetOutputAsync("status", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task ValidateLabels_InvalidProductsBlock_FailsWithoutDefaults()
	{
		await Write(InvalidConfig);
		var core = A.Fake<ICoreService>();
		var service = new ChangelogLabelValidationService(LoggerFactory, ConfigurationContext, core, RunnerTempFileSystem);

		var result = await service.ValidateLabels(
			Collector,
			new ValidateLabelsArguments
			{
				Config = ConfigPath,
				PrLabels = ["type:feature"],
				PrNumber = 0,
				HeadRef = "feature/test",
				HeadSha = "abc123",
				CanCommit = true
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
		A.CallTo(() => core.SetOutputAsync("status", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task ValidateEntries_InvalidProductsBlock_FailsWithoutDefaults()
	{
		await Write(InvalidConfig);
		var prService = A.Fake<IGitHubPrService>();
		var service = new ChangelogEntryValidationService(LoggerFactory, ConfigurationContext, prService, RunnerTempFileSystem);

		var result = await service.ValidateEntries(
			Collector,
			new ValidateEntriesArguments
			{
				ConfigFile = ConfigPath,
				Owner = "elastic",
				Repo = "elasticsearch",
				PrNumber = 42,
				PrLabels = [],
				Files = []
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
		A.CallTo(() => prService.FetchChangedFilesAsync(A<string>._, A<string>._, A<int>._, A<CancellationToken>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task PrepareArtifact_InvalidProductsBlock_FailsWithoutWritingMetadata()
	{
		await Write(InvalidConfig);
		var core = A.Fake<ICoreService>();
		var service = new ChangelogPrepareArtifactService(LoggerFactory, ConfigurationContext, core, RunnerTempFileSystem);
		var outputDir = Path.Join(Paths.WorkingDirectoryRoot.FullName, "output");

		var result = await service.PrepareArtifact(
			Collector,
			new PrepareArtifactArguments
			{
				StagingDir = Path.Join(Paths.WorkingDirectoryRoot.FullName, "staging"),
				OutputDir = outputDir,
				EvaluateStatus = "skipped",
				GenerateOutcome = "success",
				PrNumber = 42,
				HeadRef = "feature/test",
				HeadSha = "abc123",
				LabelTable = null,
				Config = ConfigPath
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
		RunnerTempFileSystem.File.Exists(Path.Join(outputDir, "metadata.json")).Should().BeFalse();
	}

	[Test]
	public async Task CreateChangelog_InvalidProductsBlock_Fails()
	{
		await Write(InvalidConfig);
		var service = new ChangelogCreationService(LoggerFactory, ConfigurationContext, FileSystem, A.Fake<IGitHubPrService>());

		var result = await service.CreateChangelog(
			Collector,
			new CreateChangelogArguments
			{
				Products = [],
				Config = ConfigPath,
				Output = Path.Join(Paths.WorkingDirectoryRoot.FullName, "output"),
				Concise = true
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
	}

	[Test]
	public async Task BundleChangelogs_InvalidProductsBlock_FailsWithoutBundling()
	{
		await Write(InvalidConfig);
		_ = await WriteEntry();
		var service = new ChangelogBundlingService(LoggerFactory, FileSystem, ConfigurationContext);
		var output = Path.Join(Paths.WorkingDirectoryRoot.FullName, "out", "bundle.yaml");

		var result = await service.BundleChangelogs(
			Collector,
			new BundleChangelogsArguments
			{
				Config = ConfigPath,
				Directory = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs", "changelog"),
				All = true,
				Output = output
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
		FileSystem.File.Exists(output).Should().BeFalse();
	}

	[Test]
	public async Task RemoveChangelogs_InvalidProductsBlock_FailsAndKeepsTheEntries()
	{
		await Write(InvalidConfig);
		var entry = await WriteEntry();
		var service = new ChangelogRemoveService(LoggerFactory, FileSystem, ConfigurationContext);

		var result = await service.RemoveChangelogs(
			Collector,
			new ChangelogRemoveArguments
			{
				Config = ConfigPath,
				Directory = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs", "changelog"),
				All = true
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
		FileSystem.File.Exists(entry).Should().BeTrue();
	}

	[Test]
	[Arguments(ArtifactType.Changelog)]
	[Arguments(ArtifactType.Bundle)]
	public async Task Upload_InvalidProductsBlock_FailsWithoutScanningDefaultDirectories(ArtifactType artifactType)
	{
		await Write(InvalidConfig);
		var s3 = A.Fake<IAmazonS3>();
		var service = new ChangelogUploadService(
			LoggerFactory,
			fileSystem: FileSystem,
			configurationContext: ConfigurationContext,
			s3Client: s3
		);

		var result = await service.Upload(
			Collector,
			new ChangelogUploadArguments
			{
				ArtifactType = artifactType,
				Target = UploadTargetKind.S3,
				S3BucketName = "test-bucket",
				Config = ConfigPath,
				Owner = "elastic",
				Repo = "test-repo",
				Branch = "main"
			},
			Ct
		);

		result.Should().BeFalse();
		AssertFailedWith(DefaultMessage);
	}
}
