// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Elastic.Changelog.Evaluation;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Tests.Changelogs;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Testing;
using FakeItEasy;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Evaluation;

public class NoteAndAmendValidationTests() : ChangelogTestBase()
{
	private static readonly string Root = Paths.WorkingDirectoryRoot.FullName;

	// language=yaml
	private const string Config =
		"""
		bundle:
		  output_directory: docs/releases
		pivot:
		  types:
		    feature: "type:feature"
		    bug-fix:
		    breaking-change:
		    known-issue:
		""";

	// language=yaml
	private const string NoteYaml =
		"""
		title: Known issue with aggregations
		type: known-issue
		products:
		  - product: elasticsearch
		    versions:
		      - 9.3.0
		      - 9.4.0
		    lifecycle: ga
		""";

	// language=yaml
	private const string AmendYaml =
		"""
		products:
		  - product: elasticsearch
		    target: 9.3.0
		    repo: elasticsearch
		    owner: elastic
		entries:
		  - file:
		      name: late.yaml
		      checksum: abc123
		    type: feature
		    title: A late addition
		    products:
		      - product: elasticsearch
		        target: 9.3.0
		""";

	[Test]
	public async Task Note_WithVersions_PassesWithoutAPrNumberInTheFileName()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate("docs/changelog/note-known-issue-aggregations.yml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
	}

	[Test]
	public async Task Note_WithoutVersions_Fails()
	{
		await WriteFile("changelog.yml", Config);
		// language=yaml
		await WriteFile(
			"docs/changelog/note-no-versions.yml",
			"""
			title: Known issue
			type: known-issue
			products:
			  - product: elasticsearch
			"""
		);

		var result = await Validate("docs/changelog/note-no-versions.yml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/changelog/note-no-versions.yml products[0].versions is required in a note: list the release versions it applies to"
			);
	}

	[Test]
	public async Task Entry_WithVersions_StillFails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/42-not-a-note.yaml", NoteYaml.Replace("known-issue", "feature"));

