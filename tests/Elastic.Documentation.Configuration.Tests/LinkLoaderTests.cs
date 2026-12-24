// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Links;
using Elastic.Documentation.Serialization;
using Elastic.Documentation.Testing;

namespace Elastic.Documentation.Configuration.Tests;

/// <summary>
/// <see cref="LinkLoader"/> reads a <c>links.json</c> or <c>link-index.json</c> exactly as the build always did, and checks the record against its
/// rules without ever refusing it: the file belongs to another repository, so a finding never stops a build. All data is synthetic.
/// </summary>
public class LinkLoaderTests
{
	private const string Origin =
		"""
		"origin": { "branch": "main", "remote": "https://example.test/repo.git", "ref": "abc", "name": "repo" },
		"url_path_prefix": "/docs"
		""";

	private static string Manifest(string rest) => "{" + Origin + "," + rest + "}";

	[Test]
	public void LoadManifest_AValidManifest_BreaksNoRule() =>
		LinkLoader
			.LoadManifest(
				Manifest(
					"""
				"links": { "index.md": { "anchors": [ "a" ] }, "setup.md": {} },
				"cross_links": [ "other-repo://page.md" ],
				"redirects": { "old.md": { "to": "setup.md" } }
				"""
				),
				"links.json"
			)
			.Findings()
			.Should()
			.BeEmpty();

	[Test]
	public void LoadManifest_AManifestThatBreaksRules_IsStillLoadedWithItsFindings()
	{
		var result = LinkLoader.LoadManifest(
			Manifest(
				"""
			"links": { "index.md": {}, "notes.txt": {}, "a.md.md": {} },
			"cross_links": []
			"""
			),
			"elastic/repo/main/links.json"
		);

		var loaded = result.Value.Should().BeOfType<Loaded<LinkManifest>>().Subject;
		loaded.Value.Links.Keys.Should().Equal("index.md", "notes.txt", "a.md.md");
		result.HasErrors().Should().BeTrue();
		loaded.Findings.Should().OnlyContain(d => d.File == "elastic/repo/main/links.json");
		loaded
			.Findings
			.Select(d => d.RuleId)
			.Should()
			.Contain([
				LinkManifestConstraints.LinkManifestPagePathsAreMarkdown.Name,
				LinkManifestConstraints.PagePathSingleMdExtension.Name
			]);
	}

