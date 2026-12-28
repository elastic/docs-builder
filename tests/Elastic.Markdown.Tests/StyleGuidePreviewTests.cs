// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.ApiExplorer.StyleGuide;
using Elastic.Codex.StyleGuide;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Markdown.StyleGuide;

namespace Elastic.Markdown.Tests;

public partial class StyleGuidePreviewTests
{
	// The template only lends its configuration to the sample documentation sets, so one instance serves every test. Building one
	// per test also left a temporary configuration directory behind for each of them.
	private static readonly Lazy<BuildContext> SharedTemplate = new(Template);

	private static BuildContext Template()
	{
		var realFs = new FileSystem();
		var invocation = realFs.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName);
		return new BuildContext(
			new DiagnosticsCollector([]),
			DocumentationFileSystem.Resolve(invocation),
			TestHelpers.CreateConfigurationContext(realFs)
		);
	}

	internal static async Task<string?> RenderPreviewAsync(PreviewRequest request)
	{
		var template = SharedTemplate.Value;
		using var provider = new EmbeddedOrPhysicalFileProvider(template);
		var ct = TestContext.Current!.Execution.CancellationToken;
		return await StyleGuidePreviews.RenderAsync(request, template, ct)
			?? await CodexStyleGuidePreviews.RenderAsync(request, template, provider, ct)
			?? await ApiStyleGuidePreviews.RenderAsync(request, template, provider, ct);
	}

	public static IEnumerable<string> FlagOffPreviews() =>
		UiStateCatalog.All().Where(s => s.Kind == UiStateKind.Preview && s.SupportsFlagOff).Select(s => s.Id["preview/".Length..]);

	public static IEnumerable<string> FlagOnlyPreviews() =>
		UiStateCatalog.All().Where(s => s.Kind == UiStateKind.Preview && !s.SupportsFlagOff).Select(s => s.Id["preview/".Length..]);

	// The features meta lists the flags a page was built with; with the design system off it must not name navigation-preview.
	private static bool NamesNavigationPreview(string html) =>
		FeaturesMeta().Match(html) is { Success: true } meta && meta.Groups[1].Value.Contains("navigation-preview");

	[Test]
	public void Catalog_ListsOnlyPreviewsThatCanBeRendered() =>
		StyleGuidePreviewCatalog
			.Entries
			.Select(e => e.Id)
			.Should()
			.BeEquivalentTo([.. StyleGuidePreviews.Ids, .. CodexStyleGuidePreviews.Ids, .. ApiStyleGuidePreviews.Ids]);

	[Test]
	[Arguments("isolated-article", "layout layout--three")]
	[Arguments("isolated-article", "deployment")]
	[Arguments("isolated-directives", "Every directive and role")]
	[Arguments("isolated-nested", "Amazon Web Services")]
	[Arguments("isolated-nested", "Private link")]
	[Arguments("assembler-nested", "Amazon Web Services")]
	[Arguments("isolated-directives", "admonition")]
	[Arguments("isolated-directives", "diagnostics__row")]
	[Arguments("api-catalog", "Elastic APIs")]
	[Arguments("api-product", "Lorem API")]
	[Arguments("api-operation", "Run a search")]
	[Arguments("api-operation-plain", "Get a document")]
	[Arguments("isolated-branded", "Lorem Ipsum Inc.")]
	[Arguments("assembler-article", "id=\"docs-bar\"")]
	[Arguments("assembler-article-island", "rail-head__level-name")]
	[Arguments("assembler-product", "hub-hero")]
	[Arguments("assembler-landing", "class=\"landing home layout layout--bands\"")]
	[Arguments("assembler-archive", "Archive")]
	[Arguments("assembler-not-found", "Page not found")]
	[Arguments("assembler-search", "search-page")]
	[Arguments("isolated-search", "search-page")]
	[Arguments("codex-landing", "codex-hero")]
	[Arguments("codex-landing", "Lorem Ipsum")]
	[Arguments("codex-landing", "data-codex-filter")]
	[Arguments("codex-landing", "id=\"codex-theme-menu\"")]
	[Arguments("codex-group", "codex-group__title")]
	[Arguments("codex-docs-group", "layout layout--three")]
	[Arguments("codex-docs-ungrouped", "layout layout--three")]
	public async Task Preview_RendersTheRealLayout(string id, string expected)
	{
		var html = await RenderPreviewAsync(id);

		html.Should().NotBeNull().And.Contain("<!DOCTYPE html>").And.Contain(expected);
		html.Should().Contain("ds.css").And.NotContain("styles.css");
	}

	[Test]
	[MethodDataSource(nameof(FlagOffPreviews))]
	public async Task Preview_WithTheDesignSystemOff_WritesTheLegacyPage(string id)
	{
		var html = await RenderPreviewAsync(new PreviewRequest(id, NavigationPreview: false));

		html.Should().NotBeNull().And.Contain("<!DOCTYPE html>");
		html.Should().Contain("styles.css").And.NotContain("ds.css");
		NamesNavigationPreview(html!).Should().BeFalse("the page was built without the flag");
	}

	[Test]
	[MethodDataSource(nameof(FlagOffPreviews))]
	public async Task Preview_WithTheDesignSystemOn_WritesTheDesignSystemPage(string id)
	{
		var html = await RenderPreviewAsync(new PreviewRequest(id));

		html.Should().NotBeNull().And.Contain("ds.css").And.NotContain("styles.css");
	}

	[Test]
	public void Catalog_NamesThePreviewsThatHaveNoLegacyCounterpart() =>
		FlagOnlyPreviews().Should().BeEquivalentTo(["assembler-article-island", "codex-docs-group"]);

	[Test]
	public void States_HaveUniqueIds() =>
		UiStateCatalog
			.All()
			.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
			.Where(g => g.Count() > 1)
			.Select(g => g.Key)
			.Should()
			.BeEmpty();

	[Test]
	public async Task AssemblerPage_HasTheSiteSectionsInItsDocsBar()
	{
		var html = await RenderPreviewAsync("assembler-article");

		html.Should().Contain("Guides").And.Contain("APIs").And.Contain("Products");
	}

	[Test]
	public async Task Directives_CarriesTheDiagramInsideThePage()
	{
		var html = await RenderPreviewAsync("isolated-directives");

		html.Should().Contain("src=\"data:image/svg+xml;base64,");
	}

	[Test]
	public async Task TopLevelPage_IsNeverAnIsland()
	{
		var top = await RenderPreviewAsync("assembler-article");
		var island = await RenderPreviewAsync("assembler-article-island");

		top.Should().NotContain("rail-head__levels");
		island.Should().Contain("rail-head__levels").And.Contain("rail-head__level-name");
	}

	[Test]
	public async Task CodexDocsPage_PutsTheGroupInTheTrailOnlyWhenThereIsOne()
	{
		var grouped = await RenderPreviewAsync("codex-docs-group");
		var ungrouped = await RenderPreviewAsync("codex-docs-ungrouped");

		ungrouped.Should().Contain("codex-trail");
		Crumbs(grouped).Should().Be(Crumbs(ungrouped) + 1, "the group adds one step to the trail");
	}

	private static int Crumbs(string? html) => BreadcrumbItemRegex().Count(html ?? string.Empty);

	[Test]
	public async Task UnknownPreview_IsNull() => (await RenderPreviewAsync("nope")).Should().BeNull();

	[System.Text.RegularExpressions.GeneratedRegex("name=\"docs:features\" content=\"([^\"]*)\"", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial System.Text.RegularExpressions.Regex FeaturesMeta();

	[System.Text.RegularExpressions.GeneratedRegex("breadcrumb__item", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial System.Text.RegularExpressions.Regex BreadcrumbItemRegex();
}
