// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Rendering;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs.Render;

public class BundleValidationTests() : RenderChangelogTestBase()
{
	// language=yaml
	private const string BundleHeader = """
		products:
		  - product: elasticsearch
		    target: 9.2.0
		""";

	// language=yaml
	private const string ChangelogFeature1 =
		"""
		title: Feature one
		type: feature
		products:
		  - product: elasticsearch
		    target: 9.2.0
		prs:
		- "101"
		""";

	// language=yaml
	private const string ChangelogFeature2 =
		"""
		title: Feature two
		type: enhancement
		products:
		  - product: elasticsearch
		    target: 9.2.0
		prs:
		- "102"
		""";

	// language=yaml
	private const string ChangelogFeature3 =
		"""
		title: Feature three
		type: bug-fix
		products:
		  - product: elasticsearch
		    target: 9.2.0
		prs:
		- "103"
		""";

	[Test]
	public async Task MultipleAmendFiles_AllEntriesMergedAndRendered()
	{
		// Arrange — main bundle with 1 entry + 2 amend files with 1 entry each
		var bundleDir = CreateBundleDir();

		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		await WriteBundleAsync(bundleFile, CreateResolvedBundleContent(BundleHeader, ("1000000001-feature.yaml", ChangelogFeature1)));

		var amend1 = FileSystem.Path.Join(bundleDir, "bundle.amend-1.yaml");
		await WriteBundleAsync(amend1, CreateResolvedBundleContent(BundleHeader, ("1000000002-enhancement.yaml", ChangelogFeature2)));

		var amend2 = FileSystem.Path.Join(bundleDir, "bundle.amend-2.yaml");
		await WriteBundleAsync(amend2, CreateResolvedBundleContent(BundleHeader, ("1000000003-bugfix.yaml", ChangelogFeature3)));

		var input = CreateRenderInput(bundleFile);

		// Act
		var result = await Service.RenderChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector.Warnings.Should().Be(0);

		// Verify all 3 entries were rendered
		var outputDir = input.Output ?? throw new InvalidOperationException("Output must be set");
		MockFileSystemDump
			.ToText(FileSystem, outputDir)
			.Should()
			.MatchInlineSnapshot(
				"""
			=== 9.2.0/breaking-changes.md ===
			## 9.2.0 [elastic-9.2.0-breaking-changes]
			_There are no breaking changes associated with this release._
			=== 9.2.0/deprecations.md ===
			## 9.2.0 [elastic-9.2.0-deprecations]
			_There are no deprecations associated with this release._
			=== 9.2.0/index.md ===
			## 9.2.0 [elastic-release-notes-9.2.0]
			### Features and enhancements [elastic-9.2.0-features-enhancements]
			* Feature one. [#101](https://github.com/elastic/elastic/pull/101)
			* Feature two. [#102](https://github.com/elastic/elastic/pull/102)

			### Fixes [elastic-9.2.0-fixes]
			* Feature three. [#103](https://github.com/elastic/elastic/pull/103)
			=== 9.2.0/known-issues.md ===
			## 9.2.0 [elastic-9.2.0-known-issues]
			_There are no known issues associated with this release._
			"""
			);
	}

