// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration;
using Elastic.Documentation.Site.Components;
using Elastic.Documentation.Site.Components.Primitives.Kbd;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Markdown.Components.Admonition;
using Elastic.Markdown.Components.AppliesSwitch;
using Elastic.Markdown.Components.ButtonGroup;
using Elastic.Markdown.Components.CodeBlock;
using Elastic.Markdown.Components.Disclosure;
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

	private static async Task<IReadOnlyDictionary<string, string>> RenderRowsAsync(BuildContext template)
	{
		var options = new PreviewDocsetOptions { ExtraPages = Rows.ToDictionary(r => r.Key, r => r.Markdown) };
		await using var docset = await PreviewDocset.CreateAsync(template, options, Cancel.None).ConfigureAwait(false);
		var result = new Dictionary<string, string>();
		foreach (var row in Rows)
			result[row.Key] =
				$"""<article class="prose" data-highlight>{await docset.RenderArticleAsync($"extra/{row.Key}.md", Cancel.None).ConfigureAwait(false)}</article>""";
		return result;
	}
}
