// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using CsCheck;

namespace Elastic.Documentation.Testing.Worlds;

/// <summary>A generated documentation set: its <c>docset.yml</c> and every Markdown page the table of contents names.</summary>
/// <param name="Project">The <c>project</c> the docset declares.</param>
/// <param name="Yaml">The <c>docset.yml</c> text.</param>
/// <param name="Pages">Each page's path relative to the docs folder, and its Markdown.</param>
public sealed record DocsetSpec(string Project, string Yaml, IReadOnlyDictionary<string, string> Pages);

/// <summary>Generates documentation sets whose table of contents nests folders and files, and whose pages carry the Markdown the renderer has to survive.</summary>
public static class DocsetGen
{
	private static readonly string[] Names = ["guide", "reference", "intro", "setup", "café", "a-b", "deep"];

	private static readonly string[] Bodies =
	[
		"Plain paragraph.",
		"## Section\n\nText with **bold**, `code` and a [link](https://example.com).",
		"```json\n{ \"a\": 1 }\n```",
		"- one\n- two\n\n1. first\n2. second",
		"A <script>alert(1)</script> tag and & an ampersand."
	];

	private sealed record Node(string Name, IReadOnlyList<Node> Children);

	private static Gen<Node> Tree(int depth)
	{
		var file = Gen.OneOf(Names).Select(name => new Node(name, []));
		if (depth <= 0)
			return file;
		var folder = Gen.Select(Gen.OneOf(Names), Tree(depth - 1).List[1, 3], (name, children) => new Node(name, children));
		return Gen.Frequency((3, file), (1, folder));
	}

	private static void Write(
		Node node,
		string parent,
		int indent,
		StringBuilder yaml,
		Dictionary<string, string> pages,
		HashSet<string> seen
	)
	{
		var pad = new string(' ', indent);
		if (node.Children.Count == 0)
		{
			var path = parent + node.Name + ".md";
			if (!seen.Add(path))
				return;
			_ = yaml.Append(pad).Append("- file: ").Append(node.Name).Append(".md\n");
			pages[path] = $"# {node.Name}\n\n{Bodies[pages.Count % Bodies.Length]}\n";
			return;
		}
		var folder = parent + node.Name + "/";
		if (!seen.Add(folder))
			return;
		_ = yaml.Append(pad).Append("- folder: ").Append(node.Name).Append('\n').Append(pad).Append("  children:\n");
		var before = yaml.Length;
		foreach (var child in node.Children)
			Write(child, folder, indent + 4, yaml, pages, seen);
		if (yaml.Length == before)
			_ = yaml.Append(pad).Append("    - file: index.md\n");
	}

	private static DocsetSpec Build(string project, IReadOnlyList<Node> roots)
	{
		var yaml = new StringBuilder($"project: {project}\ntoc:\n  - file: index.md\n");
		var pages = new Dictionary<string, string> { ["index.md"] = $"# {project}\n\nWelcome.\n" };
		var seen = new HashSet<string> { "index.md" };
		foreach (var root in roots)
			Write(root, "", 2, yaml, pages, seen);
		return new DocsetSpec(project, yaml.ToString(), pages);
	}

	public static Gen<DocsetSpec> Docsets { get; } = Gen.Select(Gen.OneOf("lorem", "ipsum", "dolor-sit"), Tree(2).List[0, 5], Build);
}
