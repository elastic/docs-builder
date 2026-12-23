// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;

namespace Documentation.Fake;

/// <summary>A fake site that lives in memory: what it contains, where to start, and what its build reported.</summary>
public sealed class FakeSite : IDisposable
{
	public required string Kind { get; init; }
	public required string Description { get; init; }

	/// <summary>The path to open first.</summary>
	public required string StartPath { get; init; }

	public required IReadOnlyList<string> Files { get; init; }

	/// <summary>The errors of the build: a site that failed has few files, and says why.</summary>
	public required IReadOnlyList<string> Errors { get; init; }

	public required Func<string, byte[]?> Read { get; init; }

	/// <summary>What to release with the site: the scratch folder of a build that wrote to disk.</summary>
	public IDisposable? Resources { get; init; }

	public void Dispose() => Resources?.Dispose();
}

/// <summary>Builds the fake sites of one set of options, in memory, with the real builds.</summary>
public static class FakeSites
{
	public static readonly string[] Kinds = ["assembler", "codex", "isolated", "changelog"];

	/// <summary>The store a build writes to unless told otherwise: an extra-large world is too big to keep its pages in memory.</summary>
	public static OutputStore StoreFor(FakeOptions options, bool scratchFs) =>
		scratchFs || options.Size == WorldSize.ExtraLarge ? OutputStore.Scratch : OutputStore.Memory;

	public static async Task<FakeSite> BuildAsync(string kind, FakeOptions options, Cancel ct) =>
		await BuildAsync(kind, options, OutputStore.Memory, ct);

	public static async Task<FakeSite> BuildAsync(string kind, FakeOptions options, OutputStore store, Cancel ct) => kind switch
	{
		"assembler" => await AssemblerAsync(options, store, ct),
		"codex" => await CodexAsync(options, ct),
		"isolated" => await IsolatedAsync(options, ct),
		"changelog" => Changelog(options),
		_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown fake site.")
	};

	public static FakeWorld WorldOf(string kind, FakeOptions options) => options.Build(crossLinks: kind == "assembler");

	private static async Task<FakeSite> AssemblerAsync(FakeOptions options, OutputStore store, Cancel ct)
	{
		var world = options.Build(crossLinks: true);
		var site = await InMemoryAssemblerSite.BuildViaCloneAsync(ct, world.Content, world.Products, store);
		return FromFiles(
			"assembler",
			"The assembled site: every product is a repository, and cross links resolve through a fake link index.",
			"/docs/",
			site.Output,
			site.OutputRoot,
			site.Files,
			site.Diagnostics,
			site.Scratch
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
		IFileSystem fileSystem,
		string root,
		IReadOnlyList<string> files,
		IEnumerable<Diagnostic> diagnostics,
		IDisposable? resources = null
	)
	{
		// the host passes the request path on: only what the build wrote is served, never a path that climbs out of the folder
		var known = files.ToHashSet(StringComparer.Ordinal);
		return new FakeSite
		{
			Resources = resources,
			Kind = kind,
			Description = description,
			StartPath = startPath,
			Files = files,
			Errors = [.. diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message)],
			Read = path => known.Contains(path) ? fileSystem.File.ReadAllBytes($"{root}/{path}") : null
		};
	}
}
