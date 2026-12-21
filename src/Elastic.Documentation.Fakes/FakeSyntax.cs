// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Fakes;

/// <summary>How many pieces of the syntax guide the generated pages hold.</summary>
public enum SyntaxMode
{
	/// <summary>Plain text only, as before.</summary>
	None,

	/// <summary>One to three pieces on about half of the pages, picked by the seed.</summary>
	Some,

	/// <summary>Every piece on a page of its own, at <see cref="FakeSyntax.PathOf"/> in the first product, as well as the pieces of <see cref="Some"/>.</summary>
	All
}

/// <summary>One construct of the syntax guide: its Markdown, the directive folders of the renderer it exercises and the files it needs.</summary>
public sealed record SyntaxPiece(string Id, string Markdown, string[] Covers, IReadOnlyDictionary<string, string>? Files = null);

/// <summary>Pieces of the syntax guide (<c>docs/syntax</c>) that the generators put on pages, so the renderer sees every construct, not only plain text.</summary>
public static class FakeSyntax
{
	public const string CsvPath = "_fake/sample.csv";

	private static readonly Dictionary<string, string> CsvFiles = new()
	{
		[CsvPath] = "name,role,team\nalpha,reader,search\nbravo,writer,security\ncharlie,admin,platform\n"
	};

	public static IReadOnlyList<SyntaxPiece> Pieces { get; } =
	[
		new("note", ":::{note}\nA note says what to keep in mind.\n:::", ["Admonition"]),
		new("warning", ":::{warning}\nA warning says what can go wrong.\n:::", ["Admonition"]),
		new("tip", ":::{tip}\nA tip says what is easier.\n:::", ["Admonition"]),
		new(
			"dropdown",
			":::{dropdown} More about this\nThe content of the dropdown, with `inline code` and a [link](https://www.elastic.co).\n:::",
			["Dropdown"]
		),
		new(
			"tabs",
			"::::{tab-set}\n:::{tab-item} First\nContent of the first tab.\n:::\n:::{tab-item} Second\nContent of the second tab.\n:::\n::::",
			["Tabs"]
		),
		new("code", "```json\n{\n  \"name\": \"alpha\",\n  \"enabled\": true\n}\n```", []),
		new("code-callouts", "```yaml\nproject:\n  license: CC-BY-4.0 <1>\n  name: alpha <2>\n```\n\n1. The license\n2. The name", []),
		new("table", "| Name | Type | Required |\n|---|---|---|\n| `alpha` | string | yes |\n| `bravo` | number | no |", ["Table"]),
		new("definition-list", "Alpha\n:   The first term and what it means.\n\nBravo\n:   The second term and what it means.", []),
		new("math", ":::{math}\nS(doc) = exp(\\lambda \\cdot max(0, |fieldvalue_{doc} - origin| - offset))\n:::", ["Math"]),
		new("mermaid", "```mermaid\nflowchart LR\n    A[Write]:::note --> B[Render]:::success\n```", []),
		new(
			"stepper",
			":::::{stepper}\n::::{step} Install\nInstall the dependencies.\n::::\n::::{step} Build\nBuild the project.\n::::\n:::::",
			["Stepper"]
		),
		new("buttons", ":::{button}\n[Get started](https://www.elastic.co)\n:::", ["Button"]),
		new("applies", "This holds for {applies_to}`stack: ga 9.0` and {applies_to}`serverless: ga`.", ["AppliesTo"]),
		new("kbd", "Press {kbd}`ctrl|cmd + c` to copy.", []),
		new("icon", "A check mark {icon}`check` and a warning {icon}`warning` in a sentence.", []),
		new("footnote", "A claim that needs a source.[^fake-source]\n\n[^fake-source]: The source of the claim.", []),
		new("task-list", "- [x] Plan the change\n- [ ] Write the change\n- [ ] Review the change", []),
		new("comment", "% A comment that does not render.\n\nThe text around a comment stays.", []),
		new("version", "The current stack version is {{version.stack}}.", ["Version"]),
		new("csv-include", $":::{{csv-include}} /{CsvPath}\n:caption: Sample data\n:::", ["CsvInclude"], CsvFiles)
	];

	/// <summary>Where the page of one piece is, in the first product, for <see cref="SyntaxMode.All"/>.</summary>
	public static string PathOf(string id) => $"syntax/{id}.md";

	/// <summary>The pieces for one page: none for half of them, otherwise one to three, always the same for the same seed and place.</summary>
	public static IReadOnlyList<SyntaxPiece> PickFor(int seed, string place, int page)
	{
		var random = FakeText.RandomFor(seed, place, page, -5);
		if (random.Next(100) < 50)
			return [];
		var count = 1 + random.Next(3);
		return [.. Enumerable.Range(0, Pieces.Count).OrderBy(_ => random.Next()).Take(count).Select(i => Pieces[i])];
	}

	/// <summary>The Markdown to put after the text of a page, and the files its pieces need.</summary>
	public static string Append(IReadOnlyList<SyntaxPiece> pieces) =>
		pieces.Count == 0 ? string.Empty : "\n" + string.Join("\n\n", pieces.Select(p => p.Markdown)) + "\n";
}
