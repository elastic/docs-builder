// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Fakes;

/// <summary>The content of a few fake repositories: files by path, the assembler config and the navigation file.</summary>
public sealed partial class FakeSiteContent
{
	/// <summary>The commit every fake checkout is at.</summary>
	public const string CommitSha = "0000000000000000000000000000000000000000";

	/// <summary>When every fake repository published its links.</summary>
	public static readonly DateTime PublishedAt = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

	private readonly Dictionary<string, Dictionary<string, string>> _repositories = [];

	public required string AssemblerYaml { get; init; }
	public required string NavigationYaml { get; set; }

	/// <summary>The navigation the <c>navigation-preview</c> feature flag reads: the same pages, grouped in the sections of the top bar.</summary>
	public string NavigationPreviewYaml { get; set; } = string.Empty;

	/// <summary>Where each repository is in the assembled site, below the site prefix: its section, then the repositories it is nested in.</summary>
	/// <summary>The versioning systems the build reads, with where each one is now. Null builds with every system at 9.0.0.</summary>
	public VersioningSystemCatalog? Versions { get; set; }

	/// <summary>The APIs the narrative docset declares, with their documents; empty when the world has none. An assembler build reads them through <see cref="FakeOpenApiHandler"/>.</summary>
	public IReadOnlyList<FakeApi> Apis { get; set; } = [];

	public IReadOnlyDictionary<string, string> UrlPaths { get; set; } = new Dictionary<string, string>();

	public IReadOnlyCollection<string> Repositories => _repositories.Keys.Order(StringComparer.Ordinal).ToArray();

	public IReadOnlyDictionary<string, string> ConfigFiles =>
		new Dictionary<string, string>
		{
			["assembler.yml"] = AssemblerYaml,
			["navigation.yml"] = NavigationYaml,
			["navigation_preview.yml"] = NavigationPreviewYaml.Length > 0 ? NavigationPreviewYaml : NavigationYaml
		};

	/// <summary>Adds a file below the <c>docs</c> folder of <paramref name="repository"/>.</summary>
	public FakeSiteContent File(string repository, string path, string content)
	{
		if (!_repositories.TryGetValue(repository, out var files))
			_repositories[repository] = files = [];
		files[path] = content.Replace("\r\n", "\n");
		return this;
	}

	/// <summary>The files below the <c>docs</c> folder of <paramref name="repository"/>, by path.</summary>
	public IReadOnlyDictionary<string, string> FilesOf(string repository) =>
		_repositories.TryGetValue(repository, out var files) ? files : [];

	public void WriteTo(MockFileSystem fileSystem)
	{
		foreach (var (repository, files) in _repositories)
		{
			fileSystem.AddDirectory($"/checkouts/{repository}/.git");
			foreach (var (path, content) in files)
				fileSystem.AddFile($"/checkouts/{repository}/docs/{path}", new MockFileData(content));
		}
	}

	/// <summary>The link index registry a previous build of every repository would have published.</summary>
	public LinkRegistry LinkRegistry() =>
		new()
		{
			Repositories = _repositories.Keys.ToDictionary(
				repository => repository,
				repository => new Dictionary<string, LinkRegistryEntry>
				{
					["main"] = new()
					{
						Repository = repository,
						Path = LinksPath(repository),
						Branch = "main",
						ETag = "etag",
						GitReference = CommitSha,
						UpdatedAt = PublishedAt
					}
				}
			)
		};

	/// <summary>
	/// The <c>links.json</c> a previous build of each repository would have published, by the path the registry gives it: every
	/// Markdown page of the repository with the anchors of its headings.
	/// </summary>
	public IReadOnlyDictionary<string, LinkManifest> LinkManifests()
	{
		var manifests = new Dictionary<string, LinkManifest>();
		foreach (var (repository, files) in _repositories)
		{
			var links = string.Join(
				",",
				files
					.Where(f => f.Key.EndsWith(".md", StringComparison.Ordinal))
					.OrderBy(f => f.Key, StringComparer.Ordinal)
					.Select(f => $"\"{f.Key}\": {{ \"anchors\": [{string.Join(",", AnchorsOf(f.Value).Select(a => $"\"{a}\""))}] }}")
			);
			// language=json
			var json =
				$$"""
				{
				  "content_source": "current",
				  "origin": { "name": "{{repository}}", "branch": "main", "remote": "https://github.com/elastic/{{repository}}", "ref": "{{CommitSha}}" },
				  "url_path_prefix": "/elastic/{{repository}}/tree/main",
				  "cross_links": [],
				  "links": { {{links}} }
				}
				""";
			manifests[LinksPath(repository)] = LinkLoader.ReadManifest(json, "links.json");
		}

		return manifests;
	}

	private static string LinksPath(string repository) => $"elastic/{repository}/main/links.json";

	internal static IEnumerable<string> AnchorsOf(string markdown) =>
		Heading()
			.Matches(markdown)
			.Select(
				m => Regex.Replace(
					m.Groups["title"].Value.Trim().ToLowerInvariant(),
					"[^a-z0-9]+",
					"-",
					RegexOptions.None,
					RegexTimeouts.MatchTimeout
				).Trim('-')
			);

	[GeneratedRegex("^#{1,6} (?<title>.+)$", RegexOptions.Multiline, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex Heading();
}