	[Test]
	public async Task AmendFileEntry_StaleProvenanceChecksum_NoWarning()
	{
		// Arrange — the file block is provenance only: a checksum that no longer
		// matches the entry content must not produce a warning at render time
		var bundleDir = CreateBundleDir();

		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		await WriteBundleAsync(bundleFile, CreateResolvedBundleContent(BundleHeader, ("1000000001-feature.yaml", ChangelogFeature1)));

		var amend1 = FileSystem.Path.Join(bundleDir, "bundle.amend-1.yaml");
		// language=yaml
		var amendContent =
			"""
			products: []
			entries:
			  - file:
			      name: 1000000002-enhancement.yaml
			      checksum: 0000000000000000000000000000000000000000
			    type: enhancement
			    title: Feature two
			    products:
			      - product: elasticsearch
			        target: 9.2.0
			    prs:
			    - "102"
			""";
		await FileSystem.File.WriteAllTextAsync(amend1, amendContent, TestContext.Current!.Execution.CancellationToken);

		var input = CreateRenderInput(bundleFile);

		// Act
		var result = await Service.RenderChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector.Warnings.Should().Be(0, "provenance checksums are not verified at render time");

		var outputDir = input.Output ?? throw new InvalidOperationException("Output must be set");
		MockFileSystemDump
			.ToText(FileSystem, outputDir)
			.Should()
			.MatchInlineSnapshot(
				"""
			=== 9.2.0/breaking-changes.md ===
			## 9.2.0 [elastic-9.2.0-breaking-changes]
			_There are no breaking changes associated with this release._
			=== 9.2.0/deprecations.md ===
			## 9.2.0 [elastic-9.2.0-deprecations]
			_There are no deprecations associated with this release._
			=== 9.2.0/index.md ===
			## 9.2.0 [elastic-release-notes-9.2.0]
			### Features and enhancements [elastic-9.2.0-features-enhancements]
			* Feature one. [#101](https://github.com/elastic/elastic/pull/101)
			* Feature two. [#102](https://github.com/elastic/elastic/pull/102)
			=== 9.2.0/known-issues.md ===
			## 9.2.0 [elastic-9.2.0-known-issues]
			_There are no known issues associated with this release._
			"""
			);
	}

	[Test]
	public async Task AmendFileEntry_WithInlineContent_MergedAndRendered()
	{
		// Arrange — amend entry carries inline content without any file provenance
		var bundleDir = CreateBundleDir();

		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		await WriteBundleAsync(bundleFile, CreateResolvedBundleContent(BundleHeader, ("1000000001-feature.yaml", ChangelogFeature1)));

		var amend1 = FileSystem.Path.Join(bundleDir, "bundle.amend-1.yaml");
		// language=yaml
		var amendContent =
			"""
			products: []
			entries:
			  - type: feature
			    title: Resolved amend feature
			    products:
			      - product: elasticsearch
			        target: 9.2.0
			    prs:
			    - "200"
			""";
		await FileSystem.File.WriteAllTextAsync(amend1, amendContent, TestContext.Current!.Execution.CancellationToken);

		var input = CreateRenderInput(bundleFile);

		// Act
		var result = await Service.RenderChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector.Warnings.Should().Be(0);

		var outputDir = input.Output ?? throw new InvalidOperationException("Output must be set");
		MockFileSystemDump
			.ToText(FileSystem, outputDir)
			.Should()
			.MatchInlineSnapshot(
				"""
			=== 9.2.0/breaking-changes.md ===
			## 9.2.0 [elastic-9.2.0-breaking-changes]
			_There are no breaking changes associated with this release._
			=== 9.2.0/deprecations.md ===
			## 9.2.0 [elastic-9.2.0-deprecations]
			_There are no deprecations associated with this release._
			=== 9.2.0/index.md ===
			## 9.2.0 [elastic-release-notes-9.2.0]
			### Features and enhancements [elastic-9.2.0-features-enhancements]
			* Feature one. [#101](https://github.com/elastic/elastic/pull/101)
			* Resolved amend feature. [#200](https://github.com/elastic/elastic/pull/200)
			=== 9.2.0/known-issues.md ===
			## 9.2.0 [elastic-9.2.0-known-issues]
			_There are no known issues associated with this release._
			"""
			);
	}

