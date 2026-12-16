// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// <c>changelog remove</c> only deletes changelog entry files under the resolved directory.
/// These tests use the in-memory file system only.
/// </summary>
public class ChangelogRemoveGuardTests : ChangelogTestBase
{
	private ChangelogRemoveService Service { get; }
	private readonly string _dir;
	private readonly string _otherDir;

	// language=yaml
	private const string ValidEntry =
		"""
		title: Elasticsearch feature
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    lifecycle: ga
		prs:
		  - https://github.com/elastic/elasticsearch/pull/1001
		""";

	public ChangelogRemoveGuardTests()
	{
		Service = new ChangelogRemoveService(LoggerFactory, FileSystem);
		_dir = MakeDir();
		_otherDir = MakeDir();
	}

	private string MakeDir()
	{
		var dir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(dir);
		return dir;
	}

	private string Write(string dir, string relative, string content)
	{
		var path = FileSystem.Path.Join(dir, relative);
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(path)!);
		FileSystem.File.WriteAllText(path, content);
		return path;
	}

	private bool Exists(string dir, string relative) => FileSystem.File.Exists(FileSystem.Path.Join(dir, relative));

	private Task<bool> Run(ChangelogRemoveArguments input) =>
		Service.RemoveChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

	private string Diagnostics() => Collector.Diagnostics.WithoutAmbient().ToSnapshotText();

	// ─── entry shape ────────────────────────────────────────────────────────────────

	[Test]
	public async Task All_InMixedDirectory_DeletesOnlyEntriesAndReportsTheRest()
	{
		_ = Write(_dir, "1001-feature.yaml", ValidEntry);
		_ = Write(_dir, "2001-empty.yaml", "{}");
		_ = Write(_dir, "2002-title-only.yaml", "title: Just a title\n");
		_ = Write(_dir, "2003-description-only.yaml", "description: Just a description\n");
		_ = Write(_dir, "2004-pr-only.yaml", "pr: 2004\n");
		_ = Write(_dir, "2005-bad-type.yaml", "title: A title\ntype: not-a-type\n");

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, All = true });

		result.Should().BeTrue(Diagnostics());
		Exists(_dir, "1001-feature.yaml").Should().BeFalse();
		Exists(_dir, "2001-empty.yaml").Should().BeTrue();
		Exists(_dir, "2002-title-only.yaml").Should().BeTrue();
		Exists(_dir, "2003-description-only.yaml").Should().BeTrue();
		Exists(_dir, "2004-pr-only.yaml").Should().BeTrue();
		Exists(_dir, "2005-bad-type.yaml").Should().BeTrue();
		Diagnostics()
			.Should()
			.MatchInlineSnapshot(
				"""
			error {repo}/Guid_1/2001-empty.yaml Not removed: this file is not a changelog entry (title is missing). An entry needs a title and a known type.
			error {repo}/Guid_1/2002-title-only.yaml Not removed: this file is not a changelog entry (type is missing). An entry needs a title and a known type.
			error {repo}/Guid_1/2003-description-only.yaml Not removed: this file is not a changelog entry (title is missing). An entry needs a title and a known type.
			error {repo}/Guid_1/2004-pr-only.yaml Not removed: this file is not a changelog entry (title is missing). An entry needs a title and a known type.
			error {repo}/Guid_1/2005-bad-type.yaml Not removed: this file is not a changelog entry (type 'not-a-type' is not recognised). An entry needs a title and a known type.
			"""
			);
	}

	[Test]
	public async Task Files_WithNonEntryYaml_ReportsAndKeepsIt()
	{
		var entry = Write(_dir, "1001-feature.yaml", ValidEntry);
		var titleOnly = Write(_dir, "2002-title-only.yaml", "title: Just a title\n");

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [entry, titleOnly] });

		result.Should().BeTrue(Diagnostics());
		Exists(_dir, "1001-feature.yaml").Should().BeFalse();
		Exists(_dir, "2002-title-only.yaml").Should().BeTrue();
		Diagnostics()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/2002-title-only.yaml Not removed: this file is not a changelog entry (type is missing). An entry needs a title and a known type."
			);
	}

	// ─── containment ────────────────────────────────────────────────────────────────

	[Test]
	public async Task Files_OutsideTheDirectory_DeletesNothingAndNamesEveryOffender()
	{
		var inside = Write(_dir, "1001-feature.yaml", ValidEntry);
		var outsideA = Write(_otherDir, "3001-feature.yaml", ValidEntry);
		var outsideB = Write(_otherDir, "3002-feature.yaml", ValidEntry);

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [inside, outsideA, outsideB] });

		result.Should().BeFalse();
		Exists(_dir, "1001-feature.yaml").Should().BeTrue();
		Exists(_otherDir, "3001-feature.yaml").Should().BeTrue();
		Exists(_otherDir, "3002-feature.yaml").Should().BeTrue();
		Collector.Errors.Should().Be(2);
		Collector.Diagnostics.Select(d => d.Message).Should().OnlyContain(m => m!.Contains("is outside the directory"));
	}

	[Test]
	public async Task Files_OutsideTheDirectory_DryRunReportsTheSameErrors()
	{
		var inside = Write(_dir, "1001-feature.yaml", ValidEntry);
		var outside = Write(_otherDir, "3001-feature.yaml", ValidEntry);

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [inside, outside], DryRun = true });

		result.Should().BeFalse();
		Collector.Errors.Should().Be(1);
		Exists(_otherDir, "3001-feature.yaml").Should().BeTrue();
	}

	[Test]
	public async Task Files_WithParentSegmentsLeadingOut_AreOutside()
	{
		var sneaky = FileSystem.Path.Join(_dir, "..", FileSystem.Path.GetFileName(_otherDir), "3001-feature.yaml");
		_ = Write(_otherDir, "3001-feature.yaml", ValidEntry);

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [sneaky] });

		result.Should().BeFalse();
		Exists(_otherDir, "3001-feature.yaml").Should().BeTrue();
		Collector.Diagnostics.Should().ContainSingle(d => d.Message!.Contains("is outside the directory"));
	}

	[Test]
	public async Task Files_InASiblingFolderWithTheSamePrefix_AreOutside()
	{
		var sibling = _dir + "-archive";
		FileSystem.Directory.CreateDirectory(sibling);
		var file = Write(sibling, "1001-feature.yaml", ValidEntry);

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [file] });

		result.Should().BeFalse();
		Exists(sibling, "1001-feature.yaml").Should().BeTrue();
	}

	[Test]
	public async Task Files_InASubdirectory_AreRemoved()
	{
		var nested = Write(_dir, FileSystem.Path.Join("9.3", "1001-feature.yaml"), ValidEntry);

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [nested] });

		result.Should().BeTrue(Diagnostics());
		Collector.Errors.Should().Be(0);
		Exists(_dir, FileSystem.Path.Join("9.3", "1001-feature.yaml")).Should().BeFalse();
	}

	[Test]
	public void Guard_FileBehindALinkOutOfTheDirectory_IsOutside()
	{
		var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
		var root = fs.Path.Join(Paths.WorkingDirectoryRoot.FullName, "entries");
		var elsewhere = fs.Path.Join(Paths.WorkingDirectoryRoot.FullName, "elsewhere");
		fs.Directory.CreateDirectory(root);
		fs.Directory.CreateDirectory(elsewhere);
		fs.File.WriteAllText(fs.Path.Join(elsewhere, "1.yaml"), ValidEntry);
		fs.Directory.CreateSymbolicLink(fs.Path.Join(root, "link"), elsewhere);

		var violations = new ChangelogRemoveGuard(fs).Check([fs.Path.Join(root, "link", "1.yaml")], root, []);

		violations.Should().ContainSingle().Which.Message.Should().Contain("is outside the directory");
	}

	[Test]
	public void Guard_LinkInsideTheDirectoryWhoseTargetPassesThroughAnotherLink_IsOutside()
	{
		var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
		var top = Paths.WorkingDirectoryRoot.FullName;
		var root = fs.Path.Join(top, "entries");
		var elsewhere = fs.Path.Join(top, "elsewhere");
		var detour = fs.Path.Join(root, "detour");
		fs.Directory.CreateDirectory(root);
		fs.Directory.CreateDirectory(elsewhere);
		fs.Directory.CreateDirectory(fs.Path.Join(elsewhere, "sub"));
		fs.File.WriteAllText(fs.Path.Join(elsewhere, "sub", "1.yaml"), ValidEntry);
		fs.Directory.CreateSymbolicLink(detour, elsewhere);
		// "second" targets a path inside the directory by name, but that path runs through "detour".
		fs.Directory.CreateSymbolicLink(fs.Path.Join(root, "second"), fs.Path.Join(detour, "sub"));

		var violations = new ChangelogRemoveGuard(fs).Check([fs.Path.Join(root, "second", "1.yaml")], root, []);

		violations.Should().ContainSingle().Which.Message.Should().Contain("is outside the directory");
	}

	[Test]
	public void Guard_LinkTargetWithParentSegmentAfterALink_IsOutside()
	{
		var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
		var top = Paths.WorkingDirectoryRoot.FullName;
		var root = fs.Path.Join(top, "entries");
		var outside = fs.Path.Join(top, "outside");
		fs.Directory.CreateDirectory(root);
		fs.Directory.CreateDirectory(fs.Path.Join(outside, "sub"));
		fs.Directory.CreateDirectory(fs.Path.Join(outside, "victim"));
		fs.File.WriteAllText(fs.Path.Join(outside, "victim", "1.yaml"), ValidEntry);
		fs.Directory.CreateSymbolicLink(fs.Path.Join(top, "alias"), root);
		fs.Directory.CreateSymbolicLink(fs.Path.Join(root, "detour"), fs.Path.Join(outside, "sub"));
		// The system follows "detour" before "..", so this lands in outside/victim, not entries/victim.
		fs.Directory.CreateSymbolicLink(fs.Path.Join(root, "pick"), fs.Path.Join(top, "alias", "detour", "..", "victim"));

		var violations = new ChangelogRemoveGuard(fs).Check([fs.Path.Join(root, "pick", "1.yaml")], root, []);

		violations.Should().ContainSingle().Which.Message.Should().Contain("is outside the directory");
	}

	[Test]
	public void Guard_LinkOutsideTheDirectoryToAFileInside_IsOutside()
	{
		var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
		var top = Paths.WorkingDirectoryRoot.FullName;
		var root = fs.Path.Join(top, "entries");
		fs.Directory.CreateDirectory(root);
		fs.Directory.CreateDirectory(fs.Path.Join(top, "archive"));
		fs.File.WriteAllText(fs.Path.Join(root, "1.yaml"), ValidEntry);
		fs.File.CreateSymbolicLink(fs.Path.Join(top, "archive", "alias.yaml"), fs.Path.Join(root, "1.yaml"));

		// File.Delete removes the link itself, which lives outside the directory.
		new ChangelogRemoveGuard(fs).Check([fs.Path.Join(top, "archive", "alias.yaml")], root, []).Should().ContainSingle();
	}

	[Test]
	public void Guard_ParentSegmentsAfterALink_AreCollapsedAsTextLikeDelete()
	{
		var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
		var top = Paths.WorkingDirectoryRoot.FullName;
		var root = fs.Path.Join(top, "entries");
		fs.Directory.CreateDirectory(fs.Path.Join(root, "a", "b", "c"));
		fs.File.WriteAllText(fs.Path.Join(root, "x.yaml"), ValidEntry);
		fs.Directory.CreateSymbolicLink(fs.Path.Join(root, "deep"), fs.Path.Join(root, "a", "b", "c"));

		// File.Delete turns this into top/x.yaml; following the link first would read it as entries/x.yaml.
		var sneaky = fs.Path.Join(root, "deep", "..", "..", "..", "x.yaml");

		new ChangelogRemoveGuard(fs).Check([sneaky], root, []).Should().ContainSingle();
	}

	[Test]
	public void Guard_PathInAnotherCase_IsRefusedRatherThanGuessed()
	{
		var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
		var root = fs.Path.Join(Paths.WorkingDirectoryRoot.FullName, "entries");
		fs.Directory.CreateDirectory(root);
		fs.File.WriteAllText(fs.Path.Join(root, "1.yaml"), ValidEntry);
		var upper = fs.Path.Join(Paths.WorkingDirectoryRoot.FullName, "ENTRIES", "1.yaml");

		new ChangelogRemoveGuard(fs).Check([upper], root, []).Should().ContainSingle();
		new ChangelogRemoveGuard(fs).Check([fs.Path.Join(root, "1.yaml")], root, []).Should().BeEmpty();
	}

	// ─── configuration file ─────────────────────────────────────────────────────────

	[Test]
	public async Task Files_NamingChangelogYml_AreRefused()
	{
		var entry = Write(_dir, "1001-feature.yaml", ValidEntry);
		var config = Write(_dir, "changelog.yml", "bundle:\n  directory: .\n");

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [entry, config] });

		result.Should().BeFalse();
		Exists(_dir, "1001-feature.yaml").Should().BeTrue();
		Exists(_dir, "changelog.yml").Should().BeTrue();
		Diagnostics()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/changelog.yml This is the changelog configuration file, not a changelog entry. Nothing was removed."
			);
	}

	[Test]
	public async Task All_InADirectoryHoldingChangelogYml_DeletesNothing()
	{
		_ = Write(_dir, "1001-feature.yaml", ValidEntry);
		_ = Write(_dir, "changelog.yml", "bundle:\n  directory: .\n");

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, All = true });

		result.Should().BeFalse();
		Exists(_dir, "1001-feature.yaml").Should().BeTrue();
		Exists(_dir, "changelog.yml").Should().BeTrue();
	}

	[Test]
	public async Task Files_NamingTheConfigFileGivenByConfig_AreRefused()
	{
		var config = Write(_dir, "my-settings.yml", "bundle:\n  directory: .\n");

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, Files = [config], Config = config });

		result.Should().BeFalse();
		Exists(_dir, "my-settings.yml").Should().BeTrue();
		Collector.Diagnostics.Should().ContainSingle(d => d.Message!.Contains("changelog configuration file"));
	}

	// ─── defaulted directory ────────────────────────────────────────────────────────

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task All_WithoutDirectoryOrConfig_IsAnErrorAndDeletesNothing(bool dryRun)
	{
		var cwd = FileSystem.Directory.GetCurrentDirectory();
		var path = Write(cwd, "1001-feature.yaml", ValidEntry);

		var result = await Run(new ChangelogRemoveArguments { All = true, DryRun = dryRun });

		result.Should().BeFalse();
		FileSystem.File.Exists(path).Should().BeTrue();
		Collector
			.Diagnostics
			.Should()
			.ContainSingle(
				d => d.Severity == Severity.Error && d.Message!.Contains("--directory") && d.Message.Contains(
					"bundle.directory"
				) && d.Message.Contains(cwd)
			);
	}

	[Test]
	public async Task All_WithDirectory_Works()
	{
		var path = Write(_dir, "1001-feature.yaml", ValidEntry);

		var result = await Run(new ChangelogRemoveArguments { Directory = _dir, All = true });

		result.Should().BeTrue(Diagnostics());
		FileSystem.File.Exists(path).Should().BeFalse();
		Collector.Diagnostics.WithoutAmbient().Should().BeEmpty();
	}

	[Test]
	public async Task All_WithBundleDirectoryInTheConfig_Works()
	{
		var path = Write(_dir, "1001-feature.yaml", ValidEntry);
		var config = Write(_otherDir, "changelog.yml", $"bundle:\n  directory: {_dir}\n");
		var service = new ChangelogRemoveService(LoggerFactory, FileSystem, ConfigurationContext);

		var result = await service.RemoveChangelogs(
			Collector,
			new ChangelogRemoveArguments { Config = config, All = true },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue(Diagnostics());
		FileSystem.File.Exists(path).Should().BeFalse();
	}

	[Test]
	public async Task All_WithAConfigWithoutBundleDirectory_IsAnErrorAndDeletesNothing()
	{
		var cwd = FileSystem.Directory.GetCurrentDirectory();
		var path = Write(cwd, "1001-feature.yaml", ValidEntry);
		var config = Write(_otherDir, "changelog.yml", "bundle:\n  repo: elasticsearch\n");
		var service = new ChangelogRemoveService(LoggerFactory, FileSystem, ConfigurationContext);

		var result = await service.RemoveChangelogs(
			Collector,
			new ChangelogRemoveArguments { Config = config, All = true },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		FileSystem.File.Exists(path).Should().BeTrue();
		Collector.Diagnostics.Should().ContainSingle(d => d.Severity == Severity.Error && d.Message!.Contains("bundle.directory"));
	}

	[Test]
	public async Task Products_WithoutDirectory_StillUsesTheCurrentDirectory()
	{
		var cwd = FileSystem.Directory.GetCurrentDirectory();
		var path = Write(cwd, "1001-feature.yaml", ValidEntry);
		var other = Write(cwd, "notes.yaml", "title: not an entry\n");

		var result = await Run(new ChangelogRemoveArguments
		{
			Products = [new ProductArgument { Product = "elasticsearch", Target = "*", Lifecycle = "*" }]
		});

		result.Should().BeTrue(Diagnostics());
		FileSystem.File.Exists(path).Should().BeFalse();
		FileSystem.File.Exists(other).Should().BeTrue();
	}
}
