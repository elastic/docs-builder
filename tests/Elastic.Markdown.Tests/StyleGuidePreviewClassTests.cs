// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Site.StyleGuide;

namespace Elastic.Markdown.Tests;

public partial class StyleGuidePreviewClassTests
{
	// Classes that are contracts with other tools rather than styling, as in the component example tests.
	private static readonly HashSet<string> MarkerClasses = ["notranslate", "hljs"];

	// The body of every flag-on page still carries Tailwind utilities and the build-type markers from the legacy layout. They are
	// allowed on any page, and have to go when the layout stops writing them.
	private static readonly HashSet<string> EveryPage =
	[
		"group/body",
		"h-screen",
		"has-[#primary-nav-hamburger:checked]:overflow-hidden",
		"min-h-screen",
		"text-ink",
		"navigation-preview",
		"elastic",
		"build-type-isolated",
		"build-type-assembler",
		"build-type-codex"
	];

	// Classes the markup of a flag-on page still uses that no design-system stylesheet defines yet, by preview. The list only shrinks:
	// a class that gets a rule is removed from it (the test says so), and a new undefined class fails the test.
	private static readonly Dictionary<string, string[]> KnownGaps = new(StringComparer.Ordinal)
	{
		["api-catalog"] =
		[
			"api-catalog-featured",
			"api-catalog-finder",
			"api-catalog-shell",
			"mb-4",
			"min-[1024px]:grid-cols-3",
			"mt-0.5",
			"sm:grid-cols-2"
		],
		["api-operation"] =
		[
			"api-code-carousel-card-note",
			"api-examples",
			"api-expand-standalone",
			"api-expand-toggle",
			"api-param-summary-list",
			"api-rail-fact",
			"api-rail-fact-list",
			"api-rail-facts",
			"api-rail-facts--inline",
			"api-rail-facts--rail",
			"api-rail-request",
			"api-server",
			"api-server-field",
			"api-url-param",
			"content-container",
			"copybtn--in-header",
			"example-media-body",
			"example-response-panel",
			"has-children",
			"highlight-console",
			"highlight-curl",
			"highlight-json",
			"responses-block",
			"schema-type-group",
			"toggle-label"
		],
		["api-operation-next"] =
		[
			"api-code-carousel-card-note",
			"api-examples",
			"api-expand-standalone",
			"api-expand-toggle",
			"api-param-summary-list",
			"api-rail-fact",
			"api-rail-fact-list",
			"api-rail-facts",
			"api-rail-facts--inline",
			"api-rail-facts--rail",
			"api-rail-request",
			"api-server",
			"api-server-field",
			"api-url-param",
			"content-container",
			"copybtn--in-header",
			"example-media-body",
			"example-response-panel",
			"has-children",
			"highlight-console",
			"highlight-curl",
			"highlight-json",
			"responses-block",
			"schema-type-group",
			"toggle-label"
		],
		["api-operation-older-major"] =
		[
			"api-code-carousel-card-note",
			"api-examples",
			"api-expand-standalone",
			"api-expand-toggle",
			"api-param-summary-list",
			"api-rail-fact",
			"api-rail-fact-list",
			"api-rail-facts",
			"api-rail-facts--inline",
			"api-rail-facts--rail",
			"api-rail-request",
			"api-server",
			"api-server-field",
			"api-url-param",
			"content-container",
			"copybtn--in-header",
			"example-media-body",
			"example-response-panel",
			"has-children",
			"highlight-console",
			"highlight-curl",
			"highlight-json",
			"responses-block",
			"schema-type-group",
			"toggle-label"
		],
		["api-operation-plain"] =
		[
			"api-code-carousel-card-note",
			"api-examples",
			"api-expand-standalone",
			"api-expand-toggle",
			"api-param-summary-list",
			"api-rail-fact",
			"api-rail-fact-list",
			"api-rail-facts",
			"api-rail-facts--inline",
			"api-rail-facts--rail",
			"api-rail-request",
			"api-server",
			"api-server-field",
			"api-url-param",
			"content-container",
			"copybtn--in-header",
			"example-media-body",
			"example-response-panel",
			"highlight-console",
			"highlight-curl",
			"highlight-json",
			"responses-block"
		],
		["api-product"] =
		[
			"absolute",
			"api-rail-fact",
			"api-rail-fact-list",
			"api-rail-facts",
			"api-rail-facts--inline",
			"api-rail-facts--rail",
			"api-server",
			"api-server-field",
			"bg-blue-elastic",
			"block",
			"border-l-1",
			"border-l-grey-20",
			"content-container",
			"copybtn--in-header",
			"duration-200",
			"ease-out",
			"font-body",
			"h-0",
			"has-[.toc-current]:border-l-blue-elastic!",
			"has-[:hover]:border-l-grey-80",
			"inline-block",
			"items-center",
			"my-1.5",
			"page-toc",
			"relative",
			"toc-progress-container",
			"toc-progress-indicator",
			"top-0",
			"transition-[transform,height]",
			"w-[1px]"
		],
		["assembler-archive"] = ["archive__inner"],
		["assembler-landing"] = ["landing__art--calendar", "landing__grid", "landing__promos"],
		["assembler-not-found"] = ["page-message__art"],
		["assembler-product"] = ["doc-button-group", "doc-button-neutral", "get-started__text"],
		["codex-docs-group"] = ["site-header__logo"],
		["codex-docs-ungrouped"] = ["site-header__logo"],
		["codex-group"] = ["codex-hero__text", "site-header__logo"],
		["codex-landing"] = ["codex-hero__text", "codex-root-landing", "site-header__logo"],
		["isolated-directives"] = ["icon-search"],
	};

