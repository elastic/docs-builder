// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using Elastic.Documentation;
using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Myst.Roles.AppliesTo;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.AppliesTo;

public static partial class ApplicabilityAudit
{
	private sealed record ScopedBullet(ApplicabilityAuditListItem Item, IReadOnlyList<ApplicabilityAuditClause> Tags);

	private static IEnumerable<ApplicabilityAuditEntry> AlternativeLists(MarkdownDocument document, Page page, Source source)
	{
		foreach (var list in document.Descendants<ListBlock>())
		{
			if (list.IsOrdered || list.Count < 2 || InAppliesSwitch(list))
				continue;

			var lead = ListLead(list, source);
			var choice = ChoiceLead().IsMatch(lead);
			var adjacent = new List<ScopedBullet>();
			foreach (var item in list.OfType<ListItemBlock>())
			{
				if (ReadBullet(item, source, choice) is { } bullet)
				{
					adjacent.Add(bullet);
					continue;
				}
				if (AlternativeEntry(page, source, list, lead, adjacent) is { } entry)
					yield return entry;
				adjacent.Clear();
			}
			if (AlternativeEntry(page, source, list, lead, adjacent) is { } last)
				yield return last;
		}
	}

	private static ApplicabilityAuditEntry? AlternativeEntry(
		Page page,
		Source source,
		ListBlock list,
		string lead,
		List<ScopedBullet> bullets
	)
	{
		if (bullets.Count < 2 || bullets.Select(b => string.Join(", ", b.Item.ScopeCues)).Distinct(StringComparer.Ordinal).Count() < 2)
			return null;

		var items = bullets.Select(b => b.Item).ToArray();
		var evidence = new List<string> { "adjacent-bullets-with-different-scopes" };
		if (ChoiceLead().IsMatch(lead))
			evidence.Add("shared-choice-lead-in");
		if (items.Count(item => item.Tagged) >= 2)
			evidence.Add("multiple-bullets-have-applicability-tags");
		if (items.Any(item => !item.Tagged))
			evidence.Add("includes-untagged-bullets");
		if (!string.Equals(source.File, page.Path, StringComparison.Ordinal))
			evidence.Add("included-list");

		return new ApplicabilityAuditEntry
		{
			ContentSha = page.ContentSha,
			File = source.File,
			Page = page.Path,
			Line = items[0].Line,
			Kind = "list-alternative-candidate",
			OriginalTag = "",
			EnclosingScope = Describe(ApplicabilityScopeResolver.GetScope(list)?.Effective, null),
			LocalScope = bullets.SelectMany(b => b.Tags).Distinct().ToArray(),
			ProposedInterpretation = [],
			Evidence = evidence,
			Context = string.IsNullOrWhiteSpace(lead) ? [] : [lead],
			ListItems = items
		};
	}

	private static ScopedBullet? ReadBullet(ListItemBlock item, Source source, bool choice)
	{
		if (item.FirstOrDefault() is not ParagraphBlock paragraph || item.Line < 0 || item.Line >= source.Lines.Length)
			return null;

		var text = source.Lines[item.Line].TrimStart(' ', '\t', '-', '*', '+');
		var roles = paragraph.Inline?.Descendants<AppliesToRole>().Where(role => role.AppliesTo is not null).ToArray() ?? [];
		var tags = roles
			.SelectMany(role => Describe(ApplicabilityScopeResolver.GetScope(role)?.Local, role.AppliesTo))
			.Where(clause => !IsExclusion(clause))
			.ToArray();
		if (roles.Length > 0)
		{
			var cues = tags
				.Select(t => t.Version is null ? t.Scope : $"{t.Scope} {t.Version}")
				.Distinct(StringComparer.Ordinal)
				.Order(StringComparer.Ordinal)
				.ToArray();
			return cues.Length == 0 ? null : new ScopedBullet(new(item.Line + 1, text, cues, true), tags);
		}

		var prose = text.TrimStart('*', '_', '[', '\u0060');
		var version = VersionLead().Match(prose);
		if (version.Success)
			return new ScopedBullet(new(item.Line + 1, text, [version.Groups["scope"].Value.ToLowerInvariant()], false), []);

		var environment = EnvironmentLead().Match(prose);
		if (!environment.Success || (!choice && prose[environment.Length..].Trim('*', ':', ' ', '}', ']', '\u0060').Length == 0))
			return null;
		var cue = environment.Groups["scope"].Value.ToLowerInvariant();
		cue = cue switch
		{
			"elastic cloud hosted" or "ess" => "ech",
			"elastic cloud enterprise" => "ece",
			"elastic cloud on kubernetes" => "eck",
			"elastic cloud serverless" or "serverless-full" or "serverless-short" => "serverless",
			"obs-serverless" => "serverless.observability",
			"sec-serverless" or "security-serverless" => "serverless.security",
			"es-serverless" => "serverless.elasticsearch",
			"vectordb-serverless" => "serverless.vectordb",
			_ => cue
		};
		return new ScopedBullet(new(item.Line + 1, text, [cue], false), []);
	}

	private static string ListLead(ListBlock list, Source source) =>
		list.Parent is { } parent
			&& parent.IndexOf(list) is > 0 and var index
			&& parent[index - 1] is ParagraphBlock { Line: >= 0 } paragraph
			&& paragraph.Line < source.Lines.Length ? source.Lines[paragraph.Line].Trim() : "";

	private static bool InAppliesSwitch(Block block)
	{
		for (var parent = block.Parent; parent is not null; parent = parent.Parent)
			if (parent is AppliesSwitchBlock)
				return true;
		return false;
	}

	[GeneratedRegex(@"\b(?:compatible (?:elastic )?environment|(?:choose|select|pick|use|follow) one (?:of|option)|depending on (?:your|the)|based on (?:your|the) (?:deployment|environment|version))\b", RegexOptions.IgnoreCase
		| RegexOptions.CultureInvariant, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex ChoiceLead();

	[GeneratedRegex(@"^(?:(?:on|for|in|with|a|an|if you (?:use|are using|run))\s+)?[*_\x60\[]*(?:\{\{)?(?<scope>elastic cloud (?:on kubernetes|serverless|hosted|enterprise)|serverless(?:-full|-short)?|(?:obs|sec|security|es|vectordb)-serverless|ech|ess|ece|eck|self-managed)\b", RegexOptions.IgnoreCase
		| RegexOptions.CultureInvariant, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex EnvironmentLead();

	[GeneratedRegex(@"^(?:(?:on|for|in)\s+)?[*_\x60\[]*(?<scope>(?:(?:before|after|as of|starting with|since|through|elastic stack|elastic|stack|kibana|elasticsearch|versions?)\s+)?\d+\.\d+(?:\.\d+)?(?:\+|\s*(?:-|–|to|through)\s*\d+\.\d+(?:\.\d+)?|\s+(?:and|or)\s+(?:earlier|later|newer|older))?)(?=\s|[:,.)*_\x60\]]|$)", RegexOptions.IgnoreCase
		| RegexOptions.CultureInvariant, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex VersionLead();
}
