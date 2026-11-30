// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Changelogs;

public class BundleAmendTests : ChangelogTestBase
{
	private ChangelogBundleAmendService Service { get; }
	private ChangelogBundlingService BundleService { get; }
	private readonly string _changelogDir;

	public BundleAmendTests() : base()
	{
		Service = new(
			LoggerFactory,
			FileSystem,
			bundleFetcher: new CdnChangelogFetcher(
				LoggerFactory,
				FileSystem,
				StubBundleRegistryHandler.Listing("bundle.yaml", "elasticsearch-9.3.0.yaml", "9.3.0.yaml")
			)
		);
		BundleService = new(LoggerFactory, FileSystem);
		_changelogDir = CreateChangelogDir();
	}

	private string CreateChangelogDir()
	{
		var changelogDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(changelogDir);
		return changelogDir;
	}

	/// <summary>
	/// Creates a bundle file (entries have Title/Type inlined with file provenance) and returns the bundle path.
	/// </summary>
	private async Task<string> CreateBundle(CancellationToken ct)
	{
		// language=yaml
		var changelog =
			"""
			title: Existing feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			- "100"
			""";

		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-existing.yaml");
		await FileSystem.File.WriteAllTextAsync(changelogFile, changelog, ct);

		var bundlePath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "bundle.yaml");
		var input = new BundleChangelogsArguments { Directory = _changelogDir, All = true, Output = bundlePath };

		var result = await BundleService.BundleChangelogs(Collector, input, ct);
		result.Should().BeTrue("bundle creation should succeed");

		// Bundles are always resolved: entry content is inlined
		var bundleContent = await FileSystem.File.ReadAllTextAsync(bundlePath, ct);
		bundleContent.Should().Contain("title: Existing feature");

