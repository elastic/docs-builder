// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Codex.Navigation;

namespace Elastic.Codex.Landing;

/// <summary>A titled grid of documentation set cards on a Codex page. A group links to its own page; the ungrouped sets have none.</summary>
public sealed record CodexSection(
	string Title,
	string? Url,
	string? Description,
	int DocumentationSetCount,
	IReadOnlyList<CodexCardModel> Cards,
	string? GridId = null
)
{
	/// <summary>A run of ungrouped sets that sits between groups: no heading of its own.</summary>
	public bool IsLoose => Title.Length == 0;
}

public static class CodexSections
{
	/// <summary>
	/// One flow ordered by name, where a group sorts by its title and a loose set by its own, so a group is not promoted
	/// above loose sets. Neighbouring loose sets share one headless section.
	/// </summary>
	public static IReadOnlyList<CodexSection> InNameOrder(IEnumerable<GroupNavigation> groups, IEnumerable<CodexDocumentationSetInfo> loose)
	{
		var entries = groups
			.Select(g => (Key: g.DisplayTitle, Group: (GroupNavigation?)g, Set: (CodexDocumentationSetInfo?)null))
			.Concat(loose.Select(ds => (Key: ds.Title ?? ds.Name, Group: (GroupNavigation?)null, Set: (CodexDocumentationSetInfo?)ds)))
			.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
			.ToArray();
		var sections = new List<CodexSection>();
		var run = new List<CodexCardModel>();
		foreach (var (_, group, set) in entries)
		{
			if (set is not null)
			{
				run.Add(CodexCardModel.FromDocumentationSet(set));
				continue;
			}
			Flush(sections, run);
			sections.Add(new CodexSection(
				group!.DisplayTitle,
				group.Url,
				group.Description,
				group.DocumentationSetInfos.Count,
				[.. group.DocumentationSetInfos.OrderBy(ds => ds.Title).Select(CodexCardModel.FromDocumentationSet)]
			));
		}
		Flush(sections, run);
		return sections;
	}

	private static void Flush(List<CodexSection> sections, List<CodexCardModel> run)
	{
		if (run.Count == 0)
			return;
		sections.Add(new CodexSection("", null, null, run.Count, [.. run]));
		run.Clear();
	}
}

/// <summary>What the Codex landing shows, apart from where it came from, so a real build and a placeholder preview render the same markup.</summary>
public sealed record CodexLandingContent(
	string Title,
	string McpUrl,
	string LogoSrc,
	string LogoDarkSrc,
	int Groups,
	int DocumentationSets,
	int Pages,
	IReadOnlyList<CodexSection> Sections
);

/// <summary>What a Codex group page shows.</summary>
public sealed record CodexGroupContent(string Title, string? Description, IReadOnlyList<CodexCardModel> Cards);
