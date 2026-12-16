// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Operations;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.Navigation;
using Elastic.Documentation.Site.StyleGuide;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.ApiExplorer.StyleGuide;

/// <summary>
/// The API pages of the style guide's previews. A made-up spec goes through the real generator, navigation and views, so the
/// catalog, an API's landing page and its operation pages are the pages a build writes, around placeholder content.
/// </summary>
public static class ApiStyleGuidePreviews
{
	public static IReadOnlyList<string> Ids { get; } =
	[
		"api-catalog",
		"api-product",
		"api-group",
		"api-operation",
		"api-operation-plain",
		"api-operation-deprecated",
		"api-operation-union",
		"api-operation-auth",
		"api-schema",
		"api-structural-auth",
		"api-structural-servers",
		"api-operation-older-major",
		"api-operation-next"
	];

	private sealed class PassthroughMarkdown : IMarkdownStringRenderer
	{
		public string Render(string markdown, IFileInfo? source) => $"<p>{System.Net.WebUtility.HtmlEncode(markdown)}</p>";
	}

	/// <summary>Renders a preview as a complete HTML document, or <c>null</c> when the id is unknown.</summary>
	/// <param name="template">The context of the running site. A copy of it, with the new design on or off as asked, renders the pages.</param>
	public static async Task<string?> RenderAsync(
		PreviewRequest request,
		BuildContext template,
		EmbeddedOrPhysicalFileProvider staticFiles,
		Cancel ctx = default
	)
	{
		var id = request.Id;
		if (!Ids.Contains(id))
			return null;

		var context = Context(template, request.NavigationPreview);
		var markdown = new PassthroughMarkdown();
		var collector = new DiagnosticsCollector([]);
		using var spec = new MemoryStream(Encoding.UTF8.GetBytes(LoremApiSpec.Json));
		var document = await OpenApiReader.Instance.ReadAsync(spec, LoremApiSpec.FileName, collector)
			?? throw new InvalidOperationException("The placeholder API spec could not be read.");

		var generator = new OpenApiGenerator(NullLoggerFactory.Instance, context, markdown);
		var navigation = generator.CreateNavigation("lorem", document);
		var hashes = new StaticFileContentHashProvider(staticFiles);

		return id == "api-catalog"
			? await RenderCatalogAsync(context, markdown, hashes, ctx)
			: await RenderPageAsync(context, document, navigation, markdown, hashes, request, ctx);
	}

	private static BuildContext Context(BuildContext template, bool navigationPreview)
	{
		var configuration = new ConfigurationContext
		{
			Catalog = template.Catalog,
			ConfigurationFileProvider = template.ConfigurationFileProvider,
			Endpoints = template.Endpoints,
			SearchTuning = template.SearchTuning
		};
		// The API reference is part of the assembled site, so its pages are written with the assembler chrome.
		var context = new BuildContext(template.Collector, template.FileSystem, configuration) { BuildType = BuildType.Assembler };
		context.OverrideFeatures(f => f.With("navigation-preview", navigationPreview));
		return context;
	}

	private static async Task<string> RenderCatalogAsync(
		BuildContext context,
		IMarkdownStringRenderer markdown,
		StaticFileContentHashProvider hashes,
		Cancel ctx
	)
	{
		// The grouping, the featured cards and the icons follow the keys of the real catalog, so these are its names with made-up descriptions.
		static ApiCatalogEntry Entry(string key, string title, string product) =>
			new(
				key,
				title,
				$"/api/{key}/",
				product,
				"Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua."
			);

		ApiCatalogEntry[] entries =
		[
			Entry("elasticsearch", "Elasticsearch API", "elasticsearch"),
			Entry("kibana", "Kibana APIs", "kibana"),
			Entry("logstash", "Logstash APIs", "logstash"),
			Entry("elasticsearch-serverless", "Elasticsearch Serverless API", "elasticsearch"),
			Entry("kibana-serverless", "Kibana Serverless APIs", "kibana"),
			Entry("cloud", "Elastic Cloud API", "cloud-hosted"),
			Entry("cloud-billing", "Cloud Billing API", "cloud-hosted"),
			Entry("cloud-connect", "Elastic Cloud Connected API", "cloud-hosted"),
			Entry("cloud-enterprise", "Elastic Cloud Enterprise API", "cloud-enterprise"),
			Entry("cloud-serverless", "Elastic Cloud Serverless API", "cloud-serverless")
		];
		var navigation = new ApiCatalogNavigationItem("/api/", entries);
		var document = new Microsoft.OpenApi.OpenApiDocument
		{
			Info = new Microsoft.OpenApi.OpenApiInfo { Title = ApiCatalog.PageTitle, Version = "1.0" }
		};
		var renderContext = new ApiRenderContext(context, document, hashes)
		{
			NavigationHtml = string.Empty,
			CurrentNavigation = navigation.Index,
			SiteTopNav = PreviewNavigation.TopNav,
			MarkdownRenderer = markdown
		};
		var page = navigation.Index.Model;
		return await WriteAsync(stream => page.RenderAsync(stream, renderContext, ctx));
	}

