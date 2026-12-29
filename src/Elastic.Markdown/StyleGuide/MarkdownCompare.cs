// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Site.Components;
using Elastic.Documentation.Site.Components.Cards.Card;
using Elastic.Documentation.Site.Components.Cards.LinkTile;
using Elastic.Documentation.Site.Components.Primitives.Kbd;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Markdown.Components.Admonition;
using Elastic.Markdown.Components.AppliesSwitch;
using Elastic.Markdown.Components.ButtonGroup;
using Elastic.Markdown.Components.CodeBlock;
using Elastic.Markdown.Components.Disclosure;
using Elastic.Markdown.Components.Image;
using Elastic.Markdown.Components.PageCard;
using Elastic.Markdown.Components.Prose;
using Elastic.Markdown.Components.Stepper;
using Elastic.Markdown.Components.Table;
using Elastic.Markdown.Components.Tabs;
using Elastic.Markdown.Components.VectorSizing;

namespace Elastic.Markdown.StyleGuide;

/// <summary>
/// The style guide's page of Markdown components. Each row shows the guide's example of a component next to the same component
/// written in Markdown and rendered by the real pipeline, so a difference between the two is visible at a glance.
/// </summary>
public static class MarkdownCompare
{
	public const string Slug = "markdown-compare";

	private sealed record Row(string Key, string Title, string Intro, ComponentSection? Guide, string Markdown);

