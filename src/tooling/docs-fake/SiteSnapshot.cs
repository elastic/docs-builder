// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Elastic.Documentation;
using Elastic.Documentation.Fakes;

namespace Documentation.Fake;

/// <summary>
/// What one fake site holds: where it starts, what its build reported and how many files sit in each folder and each type. The
/// <see cref="Assets"/> of the site's frontend are counted apart, so the folders and types describe the world and not the bundle.
/// </summary>
public sealed record SiteSummary(
	string Kind,
	string StartPath,
	int Files,
	int Assets,
	IReadOnlyList<string> Errors,
	IReadOnlyDictionary<string, int> Folders,
	IReadOnlyDictionary<string, int> Extensions
);

/// <summary>The options a set of sites was built with and what each holds, in an order that does not change between runs.</summary>
public sealed record SnapshotManifest(string Size, int Seed, IReadOnlyList<SiteSummary> Sites);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(SnapshotManifest))]
internal sealed partial class ManifestJsonContext : JsonSerializerContext;

/// <summary>Writes every fake site below one folder, each in its own, with a manifest that says what is in them: for CI to keep, or to diff between two builds.</summary>
public static class SiteSnapshot
{
	public const string ManifestFile = "manifest.json";

	public static SiteSummary Summarize(FakeSite site)
	{
		var files = Stable(site);
		var content = files.Where(file => !IsAsset(file)).ToArray();
		return new SiteSummary(
			site.Kind,
			site.StartPath,
			files.Length,
			files.Length - content.Length,
			site.Errors,
			Count(content, FolderOf),
			Count(content, file => Path.GetExtension(file).TrimStart('.') is { Length: > 0 } extension ? extension : "none")
		);
	}

	/// <summary>
	/// The files that are the same in every build of the same options. A build writes the time into its state file, its llms archive
	/// and its search index, whose names carry a hash of it, so those stay out and two snapshots of an unchanged world are equal.
	/// </summary>
	private static string[] Stable(FakeSite site) => [.. site.Files.Where(file => !IsVolatile(file))];

	private static bool IsVolatile(string file) =>
		file.EndsWith(".doc.state", StringComparison.Ordinal)
			|| file.EndsWith("llm.zip", StringComparison.Ordinal)
			|| file.Contains("_static/pagefind/", StringComparison.Ordinal);

	private static bool IsAsset(string file) =>
		file.Contains("/_static/", StringComparison.Ordinal) || file.StartsWith("_static/", StringComparison.Ordinal);

	public static string ToJson(SnapshotManifest manifest) =>
		JsonSerializer.Serialize(manifest, ManifestJsonContext.Default.SnapshotManifest);

	/// <summary>Writes the sites to <c>{target}/{kind}</c>, replaces what was in <paramref name="target"/>, and writes the manifest next to them.</summary>
	public static SnapshotManifest Write(IFileSystem fileSystem, string target, FakeOptions options, IReadOnlyList<FakeSite> sites)
	{
		if (fileSystem.Directory.Exists(target))
			fileSystem.Directory.Delete(target, true);
		foreach (var site in sites)
			WriteSite(fileSystem, fileSystem.Path.Join(target, site.Kind), site);
		var manifest = new SnapshotManifest(options.Size.ToString(), options.Seed, [.. sites.Select(Summarize)]);
		fileSystem.File.WriteAllText(fileSystem.Path.Join(target, ManifestFile), ToJson(manifest) + "\n");
		return manifest;
	}

	/// <summary>Writes the files of one site below <paramref name="target"/>, which must not hold files of an earlier build.</summary>
	public static void WriteSite(IFileSystem fileSystem, string target, FakeSite site)
	{
		foreach (var file in Stable(site))
		{
			var destination = fileSystem.Path.Join(target, file);
			_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(destination)!);
			fileSystem.File.WriteAllBytes(destination, Content(site, file));
		}
	}

	// a sitemap says when each page changed, which is when the build ran
	private static byte[] Content(FakeSite site, string file)
	{
		var bytes = site.Read(file)!;
		return file.EndsWith(".xml", StringComparison.Ordinal) && file.Contains("sitemap", StringComparison.Ordinal)
			? System
				.Text
				.Encoding
				.UTF8
				.GetBytes(LastModified.Replace(System.Text.Encoding.UTF8.GetString(bytes), "<lastmod>built</lastmod>"))
			: bytes;
	}

	private static readonly Regex LastModified = new("<lastmod>[^<]*</lastmod>", RegexOptions.Compiled, RegexTimeouts.MatchTimeout);

	// the first two folders of a file, so docs/reference and docs/api count apart; a file at the top counts as "."
	private static string FolderOf(string file)
	{
		var parts = file.Split('/');
		return parts.Length switch
		{
			1 => ".",
			2 => parts[0],
			_ => $"{parts[0]}/{parts[1]}"
		};
	}

	private static SortedDictionary<string, int> Count(IEnumerable<string> files, Func<string, string> key) =>
		new(
			files.GroupBy(key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
			StringComparer.Ordinal
		);
}