		return bundlePath;
	}

	/// <summary>
	/// Creates a new changelog file to be added via amend, in a separate directory.
	/// Returns the file path.
	/// </summary>
	private async Task<string> CreateNewChangelogFile(CancellationToken ct)
	{
		var newDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(newDir);

		// language=yaml
		var newChangelog =
			"""
			title: New amended feature
			type: enhancement
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			- "200"
			description: A new enhancement added via amend
			""";

		var newFile = FileSystem.Path.Join(newDir, "1755268200-new-feature.yaml");
		await FileSystem.File.WriteAllTextAsync(newFile, newChangelog, ct);
		return newFile;
	}

	[Test]
	public async Task AmendBundle_AddFile_WritesResolvedEntryWithProvenance()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);
		var newFile = await CreateNewChangelogFile(ct);

		// Reset collector for the amend operation
		var amendCollector = new TestDiagnosticsCollector();

		var input = new AmendBundleArguments { BundlePath = bundlePath, AddFiles = [newFile], ForceLocal = true };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeTrue();
		amendCollector.Errors.Should().Be(0);

		// Find the amend file
		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(1);

		var amendContent = await FileSystem.File.ReadAllTextAsync(amendFiles[0], ct);

		// Amend file entries are always resolved (Title/Type inlined) with file provenance kept
		amendContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			entries:
			  - file:
			      name: 1755268200-new-feature.yaml
			      checksum: {sha1}
			    type: enhancement
			    title: New amended feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    description: A new enhancement added via amend
			    prs:
			      - "200"
			"""
		);
	}

	[Test]
	public async Task AmendBundle_RemoveFromParent_CreatesExcludeEntries()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);

		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-existing.yaml");
		var amendCollector = new TestDiagnosticsCollector();

		var input = new AmendBundleArguments { BundlePath = bundlePath, RemoveFiles = [changelogFile], ForceLocal = true };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeTrue();
		amendCollector.Errors.Should().Be(0);

		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(1);

		var amendContent = await FileSystem.File.ReadAllTextAsync(amendFiles[0], ct);
		amendContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			exclude-entries:
			  - file:
			      name: 1755268130-existing.yaml
			      checksum: {sha1}
			"""
		);
	}

	[Test]
	public async Task AmendBundle_RemoveAfterAdd_ExcludesAmendedEntry()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);
		var newFile = await CreateNewChangelogFile(ct);

		var addCollector = new TestDiagnosticsCollector();
		var addInput = new AmendBundleArguments { BundlePath = bundlePath, AddFiles = [newFile], ForceLocal = true };
		(await Service.AmendBundle(addCollector, addInput, ct)).Should().BeTrue();

		var removeCollector = new TestDiagnosticsCollector();
		var removeInput = new AmendBundleArguments { BundlePath = bundlePath, RemoveFiles = [newFile], ForceLocal = true };

		var result = await Service.AmendBundle(removeCollector, removeInput, ct);

		result.Should().BeTrue();
		removeCollector.Errors.Should().Be(0);

		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(2);

		var removeAmendContent = await FileSystem.File.ReadAllTextAsync(amendFiles[1], ct);
		removeAmendContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			exclude-entries:
			  - file:
			      name: 1755268200-new-feature.yaml
			      checksum: {sha1}
			"""
		);
	}

	[Test]
	public async Task AmendBundle_RemoveWithChecksumMismatch_WithoutForce_Fails()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);
		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-existing.yaml");

		await FileSystem.File.WriteAllTextAsync(
			changelogFile,
			"""
			title: Changed title
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.2.0
			prs:
			- "100"
			""",
			ct
		);

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments { BundlePath = bundlePath, RemoveFiles = [changelogFile], ForceLocal = true };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeFalse();
		amendCollector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/Guid_1/1755268130-existing.yaml '1755268130-existing.yaml' is in the 9.2.0 release notes, but its content has changed since. Use --force to remove it by file name anyway."
			);
	}

	[Test]
	public async Task AmendBundle_RemoveAndAdd_InSingleAmendFile()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);
		var removeFile = FileSystem.Path.Join(_changelogDir, "1755268130-existing.yaml");
		var addFile = await CreateNewChangelogFile(ct);

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments
		{
			BundlePath = bundlePath,
			RemoveFiles = [removeFile],
			AddFiles = [addFile],
			ForceLocal = true
		};

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeTrue();
		amendCollector.Errors.Should().Be(0);

		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(1);

		var amendContent = await FileSystem.File.ReadAllTextAsync(amendFiles[0], ct);
		amendContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			entries:
			  - file:
			      name: 1755268200-new-feature.yaml
			      checksum: {sha1}
			    type: enhancement
			    title: New amended feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    description: A new enhancement added via amend
			    prs:
			      - "200"
			exclude-entries:
			  - file:
			      name: 1755268130-existing.yaml
			      checksum: {sha1}
			"""
		);
	}

	/// <summary>
	/// Writes a resolved parent bundle with a complete products block (target, lifecycle, repo, owner)
	/// plus its referenced changelog entry, and returns the bundle path.
	/// </summary>
	private async Task<string> CreateBundleWithFullProducts(CancellationToken ct)
	{
		// language=yaml
		var changelog =
			"""
			title: Existing feature
			type: feature
			products:
			  - product: elasticsearch
			    target: 9.3.0
			prs:
			- "100"
			""";

		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-existing.yaml");
		await FileSystem.File.WriteAllTextAsync(changelogFile, changelog, ct);
		var checksum = ComputeSha1(changelog);

		var bundleDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(bundleDir);
		var bundlePath = FileSystem.Path.Join(bundleDir, "elasticsearch-9.3.0.yaml");
		// language=yaml
		await FileSystem.File.WriteAllTextAsync(
			bundlePath,
			$"""
			products:
			- product: elasticsearch
			  target: 9.3.0
			  lifecycle: ga
			  repo: elasticsearch
			  owner: elastic
			entries:
			- file:
			    name: 1755268130-existing.yaml
			    checksum: {checksum}
			  type: feature
			  title: Existing feature
			  prs:
			  - "100"
			""",
			ct
		);

		return bundlePath;
	}

	[Test]
	public async Task AmendBundle_Add_CopiesParentProductsIntoAmend()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundleWithFullProducts(ct);
		var newFile = await CreateNewChangelogFile(ct);

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments { BundlePath = bundlePath, AddFiles = [newFile], ForceLocal = true };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeTrue();
		amendCollector.Errors.Should().Be(0);

		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(1);

		var amendContent = await FileSystem.File.ReadAllTextAsync(amendFiles[0], ct);
		amendContent.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.3.0
			    lifecycle: ga
			    repo: elasticsearch
			    owner: elastic
			entries:
			  - file:
			      name: 1755268200-new-feature.yaml
			      checksum: {sha1}
			    type: enhancement
			    title: New amended feature
			    products:
			      - product: elasticsearch
			        versions:
			          - 9.2.0
			    description: A new enhancement added via amend
			    prs:
			      - "200"
			"""
		);
	}

	[Test]
	public async Task AmendBundle_Remove_CopiesParentProductsIntoAmend()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundleWithFullProducts(ct);
		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-existing.yaml");

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments { BundlePath = bundlePath, RemoveFiles = [changelogFile], ForceLocal = true };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeTrue();
		amendCollector.Errors.Should().Be(0);

		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(1);

		var amend = ReleaseNotesSerialization.DeserializeBundle(await FileSystem.File.ReadAllTextAsync(amendFiles[0], ct));
		amend.ExcludeEntries.Should().ContainSingle();
		amend.Products.Should().ContainSingle();
		amend.Products[0].Target.Should().Be("9.3.0");
		amend.Products[0].Repo.Should().Be("elasticsearch");
		amend.Products[0].Owner.Should().Be("elastic");
	}

	[Test]
	public async Task AmendBundle_DescriptionOnly_WritesSidecarWithoutEntries()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundleWithFullProducts(ct);

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments { BundlePath = bundlePath, Description = "This release is based on {repo} {version}." };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeTrue();
		amendCollector.Errors.Should().Be(0);

		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(1);

		var amend = ReleaseNotesSerialization.DeserializeBundle(await FileSystem.File.ReadAllTextAsync(amendFiles[0], ct));
		amend.Entries.Should().BeEmpty();
		amend.ExcludeEntries.Should().BeEmpty();
		amend.Description.Should().Be("This release is based on elasticsearch 9.3.0.");
		amend.Products[0].Target.Should().Be("9.3.0");
	}

	[Test]
	public async Task AmendBundle_ClearDescription_WritesEmptyDescription()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments { BundlePath = bundlePath, Description = "" };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeTrue();
		amendCollector.Errors.Should().Be(0);

		var yaml = await FileSystem.File.ReadAllTextAsync(ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath)[0], ct);
		yaml.Should().MatchInlineSnapshot(
			"""
			products:
			  - product: elasticsearch
			    target: 9.2.0
			description: ''
			"""
		);
	}

	[Test]
	public async Task AmendBundle_NeitherEntriesNorDescription_Fails()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments { BundlePath = bundlePath };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeFalse();
		amendCollector.Errors.Should().BeGreaterThan(0);
		amendCollector.Diagnostics.Should().Contain(d => d.Message.Contains("--description"));
	}

	[Test]
	public async Task AmendBundle_CorruptExistingAmend_FailsWithoutWritingNewAmend()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var bundlePath = await CreateBundle(ct);
		var changelogFile = FileSystem.Path.Join(_changelogDir, "1755268130-existing.yaml");

		await FileSystem.File.WriteAllTextAsync(
			FileSystem.Path.ChangeExtension(bundlePath, ".amend-1.yaml"),
			"exclude-entries:\n  - file: [invalid yaml",
			ct
		);

		var amendCollector = new TestDiagnosticsCollector();
		var input = new AmendBundleArguments { BundlePath = bundlePath, RemoveFiles = [changelogFile] };

		var result = await Service.AmendBundle(amendCollector, input, ct);

		result.Should().BeFalse();
		amendCollector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error {repo}/Guid_1/bundle.amend-1.yaml Couldn't read 'bundle.amend-1.yaml': it isn't valid YAML.
			SharpYaml.YamlException: (Lin: 1, Col: 10, Chr: 27) - (Lin: 1, Col: 11, Chr: 28): Expected a StartMapping token but found 'StartSequence'.
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.ReadValue49(YamlReader reader, RuntimeCustomConverterCache runtimeConverters) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 38236
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.ReadMemberValue51(YamlReader reader, RuntimeCustomConverterCache runtimeConverters) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 48436
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.<ReadObjectCore34>g__ReadMember|495_1(String key, Boolean isExplicitKey, Mark& keyStart, Mark& keyEnd, <>c__DisplayClass495_0&) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 28806
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.ReadObjectCore34(YamlReader reader, RuntimeCustomConverterCache runtimeConverters) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 29173
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.ReadValue34(YamlReader reader, RuntimeCustomConverterCache runtimeConverters) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 28704
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.ReadMemberValue30(YamlReader reader, RuntimeCustomConverterCache runtimeConverters) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 47576
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.<ReadObjectCore10>g__ReadMember|332_1(String key, Boolean isExplicitKey, Mark& keyStart, Mark& keyEnd, <>c__DisplayClass332_0&) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 13584
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.ReadObjectCore10(YamlReader reader, RuntimeCustomConverterCache runtimeConverters) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 13643
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.ReadValue10(YamlReader reader, RuntimeCustomConverterCache runtimeConverters) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 13374
			   at Elastic.Documentation.Configuration.Serialization.YamlStaticContext.GeneratedTypeInfo10.Read(YamlReader reader) in {repo}/.artifacts/obj/Elastic.Documentation.Configuration/debug/SharpYaml.SourceGenerator/SharpYaml.SourceGeneration.YamlSerializerContextGenerator/YamlStaticContext.g.cs:line 878
			   at SharpYaml.YamlTypeInfo`1.ReadAsObject(YamlReader reader)
			   at SharpYaml.YamlSerializer.ReadDocument(YamlTypeInfo typeInfo, YamlReader reader)
			   at SharpYaml.YamlSerializer.DeserializeCore(YamlTypeInfo typeInfo, String yaml)
			   at SharpYaml.YamlSerializer.Deserialize(String yaml, Type returnType, YamlSerializerOptions options)
			   at SharpYaml.YamlSerializer.Deserialize[T](String yaml, YamlSerializerOptions options)
			   at Elastic.Documentation.Configuration.ReleaseNotes.ReleaseNotesSerialization.DeserializeBundle(String yaml, String sourceName) in {repo}/src/Elastic.Documentation.Configuration/ReleaseNotes/ReleaseNotesSerialization.cs:line 78
			   at Elastic.Changelog.Bundling.ChangelogBundleAmendService.LoadExistingAmendBundlesAsync(ResolvedParent parent, String writeDirectory, IDiagnosticsCollector collector, CancellationToken ctx) in {repo}/src/services/Elastic.Changelog/Bundling/ChangelogBundleAmendService.cs:line 745
			"""
			);

		var amendFiles = ChangelogBundleAmendService.DiscoverAmendFiles(FileSystem, bundlePath);
		amendFiles.Should().HaveCount(1, "corrupt amend should not produce a second amend file");
	}
}
