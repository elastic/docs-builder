// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text.RegularExpressions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Site.Navigation;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Markdown.IO;
using Elastic.Markdown.Page;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Markdown.StyleGuide;

/// <summary>How a preview documentation set is built.</summary>
/// <param name="Branded">Adds a <c>branding</c> section, so the footer carries its copyright line.</param>
/// <param name="BuildType">The kind of build the pages are written by.</param>
/// <param name="PageViewFactory">Chooses the page view, as Codex does. The default is the isolated and assembler view.</param>
/// <param name="NavigationHtml">Replaces the tree beside the page, to show a navigation the sample set cannot produce on its own.</param>
public sealed record PreviewDocsetOptions
{
	public bool Branded { get; init; }

	/// <summary>Whether the pages are written with the new design on. Off, they are what a build without the flag writes.</summary>
	public bool NavigationPreview { get; init; } = true;

	public BuildType BuildType { get; init; } = BuildType.Isolated;
	public IPageViewFactory? PageViewFactory { get; init; }
	public string? NavigationHtml { get; init; }
	public string RepositoryName { get; init; } = "lorem-ipsum";

	/// <summary>The set's title and description, as its index page gives them.</summary>
	public string? Title { get; init; }

	public string? Description { get; init; }

	/// <summary>Extra pages by name, each written to <c>extra/{name}.md</c>, so a page can show one snippet of Markdown on its own.</summary>
	public IReadOnlyDictionary<string, string> ExtraPages { get; init; } = new Dictionary<string, string>();

	/// <summary>Files the extra pages refer to, such as images, a CSV or a snippet, by path under <c>extra/</c>.</summary>
	public IReadOnlyDictionary<string, string> ExtraFiles { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// A small documentation set written to an in-memory file system and built by the real pipeline, with the new design on
/// unless asked otherwise, so the style guide's previews are pages the renderer wrote, not look-alikes.
/// </summary>
public sealed partial class PreviewDocset : IAsyncDisposable
{
	private readonly IFileSystem _fileSystem;
	private readonly DocumentationGenerator _generator;

	private PreviewDocset(IFileSystem fileSystem, DocumentationGenerator generator)
	{
		_fileSystem = fileSystem;
		_generator = generator;
	}

	/// <param name="template">The context of the running site, lending its configuration.</param>
	public static async Task<PreviewDocset> CreateAsync(BuildContext template, PreviewDocsetOptions options, Cancel ctx)
	{
		// The set lives in memory, so a preview writes nothing to disk and two previews cannot see each other's files.
		var fileSystem = new MockFileSystem();
		var root = fileSystem.DirectoryInfo.New(
			fileSystem.Path.Combine(fileSystem.Path.GetPathRoot(Environment.CurrentDirectory)!, "style-guide")
		);
		root.Create();
		// A bare .git folder anchors the checkout, and the git information is made up so the header has a deployment to show.
		_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.Combine(root.FullName, ".git"));
		var docs = fileSystem.Path.Combine(root.FullName, "docs");
		Write(fileSystem, docs, "docset.yml", PreviewSamples.DocSet(options.Branded) + ExtraToc(options.ExtraPages.Keys));
		Write(fileSystem, docs, "index.md", PreviewSamples.IndexPage(options.Title, options.Description));
		Write(fileSystem, docs, "kitchen-sink.md", PreviewSamples.KitchenSink);
		Write(fileSystem, docs, "product.md", PreviewSamples.Product);
		Write(fileSystem, docs, "landing.md", PreviewSamples.Landing);
		Write(fileSystem, docs, "archive.md", PreviewSamples.Archive);
		Write(fileSystem, docs, "not-found.md", PreviewSamples.NotFound);
		Write(fileSystem, docs, "search.md", PreviewSamples.Search);
		Write(fileSystem, docs, "guides/index.md", PreviewSamples.GuideIndex);
		Write(fileSystem, docs, "guides/install.md", PreviewSamples.GuideInstall);
		Write(fileSystem, docs, "guides/configure.md", PreviewSamples.GuideConfigure);
		Write(fileSystem, docs, "guides/deploy/index.md", PreviewSamples.DeployIndex);
		Write(fileSystem, docs, "guides/deploy/cloud/index.md", PreviewSamples.DeployCloudIndex);
		Write(fileSystem, docs, "guides/deploy/cloud/aws/index.md", PreviewSamples.DeployAwsIndex);
		Write(fileSystem, docs, "guides/deploy/cloud/aws/networking/index.md", PreviewSamples.DeployNetworkingIndex);
		Write(fileSystem, docs, "guides/deploy/cloud/aws/networking/private-link.md", PreviewSamples.DeployPrivateLink);
		foreach (var (name, markdown) in options.ExtraPages)
			Write(fileSystem, docs, $"extra/{name}.md", markdown);
		foreach (var (path, content) in options.ExtraFiles)
			Write(fileSystem, docs, $"extra/{path}", content);

		var configuration = new ConfigurationContext
		{
			Catalog = template.Catalog,
			ConfigurationFileProvider = template.ConfigurationFileProvider,
			Endpoints = template.Endpoints,
			SearchTuning = template.SearchTuning
		};
		var docFs = DocumentationFileSystem.Resolve(
			fileSystem.DirectoryInfo.New(docs),
			new DocumentationScopeOptions
			{
				Inner = fileSystem,
				Git = new GitCheckoutInformation
				{
					Branch = "main",
					Remote = "https://github.com/acme/lorem-ipsum.git",
					Ref = "45954b6e0b1d4b0d8f5c6c0c3f1b4a5d9a7c2e11",
					RepositoryName = options.RepositoryName,
					GitHubRef = "refs/pull/42/merge"
				}
			}
		);
		var context = new BuildContext(new DiagnosticsCollector([]), docFs, configuration, EmptyEnvironmentVariables.Instance)
		{
			BuildType = options.BuildType
		};
		context.OverrideFeatures(f => f.With("navigation-preview", options.NavigationPreview));

		var set = new DocumentationSet(context, NullLoggerFactory.Instance, NoopCrossLinkResolver.Instance);
		if (options.BuildType == BuildType.Assembler && options.NavigationHtml is null)
			PreviewNavigation.UnderSite(set.Navigation);
		var generator = new DocumentationGenerator(
			set,
			NullLoggerFactory.Instance,
			navigationHtmlWriter: options.NavigationHtml is { } html ? new FixedNavigationWriter(html) : null,
			pageViewFactory: options.PageViewFactory
		);
		await generator.ResolveDirectoryTree(ctx);
		return new PreviewDocset(fileSystem, generator);
	}

	private static string ExtraToc(IEnumerable<string> names) =>
		names.ToArray() is { Length: > 0 } pages
			? "\n  - folder: extra\n    children:\n" + string.Join('\n', pages.Select(name => $"      - file: {name}.md"))
			: string.Empty;

	private static void Write(IFileSystem fileSystem, string docs, string relative, string content)
	{
		var path = fileSystem.Path.Combine(docs, relative);
		_ = fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(path)!);
		fileSystem.File.WriteAllText(path, content);
	}

