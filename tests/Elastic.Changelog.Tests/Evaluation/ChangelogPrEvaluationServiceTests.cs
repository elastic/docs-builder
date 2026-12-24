// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Actions.Core.Services;
using AwesomeAssertions;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Tests.Changelogs;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Testing;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Evaluation;

public class ChangelogPrEvaluationServiceTests : ChangelogTestBase
{
	private readonly IGitHubPrService _mockGitHub;
	private readonly ICoreService _mockCore;

	// Minimal valid YAML config that satisfies all required types
	private const string MinimalConfig =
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

	private const string ConfigWithProducts =
		"""
		pivot:
		  types:
		    feature: "type:feature"
		    bug-fix: "type:bug"
		    breaking-change: "type:breaking"
		    enhancement: ">enhancement"
		    deprecation:
		    docs:
		    known-issue:
		    other:
		    regression:
		    security:
		  products:
		    cloud-hosted: "@Product:ECH"
		    cloud-serverless: "@Product:ESS"
		""";

	public ChangelogPrEvaluationServiceTests() : base()
	{
		_mockGitHub = A.Fake<IGitHubPrService>();
		_mockCore = A.Fake<ICoreService>();

		// FakeItEasy returns "" for string by default; ensure GitHub methods return null
		A.CallTo(
			() => _mockGitHub.FetchLastFileCommitAuthorAsync(A<string>._, A<string>._, A<string>._, A<string>._, A<CancellationToken>._)
		).Returns((string?)null);
		A.CallTo(() => _mockGitHub.FetchCommitAuthorAsync(A<string>._, A<string>._, A<string>._, A<CancellationToken>._)).Returns(
			(string?)null
		);
	}

	private ChangelogPrEvaluationService CreateService() =>
		new(LoggerFactory, ConfigurationContext, _mockGitHub, _mockCore, RunnerTempFileSystem);

	private EvaluatePrArguments DefaultArgs(
		string eventAction = "opened",
		bool titleChanged = false,
		bool bodyChanged = false,
		string prTitle = "Fix something",
		string? prBody = null,
		string[]? prLabels = null,
		string? config = null
	)
	{
		config ??= Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml");
		return new()
		{
			Config = config,
			Owner = "elastic",
			Repo = "test-repo",
			PrNumber = 42,
			PrTitle = prTitle,
			PrBody = prBody,
			PrLabels = prLabels ?? ["type:feature"],
			HeadRef = "feature/test",
			HeadSha = "abc123",
			EventAction = eventAction,
			TitleChanged = titleChanged,
			BodyChanged = bodyChanged
		};
	}

	private async Task WriteMinimalConfig(string? configPath = null, string? content = null)
	{
		configPath ??= Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml");
		var dir = FileSystem.Path.GetDirectoryName(configPath)!;
		FileSystem.Directory.CreateDirectory(dir);
		await FileSystem.File.WriteAllTextAsync(configPath, content ?? MinimalConfig);
	}

	private void VerifyOutputSet(string name, string value) => A.CallTo(() => _mockCore.SetOutputAsync(name, value)).MustHaveHappened();