	private static async Task<string?> RenderPageAsync(
		BuildContext context,
		Microsoft.OpenApi.OpenApiDocument document,
		LandingNavigationItem navigation,
		IMarkdownStringRenderer markdown,
		StaticFileContentHashProvider hashes,
		PreviewRequest request,
		Cancel ctx
	)
	{
		var id = request.Id;
		INavigationItem? current = id switch
		{
			"api-product" or "api-schema" or "api-structural-auth" or "api-structural-servers" => navigation,
			"api-group" => Tags(navigation).FirstOrDefault(),
			"api-operation" or "api-operation-older-major" or "api-operation-next" =>
				Operations(navigation).FirstOrDefault(o => o.Model.Operation.OperationId == "search"),
			"api-operation-deprecated" => Operations(navigation).FirstOrDefault(o => o.Model.Operation.OperationId == "mapping"),
			"api-operation-auth" => Operations(navigation).FirstOrDefault(o => o.Model.Operation.OperationId == "health"),
			"api-operation-union" => Operations(navigation).FirstOrDefault(o => o.Model.Operation.OperationId == "bulk"),
			_ => Operations(navigation).FirstOrDefault(o => o.Model.Operation.OperationId == "get")
		};
		if (current is null)
			return null;

		// A real API has several versions, so its tree opens with a version switcher; the generator builds it the same way.
		var (pageType, selected) = id switch
		{
			"api-operation-older-major" => (ApiPageType.OlderMajor, "8"),
			"api-operation-next" => (ApiPageType.Unreleased, "main"),
			_ => (ApiPageType.Versionless, "9")
		};
		// Each version links to the preview of the same operation in that version, because the lorem API is not served.
		// The link keeps the flag, so the reader stays on the design they came in on.
		var flags = request.NavigationPreview ? string.Empty : "?flags=off";
		ApiVersionSwitcherItem[] versions =
		[
			new("main", "Next (unreleased)", $"{StyleGuidePreviewCatalog.Route}/api-operation-next{flags}", selected == "main", "Next"),
			new("9", "v9 (latest)", $"{StyleGuidePreviewCatalog.Route}/api-operation{flags}", selected == "9", "v9"),
			new("8", "v8", $"{StyleGuidePreviewCatalog.Route}/api-operation-older-major{flags}", selected == "8", "v8")
		];
		var renderer = new IsolatedBuildNavigationHtmlWriter(
			context,
			navigation,
			[.. versions.Select(v => new NavigationSelectOption(v.Label, v.Url, v.Selected))],
			suppressNavigationDropdown: true
		);
		var rendered = await renderer.RenderNavigation(current.NavigationRoot, current, ctx);
		var renderContext = new ApiRenderContext(context, document, hashes)
		{
			NavigationHtml = rendered.Html,
			CurrentNavigation = current,
			MarkdownRenderer = markdown,
			SiteTopNav = PreviewNavigation.TopNav,
			VersionSwitcherItems = versions,
			PageType = pageType,
			Moniker = selected,
			DefaultMoniker = "9",
			CurrentApiKey = "lorem"
		};

		IApiModel model = id == "api-schema"
			&& document.Components?.Schemas is { } schemas
			&& schemas.TryGetValue("SearchRequest", out var schema)
			? new Elastic.ApiExplorer.Types.ApiSchema("SearchRequest", "SearchRequest", "Types", schema)
			: id == "api-structural-auth"
				? new Elastic.ApiExplorer.Structural.ApiStructuralPage(Elastic.ApiExplorer.Structural.ApiStructuralKind.Authentication)
				: id == "api-structural-servers"
					? new Elastic.ApiExplorer.Structural.ApiStructuralPage(Elastic.ApiExplorer.Structural.ApiStructuralKind.Servers)
					: current switch
					{
						OperationNavigationItem operation => operation.Model,
						TagNavigationItem tag => tag.Index.Model,
						_ => navigation.Index.Model
					};
		var pageModel = model.CreatePageModel(renderContext);
		return await WriteAsync(stream => model.RenderAsync(stream, renderContext, pageModel, ctx));
	}

	private static IEnumerable<TagNavigationItem> Tags(INavigationItem item)
	{
		if (item is TagNavigationItem tag)
			yield return tag;
		if (item is not INodeNavigationItem<INavigationModel, INavigationItem> node)
			yield break;
		foreach (var child in node.NavigationItems)
		{
			foreach (var found in Tags(child))
				yield return found;
		}
	}

	private static IEnumerable<OperationNavigationItem> Operations(INavigationItem item)
	{
		if (item is OperationNavigationItem operation)
			yield return operation;
		if (item is not INodeNavigationItem<INavigationModel, INavigationItem> node)
			yield break;
		foreach (var child in node.NavigationItems)
		{
			foreach (var found in Operations(child))
				yield return found;
		}
	}

	// The views write to a file stream, so a page is rendered to a file of an in-memory file system and read back.
	private static async Task<string> WriteAsync(Func<FileSystemStream, Task> render)
	{
		var fileSystem = new MockFileSystem();
		var directory = fileSystem.Directory.GetCurrentDirectory();
		_ = fileSystem.Directory.CreateDirectory(directory);
		var path = fileSystem.Path.Combine(directory, "style-guide-api.html");
		await using (var stream = fileSystem.FileStream.New(path, FileMode.Create))
			await render(stream);
		return await fileSystem.File.ReadAllTextAsync(path);
	}
}