	private static readonly Row[] Rows =
	[
		new(
			"admonition",
			"Admonitions",
			"Callouts in the five tones.",
			AdmonitionExamples.Admonitions,
			"""
			# Admonitions

			:::{note}
			A note.
			:::

			:::{tip}
			A tip.
			:::

			:::{important}
			Something important.
			:::

			:::{warning}
			A warning.
			:::

			:::{danger}
			Take care.
			:::
			"""
		),
		new(
			"dropdown",
			"Dropdown",
			"A disclosure, closed and open.",
			DisclosureExamples.Disclosures,
			"""
			# Dropdown

			:::{dropdown} A closed dropdown
			The content.
			:::

			:::{dropdown} An open dropdown
			:open:

			The content.
			:::
			"""
		),
		new(
			"stepper",
			"Stepper",
			"Numbered steps.",
			StepperExamples.Steppers,
			"""
			# Stepper

			## Set up

			::::{stepper}

			:::{step} Install
			Install the package.
			:::

			:::{step} Configure
			Set the options.
			:::

			:::{step} Run
			Start it.
			:::

			::::
			"""
		),
		new(
			"tabs",
			"Tabs",
			"A tab set.",
			TabsExamples.Tabs,
			"""
			# Tabs

			::::{tab-set}
			:::{tab-item} First
			The first tab.
			:::
			:::{tab-item} Second
			The second tab.
			:::
			::::
			"""
		),
		new(
			"button",
			"Button directive",
			"Buttons are the design guide's buttons. The real ones should look and move the same.",
			ButtonDirectiveExamples.Buttons,
			"""
			# Buttons

			:::{button}
			[Get started](index.md)
			:::

			:::{button}
			:type: secondary

			[View the docs](index.md)
			:::

			::::{button-group}
			:::{button}
			[One](index.md)
			:::
			:::{button}
			:type: secondary

			[Two](index.md)
			:::
			::::
			"""
		),
		new(
			"code",
			"Code blocks",
			"Highlighted code and a diff.",
			CodeBlockExamples.CodeBlocks,
			"""
			# Code

			```json
			{ "query": { "match": { "title": "lorem" } } }
			```

			```diff
			- old line
			+ new line
			```
			"""
		),
		new(
			"callouts",
			"Code callouts",
			"A code block with numbered callouts and the list that explains them. The guide's code example has callouts too.",
			CodeBlockExamples.CodeBlocks,
			"""
			# Callouts

			```json
			{
			  "query": {
			    "match": { "title": "lorem" } <1>
			  },
			  "size": 10 <2>
			}
			```
			1. Match the title field.
			2. Return ten hits.
			"""
		),
		new(
			"table",
			"Table",
			"A table in a card.",
			TableExamples.Tables,
			"""
			# Table

			| Setting | Default | Notes |
			| --- | --- | --- |
			| `number_of_shards` | 1 | Fixed at index creation. |
			| `number_of_replicas` | 1 | Can change at any time. |
			| `refresh_interval` | 1s | Set to `-1` to turn refresh off. |
			"""
		),
		new(
			"applies-switch",
			"Applies switch",
			"Content that changes with the deployment or version.",
			AppliesSwitchExamples.Switches,
			"""
			# Applies switch

			::::{applies-switch}

			:::{applies-item} serverless: ga
			Content for Serverless.
			:::

			:::{applies-item} stack: ga 9.0+
			Content for the Stack.
			:::

			::::
			"""
		),
		new(
			"kbd",
			"Keyboard keys",
			"The kbd role.",
			KbdExamples.Keys,
			"""
			# Keys

			Press {kbd}`enter` to submit, or {kbd}`cmd+shift+enter` to run all.
			"""
		),
		new(
			"prose",
			"Prose",
			"Headings, lists, quotes and definition lists.",
			ProseExamples.Articles,
			"""
			# Prose

			## Index a document

			Send a `PUT` request to add a document. The [index API](index.md) creates the index if it does not exist.

			* Documents are JSON.
			* Each document has an **id**.
			  * You can set it yourself.

			1. Create the index.
			2. Add documents.
			3. Search.

			> Mappings define how fields are stored and indexed.

			### Settings

			Shard
			:   A unit of storage and search.

			- [x] Done
			- [ ] To do
			"""
		),
		new(
			"image",
			"Images",
			"A Markdown image and the image directive.",
			ImageExamples.Images,
			"""
			# Images

			![A placeholder](placeholder.svg)

			:::{image} placeholder.svg
			:alt: A placeholder with a width
			:width: 250px
			:::
			"""
		),
		new(
			"carousel",
			"Carousel",
			"Images in a carousel. The guide's image section has one too.",
			ImageExamples.Images,
			"""
			# Carousel

			::::{carousel}
			:id: compare-carousel
			:max-height: small

			:::{image} placeholder.svg
			:alt: First image
			:title: First image title
			:::

			:::{image} placeholder-two.svg
			:alt: Second image
			:title: Second image title
			:::
			::::
			"""
		),
		new(
			"link-card",
			"Link card",
			"A card with a title, a description and links.",
			LinkTileExamples.Tiles,
			"""
			# Link card

			:::{link-card}
			title: Writing content
			link: index.md
			description: Author a page, add links, and preview it locally.
			links:
			  - label: Pages and links
			    url: index.md
			  - label: Syntax guide
			    url: index.md
			:::
			"""
		),
		new(
			"card-group",
			"Card group",
			"A titled group of link cards.",
			CardExamples.Cards,
			"""
			# Card group

			::::{card-group}
			:title: Install and administer
			:id: install

			:::{link-card}
			title: Self-managed
			link: index.md
			description: Run on your own infrastructure.
			:::

			:::{link-card}
			title: Serve locally
			link: index.md
			description: Preview the site while you write.
			:::
			::::
			"""
		),
		new(
			"hero",
			"Hero",
			"The hub hero. The guide draws heroes on its Heroes page, not as a component.",
			null,
			"""
			# Hero

			:::{hero}
			:icon: elasticsearch
			:title: Elasticsearch documentation hub
			:description: The distributed search and analytics engine.
			:primary-action: [Install Elasticsearch](index.md)
			:secondary-action: [Get started](index.md)
			:::
			"""
		),
		new(
			"explore",
			"Explore",
			"A section of card groups.",
			null,
			"""
			# Explore

			:::::{explore}
			:id: explore
			:title: Explore the docs toolchain
			:intro: Find what you need, organized by task.

			::::{card-group}
			:title: Quick links
			:id: quick-links

			:::{link-card}
			title: Releases and APIs
			links:
			  - label: Exporters
			    url: index.md
			  - label: API reference
			    url: index.md
			:::
			::::
			:::::
			"""
		),
		new(
			"get-started",
			"Get started",
			"Numbered steps with options.",
			null,
			"""
			# Get started

			:::{get-started}
			title: Get started in 2 steps
			intro: Install, then write your first page.
			steps:
			  - title: Install
			    options:
			      - label: Install locally
			        description: Install the CLI on your machine.
			        code: curl -sSL https://example.com/install | sh
			        language: sh
			  - title: Write your first page
			    description: Author Markdown and preview it.
			:::
			"""
		),
		new(
			"on-this-page",
			"On this page",
			"A hub's list of its own sections.",
			null,
			"""
			# On this page

			:::{on-this-page}
			:::

			## First section

			Lorem ipsum.

			## Second section

			Dolor sit amet.
			"""
		),
		new(
			"csv-include",
			"CSV include",
			"A CSV file as a table, with and without a caption.",
			null,
			"""
			# CSV

			:::{csv-include} sample.csv
			:caption: Sample users
			:::
			"""
		),
		new(
			"include",
			"Include",
			"A snippet from another file.",
			null,
			"""
			# Include

			:::{include} _snippets/snippet.md
			:::
			"""
		),
		new(
			"math",
			"Math",
			"The math role and directive.",
			null,
			"""
			# Math

			Inline {math}`a^2 + b^2 = c^2` in a sentence.

			:::{math}
			\int_{-\infty}^{\infty} e^{-x^2} dx = \sqrt{\pi}
			:::
			"""
		),
		new(
			"icons",
			"Icons",
			"The icon role in a heading, a sentence and a list.",
			null,
			"""
			# Icons

			## Settings {icon}`gear`

			* {icon}`check` Task one completed
			* {icon}`cross` Task two pending
			"""
		),
		new(
			"applies",
			"Applies to",
			"The inline role and the section directive.",
			null,
			"""
			# Applies to

			## A section

			```{applies_to}
			stack: ga 9.0
			serverless: ga
			```

			A line with {applies_to}`stack: preview 9.1` inline.
			"""
		),
		new(
			"cli-modifiers",
			"CLI modifiers",
			"The pills that mark what a command does.",
			null,
			"""
			# CLI modifiers

			:::{cli-modifiers}
			:destructive:
			:requires-confirmation:
			:requires-auth:
			:idempotent:
			:scope: global
			:streaming:
			:long-running:
			:::
			"""
		),
		new(
			"footnotes",
			"Footnotes",
			"A footnote and its note.",
			null,
			"""
			# Footnotes

			A claim[^1] and another.[^note]

			[^1]: The first footnote.
			[^note]: A named footnote.
			"""
		),
		new(
			"diagram",
			"Diagram",
			"A mermaid diagram.",
			null,
			"""
			# Diagram

			```mermaid
			flowchart LR
			    A[Start]:::note --> B{Decided?}:::warning
			    B -->|Yes| C[Deploy]:::success
			    B -->|No| D[Rollback]:::error
			```
			"""
		),
		new(
			"page-card",
			"Page card",
			"A card that links to a page.",
			PageCardExamples.Cards,
			"""
			# Page card

			:::{page-card} [Admonitions](index.md)
			Callout boxes for notes, warnings and tips.
			:::

			:::{page-card} [Release notes](index.md)
			:::
			"""
		),
		new(
			"agent-skill",
			"Agent skill",
			"No guide entry yet.",
			null,
			"""
			# Agent skill

			:::{agent-skill}
			:url: https://github.com/elastic/agent-skills@elasticsearch-esql
			:::
			"""
		),
		new(
			"calculator",
			"Vector sizing calculator",
			"The calculator's shell.",
			VectorSizingExamples.Calculators,
			"""
			# Calculator

			:::{vector-sizing-calculator}
			:::
			"""
		)
	];

