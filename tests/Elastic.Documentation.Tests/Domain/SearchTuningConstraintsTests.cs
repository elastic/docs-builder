// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Search;
using Nullean.Entities.CsCheck;

namespace Elastic.Documentation.Tests.Domain;

public class SearchTuningConstraintsTests
{
	[Test]
	[MethodDataSource(nameof(Axes))]
	public Task EveryDeclaredAxisHolds(AxisCase axis) => axis.RunAsync();

	public static IEnumerable<Func<AxisCase>> Axes() =>
		AutoTest
			.For(
				SearchTuningConstraints.All,
				GenAuto.Of<SearchTuning>(
					AutoMode.Plausible,
					o => o
						.From(SearchTuningConstraints.All)
						.Normalize<SynonymGroup>(g => new SynonymGroup([.. g.Terms.Select(t => t.Replace(' ', '-'))]))
						.Normalize<QueryRuleCriteria>(
							c =>
								c with
								{
									TypeRaw = c.Type.ToString(),
									Metadata = string.IsNullOrWhiteSpace(c.Metadata) ? "query" : c.Metadata,
									Values = c.Values.Count > 0 ? c.Values : ["search"]
								}
						)
						.Normalize<QueryRule>(
							r =>
								r with
								{
									TypeRaw = r.Type.ToString(),
									Criteria = r.Criteria.Count > 0 ? r.Criteria : [Rule().Criteria.First()],
									Actions = r.Actions.Ids.Count > 0 ? r.Actions : new QueryRuleActions { Ids = ["doc-1"] }
								}
						)
						.Normalize<SearchTuning>(s => s with { SourceFileName = "search.yml" })
				)
			)
			.Seed(RunSeed.Value)
			.CounterExamples(CounterExamples)
			.AsDataSource();

	[Test]
	public void SynonymBiDirectional_AfterACopyThatReplacesTheSynonyms_FollowsTheNewOnes()
	{
		var tuning = SearchTuning.None with { Synonyms = [new SynonymGroup(["cat", "feline"])] };
		tuning.SynonymBiDirectional.Should().ContainKey("cat");

		var copy = tuning with { Synonyms = [] };

		copy.SynonymBiDirectional.Should().BeEmpty();
		tuning.SynonymBiDirectional.Should().ContainKey("cat");
	}

	[Test]
	public void Synonyms_MutatingTheSourceListsAfterConstruction_ChangesNeitherTheTuningNorItsMap()
	{
		var terms = new List<string> { "cat", "feline" };
		var groups = new List<SynonymGroup> { new(terms) };

		var tuning = SearchTuning.None with { Synonyms = groups };
		terms.Add("kitty");
		groups.Add(new SynonymGroup(["dog", "canine"]));

		tuning.Synonyms.Should().HaveCount(1);
		tuning.Synonyms[0].Terms.Should().Equal("cat", "feline");
		tuning.SynonymBiDirectional.Keys.Should().BeEquivalentTo("cat", "feline");
		tuning.SynonymBiDirectional["cat"].Should().Equal("feline");
	}

	[Test]
	public void Collections_MutatingTheSourcesAfterConstruction_ChangesNothingThatTakesPartInEquality()
	{
		var ids = new List<string> { "doc-1" };
		var values = new List<string> { "search" };
		var criteria = new List<QueryRuleCriteria> { new() { Type = QueryRuleCriteriaType.Exact, Metadata = "query", Values = values } };
		var rules = new List<QueryRule>
		{
			new() { RuleId = "r1", Type = QueryRuleType.Pinned, Criteria = criteria, Actions = new QueryRuleActions { Ids = ids } }
		};
		var diminish = new List<string> { "the" };

		var tuning = SearchTuning.None with { Rules = rules, DiminishTerms = diminish };
		var before = SearchTuning.None with { Rules = [Rule("r1")], DiminishTerms = ["the"] };
		ids.Add("doc-2");
		values.Add("other");
		criteria.Clear();
		rules.Add(Rule("r2"));
		diminish.Add("a");

		tuning.Rules.Should().HaveCount(1);
		tuning.Rules.Single().Criteria.Should().HaveCount(1);
		tuning.Rules.Single().Criteria.Single().Values.Should().Equal("search");
		tuning.Rules.Single().Actions.Ids.Should().Equal("doc-1");
		tuning.DiminishTerms.Should().Equal("the");
		tuning.Should().Be(before);
	}

	private static QueryRule Rule(string id = "rule-1") =>
		new()
		{
			RuleId = id,
			Type = QueryRuleType.Pinned,
			TypeRaw = "pinned",
			Criteria = [new QueryRuleCriteria { Type = QueryRuleCriteriaType.Exact, Metadata = "query", Values = ["search"] }],
			Actions = new QueryRuleActions { Ids = ["doc-1"] }
		};

	private static SearchTuning WithRules(SearchTuning s, params QueryRule[] rules) => s with { Rules = [.. s.Rules, .. rules] };

	private static IReadOnlyDictionary<string, Func<SearchTuning, SearchTuning>> CounterExamples =>
		new Dictionary<string, Func<SearchTuning, SearchTuning>>
		{
			["synonym-group-has-single-word-term"] =
				s => s with { Synonyms = [.. s.Synonyms, new SynonymGroup(["ice cream", "frozen dessert"])] },
			["query-rule-id-unique"] = s => WithRules(s, Rule("dup"), Rule("dup")),
			["query-rule-complete"] = s => WithRules(s, Rule("incomplete") with { Criteria = [] }),
			["query-rule-type-known"] = s => WithRules(s, Rule("typed") with { TypeRaw = "banana" }),
			["search-file-not-legacy"] = s => s with { SourceFileName = "synonyms.yml" },
			["query-criteria-type-known"] =
				s => WithRules(s, Rule("criteria") with { Criteria = [Rule().Criteria.First() with { TypeRaw = "" }] })
		};
}
