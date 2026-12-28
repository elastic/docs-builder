// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The pieces of the syntax guide that generated pages hold build clean, and they are picked the same way for the same seed.</summary>
public class FakeSyntaxTests
{
	// what the renderer writes for each piece, in the content of the page and not in its chrome
	private static readonly Dictionary<string, string> Markers = new(StringComparer.Ordinal)
	{
		["note"] = "class=\"admonition note\"",
		["warning"] = "class=\"admonition warning\"",
		["tip"] = "class=\"admonition tip\"",
		["dropdown"] = "<details class=\"dropdown\"",
		["tabs"] = "class=\"tabs-label\"",
		["code"] = "class=\"language-json\"",
		["code-callouts"] = "class=\"code-callout\"",
		["table"] = "<table>",
		["definition-list"] = "<dl>",
		["math"] = "class=\"math\"",
		["mermaid"] = "mermaid-rendered",
		["stepper"] = "class=\"stepper\"",
		["buttons"] = "doc-button-wrapper",
		["applies"] = "applies-inline",
		["kbd"] = "<kbd",
		["icon"] = "icon-check",
		["footnote"] = "class=\"footnote-ref\"",
		["task-list"] = "contains-task-list",
		["comment"] = "The text around a comment stays.",
		["version"] = "The current stack version is 9.0.0.",
		["csv-include"] = "<caption>Sample data</caption>"
	};

	private static string ContentOf(string html)
	{
		var start = html.IndexOf("<h1", StringComparison.Ordinal);
		return html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
	}

	[Test]
	public async Task Build_WithEveryPiece_HasNoDiagnosticsAndRendersAPageForEachPiece()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Syntax(SyntaxMode.All).Build();

		var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content);

		site.Diagnostics.Select(d => $"{d.Severity} {d.File}: {d.Message}").Should().BeEmpty();
		var html = site
			.Files
			.Where(f => f.Contains("/syntax/", StringComparison.Ordinal) && f.EndsWith("index.html", StringComparison.Ordinal))
			.ToArray();
		html.Should().HaveCount(FakeSyntax.Pieces.Count + 1, "a page for each piece and the index of the folder");
		foreach (var piece in FakeSyntax.Pieces)
			ContentOf(site.Read($"reference/alpha-000/{FakeSyntax.PathOf(piece.Id)[..^3]}/index.html"))
				.Should()
				.Contain(Markers[piece.Id], $"the piece '{piece.Id}' is rendered, not left as text");
	}

	// directives with no piece yet, and what they need
	private static readonly Dictionary<string, string> Exempt = new(StringComparer.Ordinal)
	{
		["AgentSkill"] = "needs a skill definition",
		["AppliesSwitch"] = "needs applies_to variants in a section",
		["Changelog"] = "needs bundles from the changelog CDN",
		["CliModifiers"] = "belongs to the CLI reference pages",
		["Contributors"] = "needs a contributors list",
		["Hub"] = "needs the hub layout",
		["Image"] = "an image must sit below the toc.yml that holds the page",
		["Include"] = "needs a snippet folder",
		["Listing"] = "part of the list-sub-pages and card directives",
		["PageCard"] = "needs page cards of other pages",
		["RelatedLearning"] = "needs learning links",
		["SchemaTree"] = "needs a schema file",
		["Settings"] = "needs a settings file",
		["Storybook"] = "needs a storybook",
		["SubPages"] = "is used by the listing pages of the narrative",
		["VectorSizing"] = "needs the sizing calculator"
	};

	[Test]
	public void Pieces_CoverEveryDirectiveOfTheRendererOrNameWhyNot()
	{
		var directives = typeof(Elastic.Markdown.Myst.Directives.DirectiveBlock)
			.Assembly
			.GetTypes()
			.Select(t => t.Namespace ?? string.Empty)
			.Where(n => n.StartsWith("Elastic.Markdown.Myst.Directives.", StringComparison.Ordinal))
			.Select(n => n["Elastic.Markdown.Myst.Directives.".Length..].Split('.')[0])
			.Distinct()
			.ToArray();
		var covered = FakeSyntax.Pieces.SelectMany(p => p.Covers).ToHashSet(StringComparer.Ordinal);

		directives
			.Where(d => !covered.Contains(d) && !Exempt.ContainsKey(d))
			.Should()
			.BeEmpty("each directive has a piece or a reason in the list");
		Exempt.Keys.Where(k => !directives.Contains(k)).Should().BeEmpty("the list names directives that exist");
		Exempt.Keys.Where(covered.Contains).Should().BeEmpty("a directive with a piece leaves the list");
		covered.Where(c => !directives.Contains(c)).Should().BeEmpty("a piece covers a directive that exists");
	}

	[Test]
	public void PickFor_IsTheSameForTheSameSeedAndDiffersBetweenPages()
	{
		var first = FakeSyntax.PickFor(7, "alpha", 1).Select(p => p.Id);
		var again = FakeSyntax.PickFor(7, "alpha", 1).Select(p => p.Id);
		var picks = Enumerable
			.Range(1, 40)
			.Select(page => string.Join(',', FakeSyntax.PickFor(7, "alpha", page).Select(p => p.Id)))
			.Distinct()
			.ToArray();

		first.Should().Equal(again);
		picks.Length.Should().BeGreaterThan(10);
		picks.Should().Contain(string.Empty, "about half of the pages hold none");
	}

	[Test]
	public async Task Build_WithSomePieces_PutsThemOnPagesOfTheProductsAndTheNarrativeWithoutDiagnostics()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Medium).Seed(3).Syntax(SyntaxMode.Some).Build();

		var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content);

		site.Diagnostics.Select(d => $"{d.Severity} {d.File}: {d.Message}").Should().BeEmpty();
		var text = string.Concat(world.Content.Repositories.SelectMany(r => world.Content.FilesOf(r).Values));
		FakeSyntax.Pieces.Count(p => text.Contains(p.Markdown, StringComparison.Ordinal)).Should().BeGreaterThan(5);
	}

	[Test]
	public void Build_WithNoSyntax_HoldsNoPiece()
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Build();

		var text = string.Concat(world.Content.Repositories.SelectMany(r => world.Content.FilesOf(r).Values));
		FakeSyntax.Pieces.Should().NotContain(p => text.Contains(p.Markdown, StringComparison.Ordinal));
	}
}