	private static readonly Dictionary<string, string> Files = new()
	{
		["placeholder.svg"] = Placeholder("#4f6bed", "#14b8a6"),
		["placeholder-two.svg"] = Placeholder("#a855f7", "#f59e0b"),
		["sample.csv"] = "name,role,team\nAda,Engineer,Search\nGrace,Writer,Docs\nLinus,Reviewer,Platform\n",
		["_snippets/snippet.md"] = ":::{tip}\nThis text comes from an included file.\n:::\n"
	};

	private static string Placeholder(string from, string to) =>
		$"""<svg xmlns="http://www.w3.org/2000/svg" width="640" height="360" viewBox="0 0 640 360"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{from}"/><stop offset="1" stop-color="{to}"/></linearGradient></defs><rect width="640" height="360" fill="url(#g)"/></svg>""";

	/// <summary>Adds the page's rows to the style guide. The real side is rendered once, on first use, from a sample set the template lends its configuration to.</summary>
	public static void Register(BuildContext template)
	{
		var rendered = new Lazy<Task<IReadOnlyDictionary<string, string>>>(() => RenderRowsAsync(template));
		StyleGuideCatalog.Add(
			Slug,
			Rows.Select(
				row => new ComponentSection(
					row.Title,
					row.Intro,
					$"compare-{row.Key}",
					[
						GuideSide(row),
						ComponentExample.FromHtml(
							"Markdown",
							row.Markdown,
							async ctx => (await rendered.Value.WaitAsync(ctx).ConfigureAwait(false))[row.Key]
						)
					]
				)
			).ToArray()
		);
	}

	private static ComponentExample GuideSide(Row row) =>
		row.Guide is null
			? ComponentExample.FromHtml(
				"Design guide",
				"No guide entry",
				_ => Task.FromResult("<p><em>The guide has no entry for this component.</em></p>")
			)
			: ComponentExample.FromHtml("Design guide", $"{row.Guide.Title}: {row.Guide.Examples.Count} examples", async ctx =>
			{
				var parts = new List<string>();
				foreach (var example in row.Guide.Examples)
					parts.Add(await example.RenderAsync(ctx).ConfigureAwait(false));
				return string.Join('\n', parts);
			});

	// The guide does not serve the sample set's files, so the pictures travel inside the page, as the preview's diagrams do.
	private static string InlineImages(string html)
	{
		foreach (var (name, svg) in Files.Where(f => f.Key.EndsWith(".svg", StringComparison.Ordinal)))
		{
			var data = "data:image/svg+xml;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg));
			html = Regex.Replace(
				html,
				"(data-src|src)=\"[^\"]*" + Regex.Escape(name) + "\"",
				$"$1=\"{data}\"",
				RegexOptions.None,
				RegexTimeouts.MatchTimeout
			);
		}
		return html;
	}

	private static async Task<IReadOnlyDictionary<string, string>> RenderRowsAsync(BuildContext template)
	{
		var options = new PreviewDocsetOptions { ExtraPages = Rows.ToDictionary(r => r.Key, r => r.Markdown), ExtraFiles = Files };
		await using var docset = await PreviewDocset.CreateAsync(template, options, Cancel.None).ConfigureAwait(false);
		var result = new Dictionary<string, string>();
		foreach (var row in Rows)
		{
			var article = await docset.RenderArticleAsync($"extra/{row.Key}.md", Cancel.None).ConfigureAwait(false);
			result[row.Key] = "<article class=\"prose\" data-highlight>" + InlineImages(article) + "</article>";
		}
		return result;
	}
}
