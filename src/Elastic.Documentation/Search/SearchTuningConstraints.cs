// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Nullean.Entities;

namespace Elastic.Documentation.Search;

/// <summary>Every rule a <see cref="SearchTuning"/> must satisfy, in the order they are reported.</summary>
[Constraints<SearchTuning>]
public static partial class SearchTuningConstraints
{
	public static readonly Constraint<SearchTuning> SynonymGroupHasSingleWordTerm = Constraints<SearchTuning>
		.Each(
			s => s.Synonyms,
			g => !HasOnlyMultiWordTerms(g),
			g =>
				$"Synonym group starting with '{g.Terms[0]}' has only multi-word terms, so none of them is a lookup key of the bidirectional synonym map and the group does not affect the query-time title lookup; it is still published in the Elasticsearch synonym set."
		)
		.WithSeverity(Severity.Hint)
		.Describe(
			"G97: A synonym group has a single-word term; a group of multi-word terms only has no lookup key in the bidirectional map. A term of a `=>` mapping is intentional and never reported."
		);

	public static readonly Constraint<SearchTuning> QueryRuleIdUnique = Relation
		.Unique((SearchTuning s) => s.Rules, r => r.RuleId, StringComparer.Ordinal)
		.WithSeverity(Severity.Warning)
		.Describe("G99: A query rule id is used by one rule only; the loader does not check it.");

	public static readonly Constraint<SearchTuning> QueryRuleComplete = Constraints<SearchTuning>.EachCheck(
		s => s.Rules,
		(_, rule) => IncompleteParts(rule)
	).Describe(
		"G99: A query rule has a rule_id, at least one criteria with metadata and values, and action ids; none of them is required by the loader."
	);

	public static readonly Constraint<SearchTuning> SearchFileNotLegacy = Constraints<SearchTuning>
		.Always(
			s => s.SourceFileName is not { } name || !string.Equals(name, "synonyms.yml", StringComparison.OrdinalIgnoreCase),
			"Search tuning was read from the legacy file synonyms.yml because there is no search.yml. Rename it to search.yml."
		)
		.WithSeverity(Severity.Warning)
		.Describe("G4: Search tuning lives in search.yml; the loader falls back to the legacy synonyms.yml without notice.");

	public static readonly Constraint<SearchTuning> QueryRuleTypeKnown = Constraints<SearchTuning>
		.Each(
			s => s.Rules,
			r => r.TypeRaw is not { } raw || IsKnown<QueryRuleType>(raw),
			r =>
				$"Query rule '{r.RuleId}' has type '{r.TypeRaw}', which is not pinned or exclude, so it is read as {r.Type.ToString().ToLowerInvariant()}."
		)
		.WithSeverity(Severity.Warning)
		.Describe("G98: A query rule's type is pinned or exclude; an empty or unknown type is read as pinned without notice.");

	public static readonly Constraint<SearchTuning> QueryCriteriaTypeKnown = Constraints<SearchTuning>
		.Each(
			s => s.Rules.SelectMany(r => r.Criteria.Select(c => (Rule: r, Criteria: c))),
			d => d.Criteria.TypeRaw is not { } raw || IsKnown<QueryRuleCriteriaType>(raw),
			d =>
				$"A criteria of query rule '{d.Rule.RuleId}' has type '{d.Criteria.TypeRaw}', which is not exact, fuzzy or prefix, so it is read as {d.Criteria.Type.ToString().ToLowerInvariant()}."
		)
		.WithSeverity(Severity.Warning)
		.Describe("G98: A query rule criteria's type is exact, fuzzy or prefix; an empty or unknown type is read as exact without notice.");

	// the bidirectional map skips every term with a space (SearchTuning.BuildBiDirectional), so a group with a plain multi-word term and no other term has no key at all
	private static bool HasOnlyMultiWordTerms(SynonymGroup group) =>
		group.Terms.All(t => t.Contains(' ')) && group.Terms.Any(t => !t.Contains("=>", StringComparison.Ordinal));

	// the loader maps the text with Enum.TryParse(ignoreCase), which also accepts surrounding whitespace and the number of a member: the same test, so a rule only says what the loader coerced
	private static bool IsKnown<TEnum>(string raw) where TEnum : struct, Enum =>
		Enum.TryParse<TEnum>(raw, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed);

	private static IEnumerable<Violation> IncompleteParts(QueryRule rule)
	{
		if (string.IsNullOrWhiteSpace(rule.RuleId))
			yield return Violation.Warning("A query rule has no rule_id.");
		if (rule.Actions.Ids.Count == 0)
			yield return Violation.Warning($"Query rule '{rule.RuleId}' has no actions.ids.");
		if (rule.Criteria.Count == 0)
			yield return Violation.Warning($"Query rule '{rule.RuleId}' has no criteria.");
		foreach (var criteria in rule.Criteria)
		{
			if (string.IsNullOrWhiteSpace(criteria.Metadata))
				yield return Violation.Warning($"A criteria of query rule '{rule.RuleId}' has no metadata.");
			if (criteria.Values.Count == 0)
				yield return Violation.Warning($"A criteria of query rule '{rule.RuleId}' has no values.");
		}
	}
}
