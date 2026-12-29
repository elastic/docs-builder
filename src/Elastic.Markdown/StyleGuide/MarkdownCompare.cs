// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration;
using Elastic.Documentation.Site.Components;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Markdown.Components.Admonition;
using Elastic.Markdown.Components.ButtonGroup;
using Elastic.Markdown.Components.CodeBlock;
using Elastic.Markdown.Components.Disclosure;
using Elastic.Markdown.Components.PageCard;
using Elastic.Markdown.Components.Stepper;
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
			"page-card",
			"Page card",
			"A card that links to a page.",
			PageCardExamples.Cards,
			"""
			# Page card

			:::{page-card} [Admonitions](index.md)
			Callout boxes for notes, warnings and tips.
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
				$"""<article class="prose">{await docset.RenderArticleAsync($"extra/{row.Key}.md", Cancel.None).ConfigureAwait(false)}</article>""";
		return result;
	}
}
