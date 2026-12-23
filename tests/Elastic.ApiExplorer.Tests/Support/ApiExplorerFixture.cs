// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.OpenApi;
using TUnit.Core.Interfaces;

namespace Elastic.ApiExplorer.Tests;

/// <summary>
/// Renders markdown as a deterministic <c>&lt;p&gt;</c> wrapper so tests cover description plumbing
/// without depending on the full markdown pipeline. <see cref="NoopMarkdownStringRenderer"/> would blank
/// all descriptions and hide regressions.
/// </summary>
public sealed class PassthroughMarkdownRenderer : IMarkdownStringRenderer
{
	private PassthroughMarkdownRenderer() { }

	public static PassthroughMarkdownRenderer Instance { get; } = new();

	public string Render(string markdown, IFileInfo? source) => $"<p>{markdown}</p>";

	/// <summary>
	/// Reads ATX headings line by line, enough for tests that check which heading ids a page keeps. A trailing
	/// <c>[anchor]</c> sets the slug, as in the docs parser.
	/// </summary>
	public IReadOnlyList<HeadingItem> ReadApiDescriptionHeadings(string markdown, IFileInfo? source) =>
		[
			.. markdown
				.ReplaceLineEndings("\n")
				.Split('\n')
				.Select(line => (Level: line.TakeWhile(c => c == '#').Count(), Line: line))
				.Where(h => h.Level is >= 2 and <= 6 && h.Line.Length > h.Level && h.Line[h.Level] == ' ')
				.Select(h => Heading(h.Line[h.Level..].Trim(), h.Level))
		];

	private static HeadingItem Heading(string text, int level)
	{
		var open = text.LastIndexOf('[');
		return open > 0 && text.EndsWith(']')
			? new HeadingItem(text[..open].Trim(), text[(open + 1)..^1], level)
			: new HeadingItem(text, text.Slugify(), level);
	}
}

/// <summary>
/// Loads the fixture spec and builds its navigation tree once for all tests sharing the fixture.
/// </summary>
public class ApiExplorerFixture : IAsyncInitializer, IAsyncDisposable
{
	protected virtual string SpecFileName => "api-explorer-fixture.json";

	public BuildContext Context { get; private set; } = null!;
	public OpenApiDocument Document { get; private set; } = null!;
	public LandingNavigationItem Navigation { get; private set; } = null!;

	public async Task InitializeAsync()
	{
		var realFs = new FileSystem();
		var configurationContext = TestHelpers.CreateConfigurationContext(realFs);
		var invocation = realFs.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName);
		Context = new BuildContext(new DiagnosticsCollector([]), DocumentationFileSystem.Resolve(invocation), configurationContext);

		var fs = new FileSystem();
		var path = fs.Path.Combine(AppContext.BaseDirectory, "TestData", SpecFileName);
		Document = await OpenApiReader.Instance.ReadAsync(fs.FileInfo.New(path)).DocumentOrNullAsync()
			?? throw new InvalidOperationException($"Could not read fixture spec at {path}");

		var generator = new OpenApiGenerator(NullLoggerFactory.Instance, Context, PassthroughMarkdownRenderer.Instance);
		Navigation = generator.CreateNavigation("fixture", Document);
	}

	public ValueTask DisposeAsync()
	{
		GC.SuppressFinalize(this);
		return ValueTask.CompletedTask;
	}

	/// <summary>Builds the render context the generator would, with the page under test as the current navigation item.</summary>
	public ApiRenderContext RenderContextFor(INavigationItem current) =>
		new(Context, Document, new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(Context)))
		{
			NavigationHtml = string.Empty,
			CurrentNavigation = current,
			MarkdownRenderer = PassthroughMarkdownRenderer.Instance
		};

	/// <summary>Renders the page to a mock file system and reads it back, the way the generator writes pages.</summary>
	public async Task<string> RenderAsync(ILeafNavigationItem<IApiModel> nav)
	{
		var fs = new MockFileSystem();
		await using (var stream = fs.FileStream.New("/out.html", FileMode.Create, FileAccess.Write))
			await nav.Model.RenderAsync(stream, RenderContextFor(nav), null, TestContext.Current!.Execution.CancellationToken);

		return fs.File.ReadAllText("/out.html");
	}

	public IEnumerable<INavigationItem> Walk() => Walk(Navigation);

	/// <summary>The guide pages the sidebar lists under its Overview row: the visible rows before the first group.</summary>
	public static IReadOnlyList<INavigationItem> GuidePages(LandingNavigationItem navigation) =>
		[
			.. navigation
				.NavigationItems
				.Where(static item => !item.Hidden)
				.TakeWhile(static item => item is not INodeNavigationItem<INavigationModel, INavigationItem>)
		];

	public static IEnumerable<INavigationItem> Walk(INavigationItem item)
	{
		yield return item;
		if (item is not INodeNavigationItem<INavigationModel, INavigationItem> node)
			yield break;
		foreach (var child in node.NavigationItems)
		{
			foreach (var descendant in Walk(child))
				yield return descendant;
		}
	}
}

/// <summary>A small spec with document-level <c>security</c>, and operations that inherit it, repeat it, narrow it, make it optional and drop it.</summary>
public sealed class DocumentSecurityFixture : ApiExplorerFixture
{
	protected override string SpecFileName => "api-explorer-document-security.json";
}