		var result = await Validate("docs/changelog/42-not-a-note.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/changelog/42-not-a-note.yaml products[].versions is only valid in changelog note files (note-*.yaml)"
			);
	}

	[Test]
	public async Task Amend_ParentNotPublished_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);

		var result = await Validate(
			Fetcher(new Dictionary<string, string> { ["/bundle/elasticsearch/registry.json"] = Registry("9.2.0.yaml") }),
			"docs/releases/9.3.0.amend-1.yaml"
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.yaml' has not been released: it is not in the published bundle registry for elasticsearch. Only a released bundle can be amended. To change an unreleased version, add or edit its changelog files."
			);
	}

	[Test]
	public async Task Amend_ParentPublished_PassesAndIsSummarized()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml")
		};

		var result = await Validate(Fetcher(files), CiEnvironment(), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
		var metadata = await ReadMetadata();
		metadata
			.Amends
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.BeEquivalentTo(new AmendSummary
			{
				File = "docs/releases/9.3.0.amend-1.yaml",
				Parent = "9.3.0.yaml",
				Added = 1,
				Removed = 0,
				IntroReplaced = false
			});
	}

	[Test]
	public async Task Amend_PublishedAmendWithDifferentContent_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml"),
			["/bundle/elasticsearch/9.3.0.amend-1.yaml"] = AmendYaml.Replace("A late addition", "Another title")
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml '9.3.0.amend-1.yaml' is already published with different content. A published amend cannot change; add your changes as '9.3.0.amend-2.yaml'."
			);
	}

	[Test]
	public async Task Amend_PublishedAmendWithSameContent_Passes()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-1.yaml", AmendYaml);
		var files = new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry("9.3.0.yaml", "9.3.0.amend-1.yaml"),
			["/bundle/elasticsearch/9.3.0.yaml"] = AmendYaml.Replace("late.yaml", "existing.yaml"),
			["/bundle/elasticsearch/9.3.0.amend-1.yaml"] = AmendYaml
		};

		var result = await Validate(Fetcher(files), "docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().BeEmpty();
	}

	[Test]
	public async Task Amend_NotesSidecar_IsReserved()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/releases/9.3.0.amend-notes.yaml", AmendYaml);

		var result = await Validate("docs/releases/9.3.0.amend-notes.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-notes.yaml the .amend-notes sidecar is written by the changelog scrubber; do not create or edit it"
			);
	}

	[Test]
	public async Task Amend_EntryForAnotherProduct_Fails()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile(
			"docs/releases/9.3.0.amend-1.yaml",
			AmendYaml.Replace(
				"    title: A late addition\n    products:\n      - product: elasticsearch",
				"    title: A late addition\n    products:\n      - product: kibana"
			)
		);

		var result = await Validate("docs/releases/9.3.0.amend-1.yaml");

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error docs/releases/9.3.0.amend-1.yaml entries[0] lists products [kibana] but the amend is for [elasticsearch]"
			);
	}

	[Test]
	public async Task YamlOutsideTheBundleDirectory_IsNotTreatedAsAnAmend()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/other/9.3.0.amend-1.yaml", "not: an amend");

		var result = await Validate("docs/other/9.3.0.amend-1.yaml");

		result.Should().BeTrue();
		Collector.Diagnostics.Should().BeEmpty();
	}

	[Test]
	public async Task Metadata_RecordsNoteReleaseState()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);
		var fetcher = Fetcher(new Dictionary<string, string>
		{
			["/bundle/elasticsearch/registry.json"] = Registry(("9.3.0.yaml", "9.3.0"))
		});

		var result = await Validate(fetcher, CiEnvironment(), "docs/changelog/note-known-issue-aggregations.yml");

		result.Should().BeTrue();
		var metadata = await ReadMetadata();
		metadata
			.Notes
			.Should()
			.ContainSingle()
			.Which
			.Releases
			.Select(r => (r.Version, r.State))
			.Should()
			.Equal(("9.3.0", NoteReleaseState.Released), ("9.4.0", NoteReleaseState.Unreleased));
	}

	[Test]
	public async Task Notes_SeveralNotesAndVersionsOfOneProduct_ReadTheRegistryOnce()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-a.yml", NoteYaml);
		await WriteFile("docs/changelog/note-b.yml", NoteYaml.Replace("Known issue with aggregations", "Another known issue"));
		var handler = new StubBundleRegistryHandler(("9.3.0.yaml", "9.3.0"));

		var result = await Validate(
			new CdnChangelogFetcher(LoggerFactory, FileSystem, handler),
			"docs/changelog/note-a.yml",
			"docs/changelog/note-b.yml"
		);

		result.Should().BeTrue();
		handler.RequestedPaths.Should().Equal("/bundle/elasticsearch/registry.json");
	}

	[Test]
	public async Task Note_OnAPrWithATypeLabel_IsNotComparedWithTheLabelType()
	{
		// The PR is labelled as a feature; a note is not tied to the PR, so its own type stands
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/note-known-issue-aggregations.yml", NoteYaml);

		var result = await Validate(null, null, ["type:feature"], ["docs/changelog/note-known-issue-aggregations.yml"]);

		result.Should().BeTrue();
		Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
	}

	[Test]
	public async Task Entry_OnAPrWithATypeLabel_IsStillComparedWithTheLabelType()
	{
		await WriteFile("changelog.yml", Config);
		await WriteFile("docs/changelog/42-known-issue.yaml", NoteYaml.Replace("    versions:\n      - 9.3.0\n      - 9.4.0\n", ""));

		var result = await Validate(null, null, ["type:feature"], ["docs/changelog/42-known-issue.yaml"]);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error docs/changelog/42-known-issue.yaml type 'known-issue' does not match label-derived type 'feature'");
	}

	// ── helpers ──────────────────────────────────────────────────────────────────────────────

	private static string Registry(params string[] files) => Registry([.. files.Select(f => (f, (string?)null))]);

	private static string Registry(params (string File, string? Target)[] bundles) =>
		JsonSerializer.Serialize(new { schema_version = 1, bundles = bundles.Select(b => new { file = b.File, target = b.Target }) });

	private CdnChangelogFetcher Fetcher(Dictionary<string, string> files) => new(LoggerFactory, FileSystem, new MapHandler(files));

	private static IEnvironmentVariables CiEnvironment()
	{
		var env = A.Fake<IEnvironmentVariables>();
		A.CallTo(() => env.IsRunningOnCI).Returns(true);
		return env;
	}

	private async Task WriteFile(string relPath, string content)
	{
		var fullPath = FileSystem.Path.Join(Root, relPath);
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(fullPath)!);
		await FileSystem.File.WriteAllTextAsync(fullPath, content);
	}

	private Task<bool> Validate(params string[] files) => Validate(null, null, files);

	private Task<bool> Validate(CdnChangelogFetcher? fetcher, params string[] files) => Validate(fetcher, null, files);

	private Task<bool> Validate(CdnChangelogFetcher? fetcher, IEnvironmentVariables? env, params string[] files) =>
		Validate(fetcher, env, [], files);

	private Task<bool> Validate(CdnChangelogFetcher? fetcher, IEnvironmentVariables? env, string[] prLabels, string[] files)
	{
		var service = new ChangelogEntryValidationService(
			LoggerFactory,
			ConfigurationContext,
			A.Fake<IGitHubPrService>(),
			RunnerTempFileSystem,
			env,
			fetcher
		);
		var args = new ValidateEntriesArguments
		{
			ConfigFile = Path.Join(Root, "changelog.yml"),
			Owner = "elastic",
			Repo = "elasticsearch",
			PrNumber = 42,
			PrLabels = prLabels,
			Files = files
		};
		return service.ValidateEntries(Collector, args, CancellationToken.None);
	}

	private async Task<GithubDecisionMetadata> ReadMetadata()
	{
		var path = RunnerTempFileSystem.Path.Combine(
			RunnerTempFileSystem.Path.GetFullPath(".artifacts/changelog-decision"),
			"metadata.json"
		);
		var json = await RunnerTempFileSystem.File.ReadAllTextAsync(path);
		return JsonSerializer.Deserialize(json, GithubDecisionMetadataJsonContext.Default.GithubDecisionMetadata)!;
	}

	private sealed class MapHandler(Dictionary<string, string> files) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(
				files.TryGetValue(request.RequestUri!.AbsolutePath, out var content)
					? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) }
					: new HttpResponseMessage(HttpStatusCode.NotFound)
			);
	}
}