	[Test]
	public async Task ExcludeAmendFile_OmitsEntryFromRenderedOutput()
	{
		var bundleDir = CreateBundleDir();

		var file2 = "1000000002-enhancement.yaml";
		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		await WriteBundleAsync(
			bundleFile,
			CreateResolvedBundleContent(BundleHeader, ("1000000001-feature.yaml", ChangelogFeature1), (file2, ChangelogFeature2))
		);

		var amend1 = FileSystem.Path.Join(bundleDir, "bundle.amend-1.yaml");
		await FileSystem.File.WriteAllTextAsync(
			amend1,
			// language=yaml
			$"""
			exclude-entries:
			  - file:
			      name: {file2}
			      checksum: {ComputeSha1(ChangelogFeature2)}
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var input = CreateRenderInput(bundleFile);

		var result = await Service.RenderChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var outputDir = input.Output ?? throw new InvalidOperationException("Output must be set");
		MockFileSystemDump
			.ToText(FileSystem, outputDir)
			.Should()
			.MatchInlineSnapshot(
				"""
			=== 9.2.0/breaking-changes.md ===
			## 9.2.0 [elastic-9.2.0-breaking-changes]
			_There are no breaking changes associated with this release._
			=== 9.2.0/deprecations.md ===
			## 9.2.0 [elastic-9.2.0-deprecations]
			_There are no deprecations associated with this release._
			=== 9.2.0/index.md ===
			## 9.2.0 [elastic-release-notes-9.2.0]
			### Features and enhancements [elastic-9.2.0-features-enhancements]
			* Feature one. [#101](https://github.com/elastic/elastic/pull/101)
			=== 9.2.0/known-issues.md ===
			## 9.2.0 [elastic-9.2.0-known-issues]
			_There are no known issues associated with this release._
			"""
			);
	}

	[Test]
	public async Task AmendDescription_ReplacesParentIntro_NotesSidecarDoesNot()
	{
		// Arrange — the numbered amend replaces the intro; the scrubber-owned .amend-notes never does
		var bundleDir = CreateBundleDir();

		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		// language=yaml
		var parentHeader =
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			description: Original intro.
			""";
		await WriteBundleAsync(bundleFile, CreateResolvedBundleContent(parentHeader, ("1000000001-feature.yaml", ChangelogFeature1)));

		// language=yaml
		const string numberedAmend =
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			description: Amended intro.
			""";
		await WriteBundleAsync(FileSystem.Path.Join(bundleDir, "bundle.amend-1.yaml"), numberedAmend);

		// The sidecar carries an entry, so the test also proves its entries are merged while its intro is ignored
		// language=yaml
		const string notesHeader =
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			description: Notes sidecar intro that must be ignored.
			""";
		await WriteBundleAsync(
			FileSystem.Path.Join(bundleDir, "bundle.amend-notes.yaml"),
			CreateResolvedBundleContent(notesHeader, ("1000000002-enhancement.yaml", ChangelogFeature2))
		);

		var input = CreateRenderInput(bundleFile);

		// Act
		var result = await Service.RenderChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var outputDir = input.Output ?? throw new InvalidOperationException("Output must be set");
		FileSystem
			.File
			.ReadAllText(FileSystem.Path.Join(outputDir, "9.2.0", "index.md"))
			.Should()
			.MatchInlineSnapshot(
				"""
				## 9.2.0 [elastic-release-notes-9.2.0]

				Amended intro.
				### Features and enhancements [elastic-9.2.0-features-enhancements]
				* Feature one. [#101](https://github.com/elastic/elastic/pull/101)
				* Feature two. [#102](https://github.com/elastic/elastic/pull/102)
				"""
			);
	}

	[Test]
	public async Task NonAmendSibling_WithAmendPrefix_IsNotMerged()
	{
		// Arrange — bundle.amend-draft.yaml is not an {N} or notes sidecar, so it must stay out of the merge
		var bundleDir = CreateBundleDir();

		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		await WriteBundleAsync(bundleFile, CreateResolvedBundleContent(BundleHeader, ("1000000001-feature.yaml", ChangelogFeature1)));
		await WriteBundleAsync(
			FileSystem.Path.Join(bundleDir, "bundle.amend-draft.yaml"),
			CreateResolvedBundleContent(BundleHeader, ("1000000002-enhancement.yaml", ChangelogFeature2))
		);
		// A numbered sidecar of bundle.amend-draft.yaml matches the glob for bundle.yaml but belongs to another bundle
		await WriteBundleAsync(
			FileSystem.Path.Join(bundleDir, "bundle.amend-draft.amend-1.yaml"),
			CreateResolvedBundleContent(BundleHeader, ("1000000003-bugfix.yaml", ChangelogFeature3))
		);

		var input = CreateRenderInput(bundleFile);

		// Act
		var result = await Service.RenderChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);

		var outputDir = input.Output ?? throw new InvalidOperationException("Output must be set");
		var index = FileSystem.File.ReadAllText(FileSystem.Path.Join(outputDir, "9.2.0", "index.md"));
		index.Should().Contain("Feature one").And.NotContain("Feature two").And.NotContain("Feature three");
	}

	[Test]
	public async Task AmendedBundle_KeepsParentMetadata()
	{
		// Arrange — git_ref and release-date are not rendered, so assert them on the validated bundle itself
		var bundleDir = CreateBundleDir();

		var bundleFile = FileSystem.Path.Join(bundleDir, "bundle.yaml");
		// language=yaml
		const string parentHeader =
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			git_ref: abc123def456
			release-date: 2026-01-15
			""";
		await WriteBundleAsync(bundleFile, CreateResolvedBundleContent(parentHeader, ("1000000001-feature.yaml", ChangelogFeature1)));
		await WriteBundleAsync(
			FileSystem.Path.Join(bundleDir, "bundle.amend-1.yaml"),
			CreateResolvedBundleContent(BundleHeader, ("1000000002-enhancement.yaml", ChangelogFeature2))
		);

		// Act
		var result = await new BundleValidationService(LoggerFactory, FileSystem).ValidateBundlesAsync(
			Collector,
			[new BundleInput { BundleFile = bundleFile }],
			TestContext.Current!.Execution.CancellationToken
		);

		// Assert
		result.IsValid.Should().BeTrue();
		var merged = result.Bundles.Should().ContainSingle().Which.Data;
		merged.Entries.Should().HaveCount(2);
		merged.GitRef.Should().Be("abc123def456");
		merged.ReleaseDate.Should().Be(new DateOnly(2026, 1, 15));
	}

	[Test]
	public async Task TwoBundles_OneIntroFromAmend_SkipsBothIntrosWithWarning()
	{
		// Arrange — the release has a single intro slot, so a numbered amend's intro competes with the other bundle's intro
		// exactly as it would if it were written in its parent. Both are skipped, with a warning.
		var bundleDir = CreateBundleDir();

		var firstBundle = FileSystem.Path.Join(bundleDir, "first.yaml");
		// language=yaml
		const string firstHeader =
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			description: Intro of the first bundle.
			""";
		await WriteBundleAsync(firstBundle, CreateResolvedBundleContent(firstHeader, ("1000000001-feature.yaml", ChangelogFeature1)));

		var secondBundle = FileSystem.Path.Join(bundleDir, "second.yaml");
		await WriteBundleAsync(secondBundle, CreateResolvedBundleContent(BundleHeader, ("1000000002-enhancement.yaml", ChangelogFeature2)));
		// language=yaml
		const string amendIntro =
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			description: Intro set by an amend of the second bundle.
			""";
		await WriteBundleAsync(FileSystem.Path.Join(bundleDir, "second.amend-1.yaml"), amendIntro);

		var input = new RenderChangelogsArguments
		{
			Bundles = [new BundleInput { BundleFile = firstBundle }, new BundleInput { BundleFile = secondBundle }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString()),
			Title = "9.2.0"
		};

		// Act
		var result = await Service.RenderChangelogs(Collector, input, TestContext.Current!.Execution.CancellationToken);

		// Assert
		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"warning  Multiple bundles contain descriptions (2 found). Multi-bundle description support is not yet implemented. Descriptions will be skipped."
			);
		var index = FileSystem.File.ReadAllText(FileSystem.Path.Join(input.Output, "9.2.0", "index.md"));
		index.Should().Contain("Feature one").And.Contain("Feature two").And.NotContain("Intro");
	}

	private string CreateBundleDir()
	{
		var bundleDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(bundleDir);
		return bundleDir;
	}

	private async Task WriteBundleAsync(string bundlePath, string content) =>
		await FileSystem.File.WriteAllTextAsync(bundlePath, content, TestContext.Current!.Execution.CancellationToken);

	private RenderChangelogsArguments CreateRenderInput(string bundleFile) =>
		new()
		{
			Bundles = [new BundleInput { BundleFile = bundleFile }],
			Output = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString()),
			Title = "9.2.0"
		};
}
