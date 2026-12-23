// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Text;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Documentation.Fake;

/// <summary>A fake site that lives in memory: what it contains, where to start, and what its build reported.</summary>
public sealed class FakeSite
{
	public required string Kind { get; init; }
	public required string Description { get; init; }

	/// <summary>The path to open first.</summary>
	public required string StartPath { get; init; }

	public required IReadOnlyList<string> Files { get; init; }

	/// <summary>The errors of the build: a site that failed has few files, and says why.</summary>
	public required IReadOnlyList<string> Errors { get; init; }

	public required Func<string, byte[]?> Read { get; init; }
}

/// <summary>Builds the fake sites of one set of options, in memory, with the real builds.</summary>
public static class FakeSites
{
	public static readonly string[] Kinds = ["assembler", "codex", "isolated", "changelog"];

	public static async Task<FakeSite> BuildAsync(string kind, FakeOptions options, Cancel ct) => kind switch
	{
		"assembler" => await AssemblerAsync(options, ct),
		"codex" => await CodexAsync(options, ct),
		"isolated" => await IsolatedAsync(options, ct),
		"changelog" => Changelog(options),
		_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown fake site.")
	};

	public static FakeWorld WorldOf(string kind, FakeOptions options) => options.Build(crossLinks: kind == "assembler");

	private static async Task<FakeSite> AssemblerAsync(FakeOptions options, Cancel ct)
	{
		var world = options.Build(crossLinks: true);
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products);
		return FromFiles(
			"assembler",
			"The assembled site: every product is a repository, and cross links resolve through a fake link index.",
			"/docs/",
			site.FileSystem,
			site.OutputRoot,
			site.Files,
			site.Diagnostics
		);
	}

	private static async Task<FakeSite> CodexAsync(FakeOptions options, Cancel ct)
	{
		var world = options.Build(crossLinks: false);
		UseNavigationPreview(options);
		var site = await FakeCodexSite.BuildAsync(world, 2, ct);
		return FromFiles(
			"codex",
			"A codex of the repositories in two groups.",
			"/",
			site.FileSystem,
			site.OutputRoot,
			site.Files,
			site.Diagnostics
		);
	}

	// The assembler reads the flag from its environment file; the codex and isolated builds read only FEATURE_NAVIGATION_PREVIEW.
	private static void UseNavigationPreview(FakeOptions options)
	{
		if (options.NavigationPreview)
			Environment.SetEnvironmentVariable("FEATURE_NAVIGATION_PREVIEW", "true");
	}

	private static async Task<FakeSite> IsolatedAsync(FakeOptions options, Cancel ct)
	{
		var world = options.Build(crossLinks: false);
		UseNavigationPreview(options);
		var site = await FakeIsolatedSite.BuildAsync(world, null, ct);
		return FromFiles(
			"isolated",
			"One repository built as a single documentation set, as docs-builder does with no command.",
			"/",
			site.FileSystem,
			site.OutputRoot,
			site.Files,
			site.Diagnostics
		);
	}

	private static FakeSite Changelog(FakeOptions options) =>
		FromRegistry(FakeChangelogRegistry.For(options.Build(crossLinks: false), 2, 3));

	public static FakeSite FromRegistry(FakeChangelogRegistry registry) =>
		new()
		{
			Kind = "changelog",
			Description =
				"The release notes CDN: /bundle/{product}/registry.json and a bundle for each release. Build with DOCS_BUILDER_CHANGELOG_CDN set to this address.",
			StartPath = $"/bundle/{registry.Products[0]}/registry.json",
			Files = [.. registry.Files.Keys.Select(k => k.TrimStart('/'))],
			Errors = [],
			Read = path => registry.Files.TryGetValue($"/{path}", out var content) ? Encoding.UTF8.GetBytes(content) : null
		};

	private static FakeSite FromFiles(
		string kind,
		string description,
		string startPath,
		MockFileSystem fileSystem,
		string root,
		IReadOnlyList<string> files,
		IEnumerable<Diagnostic> diagnostics
	) =>
		new()
		{
			Kind = kind,
			Description = description,
			StartPath = startPath,
			Files = files,
			Errors = [.. diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message)],
			Read = path => fileSystem.File.Exists($"{root}/{path}") ? fileSystem.File.ReadAllBytes($"{root}/{path}") : null
		};
}