	private static readonly Lazy<HashSet<string>> DefinedClasses = new(ReadDefinedClasses);

	public static IEnumerable<string> PreviewIds() =>
		UiStateCatalog.All().Where(s => s.Kind == UiStateKind.Preview).Select(s => s.Id["preview/".Length..]);

	private static bool IsMarker(string name) =>
		MarkerClasses.Contains(name)
			|| name.StartsWith("language-", StringComparison.Ordinal)
			|| name.StartsWith("iubenda-", StringComparison.Ordinal);

	// Everything the design system bundle is built from: its own folder, its entry files and every component stylesheet.
	private static HashSet<string> ReadDefinedClasses()
	{
		var site = Path.Join(
			Paths.GetSolutionDirectory()?.FullName ?? throw new InvalidOperationException("Solution directory not found"),
			"src",
			"Elastic.Documentation.Site"
		);
		var assets = Path.Join(site, "Assets");
		var files = Directory
			.EnumerateFiles(Path.Join(assets, "ds"), "*.css", SearchOption.AllDirectories)
			.Concat(Directory.EnumerateFiles(Path.Join(site, "Components"), "*.css", SearchOption.AllDirectories))
			.Append(Path.Join(assets, "ds.css"))
			.Append(Path.Join(assets, "ds-guide.css"))
			.Append(Path.Join(assets, "tooltip.css"));
		return files.SelectMany(
			f => ClassSelector().Matches(CssComment().Replace(File.ReadAllText(f), string.Empty)).Select(m => m.Groups[1].Value)
		).ToHashSet(StringComparer.Ordinal);
	}

	private static IEnumerable<string> UsedClasses(string html) =>
		ClassAttribute()
			.Matches(html)
			.SelectMany(m => m.Groups[1].Value.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
			.Distinct(StringComparer.Ordinal);

	[Test]
	[MethodDataSource(nameof(PreviewIds))]
	public async Task Preview_WithTheDesignSystemOn_UsesOnlyClassesTheDesignSystemDefines(string id)
	{
		var html = await StyleGuidePreviewTests.RenderPreviewAsync(new PreviewRequest(id));
		var known = KnownGaps.GetValueOrDefault(id, []);

		var undefined = UsedClasses(html ?? string.Empty)
			.Where(c => !IsMarker(c) && !EveryPage.Contains(c) && !DefinedClasses.Value.Contains(c))
			.Order()
			.ToList();

		undefined
			.Except(known)
			.Should()
			.BeEmpty(
				$"every class a flag-on page emits must be styled by the design system; fix the markup or the stylesheet. Undefined: [{string.Join(", ", undefined)}]"
			);
		known.Except(undefined).Should().BeEmpty("these classes are defined now, so take them out of the known gaps");
	}

	[GeneratedRegex(@"\.([a-zA-Z_][\w-]*)", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex ClassSelector();

	[GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex CssComment();

	[GeneratedRegex(@"\sclass=""([^""]*)""", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex ClassAttribute();
}