	[Test]
	[Arguments("{ not json")]
	[Arguments("")]
	[Arguments("null")]
	[Arguments("{}")]
	public void LoadManifest_TextThatDoesNotParse_IsOneErrorAndNoManifest(string text)
	{
		var result = LinkLoader.LoadManifest(text, "links.json");

		result
			.Value
			.Should()
			.BeOfType<Unreadable<LinkManifest>>()
			.Which
			.Findings
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error && d.File == "links.json");
	}

	/// <summary>
	/// Law: a manifest that the JSON reader accepts is loaded, whatever it holds, because the reader accepted it before rules existed. A rule that threw
	/// on a null page, redirect or cross-link would turn a readable file into a failed build.
	/// </summary>
	[Test]
	[Arguments("\"links\": { \"a.md\": null }, \"cross_links\": []")]
	[Arguments("\"links\": {}, \"cross_links\": [ null ]")]
	[Arguments("\"links\": { \"a.md\": {} }, \"cross_links\": [], \"redirects\": { \"b.md\": null }")]
	[Arguments("\"links\": { \"a.md\": {} }, \"cross_links\": [], \"redirects\": { \"b.md\": { \"to\": \"a.md\", \"many\": [ null ] } }")]
	[Arguments("\"links\": { \"a.md\": {} }, \"cross_links\": [], \"redirects\": { \"b.md\": { \"to\": \"a.md\", \"anchors\": { \"x\": null } } }")]
	[Arguments("\"links\": { \"a.md\": { \"anchors\": null } }, \"cross_links\": [], \"redirects\": { \"b.md\": { \"to\": \"a.md\", \"anchors\": { \"x\": \"y\" } } }")]
	[Arguments("\"links\": {}, \"cross_links\": [], \"redirects\": null, \"floating\": null")]
	public void LoadManifest_HostileButReadableValues_AreLoaded(string rest) =>
		LinkLoader.LoadManifest(Manifest(rest), "links.json").Value.Should().BeOfType<Loaded<LinkManifest>>();

	[Test]
	[Arguments("""{ "origin": null, "url_path_prefix": null, "links": {}, "cross_links": [] }""")]
	[Arguments("""{ "origin": { "branch": "main", "remote": "r", "ref": "x" }, "url_path_prefix": "", "links": null, "cross_links": null }""")]
	public void LoadManifest_NullRequiredMembers_AreLoadedWithoutThrowing(string json) =>
		LinkLoader.LoadManifest(json, "links.json").Value.Should().BeOfType<Loaded<LinkManifest>>();

	[Test]
	public void LoadRegistry_KeepsTheETag_AndReportsWhatItBreaks()
	{
		var result = LinkLoader.LoadRegistry(
			"""
			{ "repositories": { "kibana": { "8.x": { "repository": "kibana", "path": "elastic/kibana/8.x/links.json", "branch": "8.x", "etag": "e", "ref": "abc", "updated_at": "2026-01-01T00:00:00Z" } } } }
			""",
			"link-index.json",
			"\"etag-1\""
		);

		var loaded = result.Value.Should().BeOfType<Loaded<LinkRegistry>>().Subject;
		loaded.Value.ETag.Should().Be("\"etag-1\"");
		loaded.Findings.Select(d => d.RuleId).Should().Equal(LinkRegistryConstraints.Ids.RepositoryHasMainOrMaster);
	}

	[Test]
	[Arguments("{ \"repositories\": { \"r\": null } }")]
	[Arguments("{ \"repositories\": { \"r\": { \"main\": null } } }")]
	public void LoadRegistry_HostileButReadableValues_AreLoaded(string json) =>
		LinkLoader.LoadRegistry(json, "link-index.json").Value.Should().BeOfType<Loaded<LinkRegistry>>();

	[Test]
	[Arguments("{ not json")]
	[Arguments("null")]
	[Arguments("{}")]
	public void LoadRegistry_TextThatDoesNotParse_IsOneErrorAndNoRegistry(string text) =>
		LinkLoader.LoadRegistry(text, "link-index.json").Value.Should().BeOfType<Unreadable<LinkRegistry>>();

	[Test]
	public void ManifestAndRegistry_WriteWhatTheyRead()
	{
		var manifest =
			LinkLoader.LoadManifest(
				Manifest("\"links\": { \"index.md\": { \"anchors\": [ \"a\" ] } }, \"cross_links\": [ \"other-repo://page.md\" ]"),
				"links.json"
			).ValueOrNull()!;
		var registry = LinkLoader.LoadRegistry(LinkJson.Serialize(LinkRegistryOf("kibana")), "link-index.json").ValueOrNull()!;

		LinkLoader.LoadManifest(LinkJson.Serialize(manifest), "links.json").ValueOrNull().Should().Be(manifest);
		registry.Should().Be(LinkRegistryOf("kibana"));
	}

	/// <summary>
	/// Law: what a consumer reads with <see cref="LinkLoader.ReadManifest"/> and <see cref="LinkLoader.ReadRegistry"/> is what the JSON reader always
	/// gave: a <see cref="System.Text.Json.JsonException"/> with the parser's message for text that does not parse, and null for a literal null.
	/// Consequence if broken: callers that catch the exception or log its text behave differently.
	/// </summary>
	[Test]
	[Arguments("{ not json")]
	[Arguments("")]
	[Arguments("{}")]
	public void Read_TextThatDoesNotParse_ThrowsTheParsersJsonException(string text)
	{
		var manifest = () => LinkLoader.ReadManifest(text, "links.json");
		var registry = () => LinkLoader.ReadRegistry(text, "link-index.json");

		manifest.Should().Throw<System.Text.Json.JsonException>();
		registry.Should().Throw<System.Text.Json.JsonException>();
		manifest
			.Should()
			.Throw<System.Text.Json.JsonException>()
			.Which
			.Message
			.Should()
			.Be(LinkLoader.LoadManifest(text, "links.json").Findings().Single().Message);
	}

	[Test]
	public void Read_ALiteralNull_ReadsAsNullLikeTheJsonReaderDid()
	{
		LinkLoader.ReadManifest(" null ", "links.json").Should().BeNull();
		LinkLoader.ReadRegistry("null", "link-index.json").Should().BeNull();
	}

	// Law: only the whitespace the JSON parser skips surrounds a null; anything else is the parser's error, as it always was.
	[Test]
	[Arguments("\u00a0null")]
	[Arguments("null\u2003")]
	[Arguments("\u0085null")]
	public void Read_ANullPaddedWithUnicodeWhitespace_ThrowsTheParsersJsonException(string text)
	{
		var manifest = () => LinkLoader.ReadManifest(text, "links.json");
		var registry = () => LinkLoader.ReadRegistry(text, "link-index.json");

		manifest.Should().Throw<System.Text.Json.JsonException>();
		registry.Should().Throw<System.Text.Json.JsonException>();
	}

	// Recorded as it was: the S3 reader set the ETag with `with` on the null the raw reader returned, which threw.
	[Test]
	public void ReadRegistry_ALiteralNullWithAnETag_ThrowsANullReferenceException()
	{
		var read = () => LinkLoader.ReadRegistry("null", "link-index.json", "\"etag-1\"");

		read.Should().Throw<NullReferenceException>();
	}

	/// <summary>
	/// Law: what a consumer of another repository's manifest is told is a hint, whatever severity the rule has, one per rule with a count. Consequence if
	/// broken: a warning the consumer cannot fix fails every <c>--strict</c> build, or one line per page floods the output.
	/// </summary>
	[Test]
	public void ManifestHints_EveryRuleBrokenByTheManifest_IsOneHintPerRule()
	{
		var manifest =
			LinkLoader.LoadManifest(
				"""
				{
				  "origin": { "branch": "main", "remote": "https://example.test/repo.git", "ref": "abc" },
				  "url_path_prefix": "/docs",
				  "links": { "a.md": {}, "b.md": {}, "c.md": {} },
				  "cross_links": [],
				  "redirects": {
				    "a.md": { "to": "b.md" },
				    "e.md": { "anchors": {} },
				    "f.md": { "anchors": {} },
				    "old1.md": { "to": "old2.md" },
				    "old2.md": { "to": "b.md" },
				    "m.md": { "to": "c.md", "anchors": { "q": "missing" } },
				    "n.md": { "to": "c.md", "anchors": { "q": "missing" } }
				  }
				}
				""",
				"elastic/repo/main/links.json"
			).ValueOrNull()!;

		var hints = LinkLoader.ManifestHints(manifest, "elastic/repo/main/links.json");

		hints.Should().OnlyContain(h => h.Severity == Severity.Hint);
		hints.Select(h => h.RuleId).Should().OnlyHaveUniqueItems();
		hints
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			hint elastic/repo/main/links.json The origin of the links.json names no repository. [link-manifest-origin-named]
			hint elastic/repo/main/links.json Redirect 'a.md' shadows an existing page of the same path; the redirect wins. [redirect-source-is-not-a-page]
			hint elastic/repo/main/links.json Redirect 'e.md' has empty anchors ('{}'), which keeps the anchor; write '!' to drop it. (and 1 more of the same rule) [redirect-empty-anchors-keeps-anchor]
			hint elastic/repo/main/links.json Redirect 'e.md' has no 'to' and no anchors, so it redirects the page onto itself. (and 1 more of the same rule) [redirect-same-page-needs-anchors]
			hint elastic/repo/main/links.json redirect-no-chains: 'old1.md' maps to 'old2.md', which maps onwards. [redirect-no-chains]
			hint elastic/repo/main/links.json Redirect 'm.md' maps an anchor to '#missing', which 'c.md' does not have. (and 1 more of the same rule) [redirect-target-anchors-exist]
			"""
			);
	}

	[Test]
	public void ManifestHints_AManifestThatBreaksNoRule_IsEmpty()
	{
		var manifest =
			LinkLoader.LoadManifest(
				Manifest(
					"\"links\": { \"index.md\": {}, \"setup.md\": {} }, \"cross_links\": [], \"redirects\": { \"old.md\": { \"to\": \"setup.md\" } }"
				),
				"links.json"
			).ValueOrNull()!;

		LinkLoader.ManifestHints(manifest, "links.json").Should().BeEmpty();
	}

	[Test]
	public void RegistryHints_LegacyEntries_AreHintsOnePerRule()
	{
		var registry =
			LinkLoader.LoadRegistry(
				"""
				{ "repositories": {
				  "alpha": { "main": { "repository": "alpha", "path": "elastic/alpha/main/links.json", "branch": "main", "etag": "e", "ref": "unknown", "updated_at": "0001-01-01T00:00:00Z" } },
				  "beta": { "main": { "repository": "beta", "path": "elastic/beta/main/links.json", "branch": "main", "etag": "e", "ref": "unknown", "updated_at": "0001-01-01T00:00:00Z" } }
				} }
				""",
				"link-index.json"
			).ValueOrNull()!;

		var hints = LinkLoader.RegistryHints(registry, "link-index.json");

		hints.Should().OnlyContain(h => h.Severity == Severity.Hint);
		hints
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			hint link-index.json Entry alpha/main is a legacy entry: its updated_at is unset. (and 1 more of the same rule) [registry-entry-has-ref-and-timestamp]
			hint link-index.json Entry alpha/main is a legacy entry: its ref is 'unknown'. (and 1 more of the same rule) [registry-entry-git-ref-known]
			"""
			);
	}

	[Test]
	public void RegistryHints_ACleanRegistry_IsEmpty() =>
		LinkLoader.RegistryHints(LinkRegistryOf("kibana"), "link-index.json").Should().BeEmpty();

	private static LinkRegistry LinkRegistryOf(string repository) =>
		new()
		{
			Repositories = new Dictionary<string, Dictionary<string, LinkRegistryEntry>>
			{
				[repository] = new()
				{
					["main"] = new LinkRegistryEntry
					{
						Repository = repository,
						Branch = "main",
						Path = $"elastic/{repository}/main/links.json",
						ETag = "e",
						GitReference = "abc",
						UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
					}
				}
			}
		};
}