	[Test]
	public async Task EvaluatePr_EditedNoRelevantChange_ReturnsSkipped()
	{
		var service = CreateService();
		var args = DefaultArgs(eventAction: "edited", titleChanged: false, bodyChanged: false);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "skipped");
		VerifyOutputSet("should-generate", "false");
	}

	[Test]
	public async Task EvaluatePr_EditedWithTitleChange_DoesNotSkip()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(eventAction: "edited", titleChanged: true);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("should-generate", "true");
	}

	[Test]
	public async Task EvaluatePr_EditedWithBodyChange_DoesNotSkip()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(eventAction: "edited", bodyChanged: true);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("should-generate", "true");
	}

	[Test]
	public async Task EvaluatePr_BotCommit_ReturnsSkipped()
	{
		A.CallTo(() => _mockGitHub.FetchCommitAuthorAsync("elastic", "test-repo", "abc123", A<CancellationToken>._)).Returns(
			"github-actions[bot]"
		);

		var service = CreateService();
		var args = DefaultArgs(eventAction: "synchronize");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "skipped");
	}

	[Test]
	public async Task EvaluatePr_ManuallyEdited_PrFilename_ReturnsManuallyEdited()
	{
		FileSystem.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog"));
		await FileSystem.File.WriteAllTextAsync(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog/42.yaml"),
			"title: test",
			TestContext.Current!.Execution.CancellationToken
		);

		A.CallTo(
			() => _mockGitHub.FetchLastFileCommitAuthorAsync(
				"elastic",
				"test-repo",
				"docs/changelog/42.yaml",
				"feature/test",
				A<CancellationToken>._
			)
		).Returns("human-user");

		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "manually-edited");
	}

	[Test]
	public async Task EvaluatePr_ManuallyEdited_TimestampFilename_ReturnsManuallyEdited()
	{
		FileSystem.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog"));
		await FileSystem.File.WriteAllTextAsync(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog/1735689600-fix-something.yaml"),
			"title: Fix something\nprs:\n  - \"42\"",
			TestContext.Current!.Execution.CancellationToken
		);

		A.CallTo(
			() => _mockGitHub.FetchLastFileCommitAuthorAsync(
				"elastic",
				"test-repo",
				"docs/changelog/1735689600-fix-something.yaml",
				"feature/test",
				A<CancellationToken>._
			)
		).Returns("human-user");

		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "manually-edited");
	}

	[Test]
	public async Task EvaluatePr_NoExistingFile_SkipsManualEditCheck()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		A.CallTo(
			() => _mockGitHub.FetchLastFileCommitAuthorAsync(A<string>._, A<string>._, A<string>._, A<string>._, A<CancellationToken>._)
		).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_NoTitle_ReturnsNoTitle()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prTitle: "");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-title");
	}

	[Test]
	public async Task EvaluatePr_NoTypeLabel_ReturnsNoLabel()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["unrelated-label"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		VerifyOutputSet("should-generate", "false");
		A.CallTo(() => _mockCore.SetOutputAsync("label-table", A<string>.That.Contains("type:feature"))).MustHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_NoTypeLabel_WithProductConfig_OutputsProductLabelTable()
	{
		await WriteMinimalConfig(Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml"), ConfigWithProducts);
		var service = CreateService();
		var args = DefaultArgs(
			prLabels: ["unrelated-label"],
			config: Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml")
		);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>.That.Contains("@Product:ECH"))).MustHaveHappened();
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>.That.Contains("cloud-hosted"))).MustHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_NoTypeLabel_WithProductLabels_DoesNotOutputProductLabelTable()
	{
		await WriteMinimalConfig(Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml"), ConfigWithProducts);
		var service = CreateService();
		var args = DefaultArgs(
			prLabels: ["@Product:ECH"],
			config: Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml")
		);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_HappyPath_ReturnsSuccess()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("should-generate", "true");
		VerifyOutputSet("title", "Fix something");
		VerifyOutputSet("type", "feature");
	}

	[Test]
	public async Task EvaluatePr_StripTitlePrefix_RemovesBrackets()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prTitle: "[Inference API] Fix timeout handling") with { StripTitlePrefix = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Fix timeout handling");
	}

	[Test]
	public async Task EvaluatePr_StripTitlePrefix_RemovesKibanaStyleTeamHyphenSeparator()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prTitle: "[Cases] - Enable cases numerical id service") with { StripTitlePrefix = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Enable cases numerical id service");
	}

	[Test]
	public async Task EvaluatePr_NoConfig_UsesDefaults()
	{
		var service = CreateService();
		var args = DefaultArgs(config: "/nonexistent/changelog.yml");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
	}

	[Test]
	public void BuildLabelTable_WithEntries_BuildsMarkdownTable()
	{
		var labelToType = new Dictionary<string, string> { ["type:feature"] = "feature", ["type:bug"] = "bug-fix" };

		var table = ChangelogPrEvaluationService.BuildLabelTable(labelToType);

		table.Should().Contain("| Label | Type |");
		table.Should().Contain("| `type:feature` | feature |");
		table.Should().Contain("| `type:bug` | bug-fix |");
	}

	[Test]
	public void BuildLabelTable_NullOrEmpty_ReturnsEmpty()
	{
		ChangelogPrEvaluationService.BuildLabelTable(null).Should().BeEmpty();
		ChangelogPrEvaluationService.BuildLabelTable(new Dictionary<string, string>()).Should().BeEmpty();
	}

	[Test]
	public void BuildProductLabelTable_WithEntries_BuildsMarkdownTable()
	{
		var labelToProducts = new Dictionary<string, string> { ["@Product:ECH"] = "cloud-hosted", ["@Product:ESS"] = "cloud-serverless" };

		var table = ChangelogPrEvaluationService.BuildProductLabelTable(labelToProducts);

		table.Should().Contain("| Label | Product |");
		table.Should().Contain("| `@Product:ECH` | cloud-hosted |");
		table.Should().Contain("| `@Product:ESS` | cloud-serverless |");
	}

	[Test]
	public void BuildProductLabelTable_NullOrEmpty_ReturnsEmpty()
	{
		ChangelogPrEvaluationService.BuildProductLabelTable(null).Should().BeEmpty();
		ChangelogPrEvaluationService.BuildProductLabelTable(new Dictionary<string, string>()).Should().BeEmpty();
	}

	[Test]
	public void BuildMappingTable_UsesCustomHeaders()
	{
		var mapping = new Dictionary<string, string> { ["key1"] = "value1" };

		var table = ChangelogPrEvaluationService.BuildMappingTable(mapping, "Custom Key", "Custom Value");

		table.Should().Contain("| Custom Key | Custom Value |");
		table.Should().Contain("| `key1` | value1 |");
	}

	[Test]
	public async Task EvaluatePr_ExistingTimestampFile_OutputsFilename()
	{
		await WriteMinimalConfig();
		FileSystem.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog"));
		await FileSystem.File.WriteAllTextAsync(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog/1735689600-fix-something.yaml"),
			"title: Fix something\nprs:\n  - \"42\"",
			TestContext.Current!.Execution.CancellationToken
		);

		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("existing-changelog-filename", "1735689600-fix-something.yaml");
	}

	[Test]
	public async Task EvaluatePr_ExistingPrFile_OutputsFilename()
	{
		await WriteMinimalConfig();
		FileSystem.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog"));
		await FileSystem.File.WriteAllTextAsync(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog/42.yaml"),
			"title: Fix something",
			TestContext.Current!.Execution.CancellationToken
		);

		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("existing-changelog-filename", "42.yaml");
	}

	[Test]
	public void FindExistingChangelog_PrFilename_FindsByName()
	{
		var dir = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog");
		FileSystem.Directory.CreateDirectory(dir);
		FileSystem.File.WriteAllText(Path.Join(dir, "42.yaml"), "title: test");

		var service = CreateService();
		var result = service.FindExistingChangelog(dir, 42);

		result.Should().Be("42.yaml");
	}

	[Test]
	[Arguments("42.yml", "42.yml")]
	[Arguments("42-fix-search.yml", "42-fix-search.yml")]
	[Arguments("42-fix-search.yaml", "42-fix-search.yaml")]
	[Arguments("420-other.yml", null)]
	public void FindExistingChangelog_NamedForPr_FindsEveryAcceptedSpelling(string fileName, string? expected)
	{
		var dir = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog");
		FileSystem.Directory.CreateDirectory(dir);
		FileSystem.File.WriteAllText(Path.Join(dir, fileName), "title: test");

		var result = CreateService().FindExistingChangelog(dir, 42);

		result.Should().Be(expected);
	}

	[Test]
	public void FindExistingChangelog_TimestampFilename_FindsByContent()
	{
		var dir = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog");
		FileSystem.Directory.CreateDirectory(dir);
		FileSystem.File.WriteAllText(Path.Join(dir, "1735689600-fix.yaml"), "title: Fix\nprs:\n  - \"42\"");

		var service = CreateService();
		var result = service.FindExistingChangelog(dir, 42);

		result.Should().Be("1735689600-fix.yaml");
	}

	[Test]
	public void FindExistingChangelog_GitHubUrl_FindsByContent()
	{
		var dir = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog");
		FileSystem.Directory.CreateDirectory(dir);
		FileSystem.File.WriteAllText(
			Path.Join(dir, "1735689600-fix.yaml"),
			"title: Fix\nprs:\n  - \"https://github.com/elastic/test-repo/pull/42\""
		);

		var service = CreateService();
		var result = service.FindExistingChangelog(dir, 42);

		result.Should().Be("1735689600-fix.yaml");
	}

	[Test]
	public void FindExistingChangelog_NoMatch_ReturnsNull()
	{
		var dir = Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog");
		FileSystem.Directory.CreateDirectory(dir);
		FileSystem.File.WriteAllText(Path.Join(dir, "99.yaml"), "title: other PR");

		var service = CreateService();
		var result = service.FindExistingChangelog(dir, 42);

		result.Should().BeNull();
	}

	[Test]
	public void FindExistingChangelog_DirectoryMissing_ReturnsNull()
	{
		var service = CreateService();
		var result = service.FindExistingChangelog(Path.Join(Paths.WorkingDirectoryRoot.FullName, "nonexistent/path"), 42);

		result.Should().BeNull();
	}

	[Test]
	[Arguments("prs:\n  - \"42\"", true)]
	[Arguments("prs:\n  - '42'", true)]
	[Arguments("prs:\n  - \"https://github.com/elastic/repo/pull/42\"", true)]
	[Arguments("prs:\n  - \"142\"", false)]
	[Arguments("prs:\n  - \"4\"", false)]
	[Arguments("title: Issue #42 was fixed", false)]
	public void ContentReferencesPr_MatchesPrNumberCorrectly(string content, bool expected) =>
		ChangelogPrEvaluationService.ContentReferencesPr(content, "42").Should().Be(expected);

	[Test]
	public async Task EvaluatePr_WithImpliedProducts_OutputsTheImpliedProductsToo()
	{
		await WriteMinimalConfig(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml"),
			ConfigWithProducts + "\nproducts:\n  implies:\n    cloud-hosted: [cloud-serverless]\n"
		);
		var service = CreateService();
		var args = DefaultArgs(
			prLabels: [">enhancement", "@Product:ECH"],
			config: Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml")
		);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("products", "cloud-hosted, cloud-serverless");
	}

	[Test]
	public async Task EvaluatePr_WithProductLabels_OutputsProductsAndNoTable()
	{
		await WriteMinimalConfig(Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml"), ConfigWithProducts);
		var service = CreateService();
		var args = DefaultArgs(
			prLabels: [">enhancement", "@Product:ECH", "@Product:ESS"],
			config: Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml")
		);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("type", "enhancement");
		VerifyOutputSet("products", "cloud-hosted, cloud-serverless");
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_WithoutProductLabels_ReturnsNoLabelAndOutputsProductLabelTable()
	{
		await WriteMinimalConfig(Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml"), ConfigWithProducts);
		var service = CreateService();
		var args = DefaultArgs(
			prLabels: ["type:feature"],
			config: Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml")
		);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		VerifyOutputSet("should-generate", "false");
		A.CallTo(() => _mockCore.SetOutputAsync("products", A<string>._)).MustNotHaveHappened();
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>.That.Contains("@Product:ECH"))).MustHaveHappened();
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>.That.Contains("cloud-hosted"))).MustHaveHappened();
		A.CallTo(() => _mockCore.SetOutputAsync("label-table", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_SingleProductConfigured_WithoutLabel_AutoAssignsProduct()
	{
		var singleProductConfig =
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
			  products:
			    kibana: "@Product:Kibana"
			""";
		await WriteMinimalConfig(content: singleProductConfig);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:feature"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("products", "kibana");
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_SingleProductConfigured_WithMultipleLabelAliases_AutoAssignsProduct()
	{
		// Multi-label aliasing for the same product is still a single-product config — should
		// not require any explicit label on the PR.
		var configWithAliases =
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
			  products:
			    kibana:
			      - "@Product:Kibana"
			      - "@kibana"
			""";
		await WriteMinimalConfig(content: configWithAliases);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:feature"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("products", "kibana");
		A.CallTo(() => _mockCore.SetOutputAsync("product-label-table", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_WithoutProductLabels_WithDefaultProducts_ReturnsProceed()
	{
		var configWithDefaults =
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
			  products:
			    cloud-hosted: "@Product:ECH"
			    cloud-serverless: "@Product:ESS"
			products:
			  default:
			    - product: cloud-hosted
			      lifecycle: ga
			""";
		await WriteMinimalConfig(content: configWithDefaults);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:feature"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("should-generate", "true");
	}

	[Test]
	public async Task EvaluatePr_ShortReleaseNote_UsesPrTitleAndDescription()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prTitle: "Some PR title", prBody: "Release Notes: Added new search API endpoint");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Some PR title");
		VerifyOutputSet("description", "Added new search API endpoint");
	}

	[Test]
	public async Task EvaluatePr_LongReleaseNote_UsedAsDescription_PrTitleAsTitle()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var longNote = new string('x', 130);
		var args = DefaultArgs(prTitle: "Some PR title", prBody: $"Release Notes: {longNote}");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Some PR title");
		VerifyOutputSet("description", longNote);
	}

	[Test]
	public async Task EvaluatePr_NoReleaseNote_FallsBackToPrTitle()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prTitle: "Fix something", prBody: "This PR fixes a bug in the search API.");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Fix something");
		A.CallTo(() => _mockCore.SetOutputAsync("description", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_NullBody_FallsBackToPrTitle()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prTitle: "Fix something", prBody: null);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Fix something");
	}

	[Test]
	public async Task EvaluatePr_ExtractionDisabled_IgnoresReleaseNote()
	{
		var configWithExtractionDisabled =
			"""
			extract:
			  release_notes: false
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
		await WriteMinimalConfig(content: configWithExtractionDisabled);
		var service = CreateService();
		var args = DefaultArgs(prTitle: "Original PR title", prBody: "Release Notes: Should be ignored");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Original PR title");
	}

	[Test]
	public async Task EvaluatePr_ReleaseNoteHeader_ExtractedAsDescription_PrTitleAsTitle()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(
			prTitle: "Some PR title",
			prBody: """
				## Description
				This PR adds a new feature.

				## Release Note
				New aggregation pipeline support
				"""
		);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("title", "Some PR title");
		VerifyOutputSet("description", "New aggregation pipeline support");
	}

	// --- Gate: native error emission for no-label / no-title ---

	[Test]
	public async Task EvaluatePr_NoTitle_EmitsErrorAndReturnsFalse()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prTitle: "");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-title");
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error && d.Message.Contains("no title", StringComparison.OrdinalIgnoreCase));
	}

	[Test]
	public async Task EvaluatePr_NoTypeLabel_EmitsErrorAndReturnsFalse()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["unrelated-label"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error && d.Message.Contains("label", StringComparison.OrdinalIgnoreCase));
	}

	[Test]
	public async Task EvaluatePr_NoProductLabel_EmitsErrorAndReturnsFalse()
	{
		await WriteMinimalConfig(Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml"), ConfigWithProducts);
		var service = CreateService();
		var args = DefaultArgs(
			prLabels: ["type:feature"],
			config: Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml")
		);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error && d.Message.Contains("label", StringComparison.OrdinalIgnoreCase));
	}

	[Test]
	public async Task EvaluatePr_Success_DoesNotEmitErrors()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Diagnostics.Should().BeEmpty();
	}

	// --- CollectExcludeLabels unit tests ---

	[Test]
	public void CollectExcludeLabels_Null_ReturnsNull() => ChangelogPrEvaluationService.CollectExcludeLabels(null).Should().BeNull();

	[Test]
	public void CollectExcludeLabels_NoLabels_ReturnsNull() =>
		ChangelogPrEvaluationService.CollectExcludeLabels(new CreateRules()).Should().BeNull();

	[Test]
	public void CollectExcludeLabels_GlobalExcludeLabels_ReturnsCommaSeparated()
	{
		var rules = new CreateRules { Mode = FieldMode.Exclude, Labels = [">non-issue", ">test"] };

		var result = ChangelogPrEvaluationService.CollectExcludeLabels(rules);

		result.Should().NotBeNull();
		result.Split(',').Should().BeEquivalentTo([">non-issue", ">test"]);
	}

	[Test]
	public void CollectExcludeLabels_IncludeMode_ReturnsNull()
	{
		var rules = new CreateRules { Mode = FieldMode.Include, Labels = [">non-issue"] };

		ChangelogPrEvaluationService.CollectExcludeLabels(rules).Should().BeNull();
	}

	[Test]
	public void CollectExcludeLabels_PerProductExcludeOnly_ReturnsLabels()
	{
		var rules = new CreateRules
		{
			ByProduct = new Dictionary<string, CreateRules>
			{
				["cloud-hosted"] = new() { Mode = FieldMode.Exclude, Labels = [">skip-ech"] },
				["cloud-serverless"] = new() { Mode = FieldMode.Exclude, Labels = [">skip-ess"] }
			}
		};

		var result = ChangelogPrEvaluationService.CollectExcludeLabels(rules);

		result.Should().NotBeNull();
		result.Split(',').Should().BeEquivalentTo([">skip-ech", ">skip-ess"]);
	}

	[Test]
	public void CollectExcludeLabels_GlobalAndPerProduct_MergesUniqueLabels()
	{
		var rules = new CreateRules
		{
			Mode = FieldMode.Exclude,
			Labels = [">skip-all", ">shared"],
			ByProduct = new Dictionary<string, CreateRules>
			{
				["cloud-hosted"] = new() { Mode = FieldMode.Exclude, Labels = [">shared", ">skip-ech"] }
			}
		};

		var result = ChangelogPrEvaluationService.CollectExcludeLabels(rules);

		result.Should().NotBeNull();
		result.Split(',').Should().BeEquivalentTo([">skip-all", ">shared", ">skip-ech"]);
	}

	[Test]
	public void CollectExcludeLabels_PerProductIncludeMode_IgnoresIncludeProducts()
	{
		var rules = new CreateRules
		{
			Mode = FieldMode.Exclude,
			Labels = [">global"],
			ByProduct = new Dictionary<string, CreateRules>
			{
				["cloud-hosted"] = new() { Mode = FieldMode.Include, Labels = [">include-only"] }
			}
		};

		var result = ChangelogPrEvaluationService.CollectExcludeLabels(rules);

		result.Should().NotBeNull();
		result.Split(',').Should().BeEquivalentTo([">global"]);
	}

	// --- skip-labels output integration tests ---

	private const string ConfigWithExcludeRules =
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
		rules:
		  create:
		    exclude: ">non-issue, >test"
		""";

	[Test]
	public async Task EvaluatePr_WithExcludeRules_AllBlocked_OutputsSkipLabels()
	{
		await WriteMinimalConfig(content: ConfigWithExcludeRules);
		var service = CreateService();
		var args = DefaultArgs(prLabels: [">non-issue"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "skipped");
		A.CallTo(() => _mockCore.SetOutputAsync("skip-labels", A<string>.That.Contains(">non-issue"))).MustHaveHappened();
		A.CallTo(() => _mockCore.SetOutputAsync("skip-labels", A<string>.That.Contains(">test"))).MustHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_WithExcludeRules_NoLabel_OutputsSkipLabels()
	{
		await WriteMinimalConfig(content: ConfigWithExcludeRules);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["unrelated-label"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		A.CallTo(() => _mockCore.SetOutputAsync("skip-labels", A<string>.That.Contains(">non-issue"))).MustHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_WithoutExcludeRules_DoesNotOutputSkipLabels()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs();

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		A.CallTo(() => _mockCore.SetOutputAsync("skip-labels", A<string>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task EvaluatePr_HappyPath_WithExcludeRules_DoesNotOutputSkipLabels()
	{
		await WriteMinimalConfig(content: ConfigWithExcludeRules);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:feature"]);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
		A.CallTo(() => _mockCore.SetOutputAsync("skip-labels", A<string>._)).MustNotHaveHappened();
	}

	private const string ImpactActionBody =
		"""
		## Release note
		Removes a parameter.

		## Impact
		Callers that pass it get a 400.

		## Action
		Stop sending it.
		""";

	[Test]
	public async Task EvaluatePr_RequireImpactAction_BreakingWithoutSections_FailsWithMissingImpactAction()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: "## What\nSomething.") with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
		VerifyOutputSet("status", "missing-impact-action");
		VerifyOutputSet("should-generate", "false");
	}

	[Test]
	public async Task EvaluatePr_RequireImpactAction_OnlyImpactPresent_ErrorNamesAction()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: "## Impact\nUsers are affected.") with { RequireImpactAction = true };

		_ = await service.EvaluatePr(Collector, args, CancellationToken.None);

		Collector.Errors.Should().Be(1);
		Collector.Diagnostics.Should().Contain(d => d.Message.Contains("`## Action`") && !d.Message.Contains("`## Impact`"));
		VerifyOutputSet("status", "missing-impact-action");
	}

	[Test]
	public async Task EvaluatePr_RequireImpactAction_BreakingWithSections_ProceedsAndSetsOutputs()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: ImpactActionBody) with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("impact", "Callers that pass it get a 400.");
		VerifyOutputSet("action", "Stop sending it.");
	}

	[Test]
	public async Task EvaluatePr_RequireImpactAction_NonBreakingWithoutSections_Proceeds()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:feature"], prBody: "Just a feature.") with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "proceed");
	}

	[Test]
	public async Task EvaluatePr_BreakingWithoutSections_GateOff_Proceeds()
	{
		await WriteMinimalConfig();
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: "## What\nSomething.");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "proceed");
	}

	private async Task WriteHumanEntry(string type, string? impact = null, string? action = null, bool humanAuthor = true)
	{
		var yaml = $"type: {type}\ntitle: Remove simulate\nprs:\n  - \"42\"\nproducts:\n  - product: elasticsearch\n";
		if (impact != null)
			yaml += $"impact: {impact}\n";
		if (action != null)
			yaml += $"action: {action}\n";

		FileSystem.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog"));
		await FileSystem.File.WriteAllTextAsync(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog/42.yaml"),
			yaml,
			TestContext.Current!.Execution.CancellationToken
		);
		if (!humanAuthor)
			return;

		A.CallTo(
			() => _mockGitHub.FetchLastFileCommitAuthorAsync(
				"elastic",
				"test-repo",
				"docs/changelog/42.yaml",
				"feature/test",
				A<CancellationToken>._
			)
		).Returns("human-user");
	}

	[Test]
	public async Task EvaluatePr_BreakingEntry_BodyMatchesFileExactly_NoConflict()
	{
		await WriteHumanEntry("breaking-change", impact: "Callers that pass it get a 400.", action: "Stop sending it.");
		var service = CreateService();
		var args = DefaultArgs(prBody: ImpactActionBody) with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "manually-edited");
	}

	[Test]
	public async Task EvaluatePr_BreakingEntry_BodySectionMissingFromFile_FailsWithConflict()
	{
		await WriteHumanEntry("breaking-change", impact: "Callers that pass it get a 400.");
		var service = CreateService();

		var result = await service.EvaluatePr(Collector, DefaultArgs(prBody: ImpactActionBody), CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "conflicting-impact-action");
	}

	[Test]
	public async Task EvaluatePr_UnreadableEntryFile_FailsNamingTheFileAndTheReason()
	{
		await WriteMinimalConfig();
		FileSystem.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog"));
		await FileSystem.File.WriteAllTextAsync(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog/42.yaml"),
			"type: [unclosed\ntitle: {",
			TestContext.Current!.Execution.CancellationToken
		);
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: ImpactActionBody) with { RequireImpactAction = true };

		var result = await CreateService().EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		var error = Collector.Diagnostics.Should().ContainSingle().Which;
		error.Severity.Should().Be(Severity.Error);
		error.File.Should().Be("docs/changelog/42.yaml");
		error.Message.Should().Contain("could not be read").And.Contain("Fix the file so it is valid YAML");
		VerifyOutputSet("status", "unreadable-entry");
		VerifyOutputSet("should-generate", "false");
	}

	[Test]
	public async Task EvaluatePr_UnreadableEntryFile_OnCi_RecordsTheFindingForTheComment()
	{
		await WriteMinimalConfig();
		FileSystem.Directory.CreateDirectory(Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog"));
		await FileSystem.File.WriteAllTextAsync(
			Path.Join(Paths.WorkingDirectoryRoot.FullName, "docs/changelog/42.yaml"),
			"type: [unclosed\ntitle: {",
			TestContext.Current!.Execution.CancellationToken
		);
		var env = A.Fake<IEnvironmentVariables>();
		A.CallTo(() => env.IsRunningOnCI).Returns(true);
		var service = new ChangelogPrEvaluationService(
			LoggerFactory,
			ConfigurationContext,
			_mockGitHub,
			_mockCore,
			RunnerTempFileSystem,
			env
		);

		var result = await service.EvaluatePr(Collector, DefaultArgs(prLabels: ["type:breaking"]), CancellationToken.None);

		result.Should().BeFalse();
		var path = Path.Join(
			Paths.WorkingDirectoryRoot.FullName,
			GithubDecisionMetadataWriter.ArtifactDir,
			GithubDecisionMetadataWriter.MetadataFilename
		);
		var stored = (await new GithubDecisionMetadataWriter(LoggerFactory, RunnerTempFileSystem).ReadAsync(
			path,
			CancellationToken.None
		)).ValueOrNull();
		stored.Should().NotBeNull();
		stored.Status.Should().Be("unreadable-entry");
		stored.ChangelogFilename.Should().Be("42.yaml");
		stored.EntryFindings.Should().ContainSingle().Which.File.Should().Be("docs/changelog/42.yaml");
	}

	[Test]
	public async Task EvaluatePr_BotAuthoredBreakingEntry_MatchingBody_Proceeds()
	{
		await WriteMinimalConfig();
		await WriteHumanEntry("breaking-change", impact: "Callers that pass it get a 400.", action: "Stop sending it.", humanAuthor: false);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: ImpactActionBody) with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "proceed");
	}

	[Test]
	public async Task EvaluatePr_BotAuthoredBreakingEntry_DifferentBody_FailsWithConflict()
	{
		await WriteMinimalConfig();
		await WriteHumanEntry("breaking-change", impact: "Old impact.", action: "Stop sending it.", humanAuthor: false);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: ImpactActionBody);

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "conflicting-impact-action");
	}

	[Test]
	public async Task EvaluatePr_HumanBreakingEntry_BodyAlsoHasSections_FailsWithConflict()
	{
		await WriteHumanEntry("breaking-change", impact: "Callers break.", action: "Upgrade.");
		var service = CreateService();

		var result = await service.EvaluatePr(Collector, DefaultArgs(prBody: ImpactActionBody), CancellationToken.None);

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
		VerifyOutputSet("status", "conflicting-impact-action");
	}

	[Test]
	public async Task EvaluatePr_HumanBreakingEntry_ConflictAppliesWithoutTheGateFlag()
	{
		await WriteHumanEntry("breaking-change", impact: "Callers break.", action: "Upgrade.");
		var service = CreateService();
		var args = DefaultArgs(prBody: "## Impact\nRepeated here.");

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		VerifyOutputSet("status", "conflicting-impact-action");
	}

	[Test]
	public async Task EvaluatePr_HumanBreakingEntry_MissingFieldsWithGate_FailsWithMissingImpactAction()
	{
		await WriteHumanEntry("breaking-change", impact: "Callers break.");
		var service = CreateService();
		var args = DefaultArgs(prBody: "Nothing relevant.") with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeFalse();
		Collector.Diagnostics.Should().Contain(d => d.Message.Contains("`action:`") && !d.Message.Contains("`impact:`"));
		VerifyOutputSet("status", "missing-impact-action");
	}

	[Test]
	public async Task EvaluatePr_HumanBreakingEntry_MissingFieldsWithoutGate_StaysManuallyEdited()
	{
		await WriteHumanEntry("breaking-change");
		var service = CreateService();

		var result = await service.EvaluatePr(Collector, DefaultArgs(prBody: "Nothing relevant."), CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "manually-edited");
	}

	[Test]
	public async Task EvaluatePr_HumanBreakingEntry_CompleteWithGate_StaysManuallyEdited()
	{
		await WriteHumanEntry("breaking-change", impact: "Callers break.", action: "Upgrade.");
		var service = CreateService();
		var args = DefaultArgs(prBody: "Nothing relevant.") with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "manually-edited");
	}

	[Test]
	public async Task EvaluatePr_HumanNonBreakingEntry_BodySections_NoConflict()
	{
		await WriteHumanEntry("feature");
		var service = CreateService();

		var result = await service.EvaluatePr(Collector, DefaultArgs(prBody: ImpactActionBody), CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "manually-edited");
	}

	[Test]
	public async Task EvaluatePr_BotAuthoredBreakingEntry_BodyHasNoSections_FileValuesGoToEntryOutputs()
	{
		await WriteMinimalConfig();
		await WriteHumanEntry("breaking-change", impact: "File impact.", action: "File action.", humanAuthor: false);
		var service = CreateService();
		var args = DefaultArgs(prLabels: ["type:breaking"], prBody: "Nothing relevant.") with { RequireImpactAction = true };

		var result = await service.EvaluatePr(Collector, args, CancellationToken.None);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		VerifyOutputSet("status", "proceed");
		VerifyOutputSet("entry-impact", "File impact.");
		A.CallTo(() => _mockCore.SetOutputAsync("impact", A<string>._)).MustNotHaveHappened();
		VerifyOutputSet("entry-action", "File action.");
	}

	private const string ConfigWithRequiredAreas =
		"""
		pivot:
		  required: [areas]
		  types:
		    feature: "type:feature"
		    bug-fix: "type:bug"
		    breaking-change: "type:breaking"
		    enhancement: ">enhancement"
		    deprecation:
		    docs:
		    known-issue:
		    other:
		    regression:
		    security:
		  areas:
		    Search: ":Search"
		""";

	[Test]
	public async Task EvaluatePr_RequiredAreaMissing_ReturnsNoLabelAndOutputsAreaLabelTable()
	{
		var configPath = Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml");
		await WriteMinimalConfig(configPath, ConfigWithRequiredAreas);

		var result = await CreateService().EvaluatePr(
			Collector,
			DefaultArgs(prLabels: ["type:feature"], config: configPath),
			CancellationToken.None
		);

		result.Should().BeFalse();
		VerifyOutputSet("status", "no-label");
		A.CallTo(() => _mockCore.SetOutputAsync("area-label-table", A<string>.That.Contains(":Search"))).MustHaveHappened();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("No matching area label found"));
	}

	[Test]
	public async Task EvaluatePr_RequiredAreaPresent_Proceeds()
	{
		var configPath = Path.Join(Paths.WorkingDirectoryRoot.FullName, "config", "changelog.yml");
		await WriteMinimalConfig(configPath, ConfigWithRequiredAreas);

		var result = await CreateService().EvaluatePr(
			Collector,
			DefaultArgs(prLabels: ["type:feature", ":Search"], config: configPath),
			CancellationToken.None
		);

		result.Should().BeTrue();
		VerifyOutputSet("status", "proceed");
	}
}