	// The set keys its files by full path, which uses the platform's separator, so a path written with slashes must be converted.
	private MarkdownFile File(string relativePath) =>
		_generator.DocumentationSet.TryFindDocumentByRelativePath(relativePath.Replace('/', Path.DirectorySeparatorChar)) as MarkdownFile
			?? throw new InvalidOperationException($"The sample page {relativePath} was not found.");

	/// <summary>The whole page as the isolated build writes it.</summary>
	/// <summary>The set's own navigation, for building a Codex out of several sets.</summary>
	public Elastic.Documentation.Navigation.Isolated.Node.IDocumentationSetNavigation Navigation => _generator.DocumentationSet.Navigation;

	/// <summary>The context the set was built in.</summary>
	public BuildContext Context => _generator.DocumentationSet.Context;

	public async Task<string> RenderPageAsync(string relativePath, Cancel ctx) =>
		InlineDiagrams((await _generator.RenderLayout(File(relativePath), ctx)).Html);

	/// <summary>A build writes each diagram next to its page, which the style guide does not serve, so the pictures travel inside the page.</summary>
	private string InlineDiagrams(string html) =>
		DiagramSource().Replace(html, match =>
		{
			var file = _fileSystem
				.Directory
				.EnumerateFiles(Context.OutputDirectory.FullName, match.Groups["file"].Value, SearchOption.AllDirectories)
				.FirstOrDefault();
			return file is null
				? match.Value
				: $"{match.Groups["attribute"].Value}=\"data:image/svg+xml;base64,{Convert.ToBase64String(_fileSystem.File.ReadAllBytes(file))}\"";
		});

	[GeneratedRegex(@"(?<attribute>data-src|src)=""[^""]*/(?<file>[^""/]+\.svg)""", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex DiagramSource();

	/// <summary>Only the article, as the Markdown renderer writes it, for dropping into another build's layout.</summary>
	public async Task<string> RenderArticleAsync(string relativePath, Cancel ctx)
	{
		var markdown = File(relativePath);
		var document = await markdown.ParseFullAsync(_generator.DocumentationSet.TryFindDocumentByRelativePath, ctx);
		return MarkdownFile.CreateHtml(document);
	}

	// Nothing is on disk, so there is nothing to remove.
	public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>A navigation writer that always writes the same tree.</summary>
internal sealed class FixedNavigationWriter(string html) : INavigationHtmlWriter
{
	public Task<NavigationRenderResult> RenderNavigation(
		Elastic.Documentation.Navigation.IRootNavigationItem<Elastic.Documentation.Navigation.INavigationModel, Elastic.Documentation.Navigation.INavigationItem> currentRootNavigation,
		Elastic.Documentation.Navigation.INavigationItem currentNavigationItem,
		Cancel ctx = default
	) => Task.FromResult(new NavigationRenderResult { Html = html, Id = "style-guide-fixed" });
}
