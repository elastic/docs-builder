// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Indexing.Exporters.Elasticsearch;
using Elastic.Documentation.Search;

namespace Elastic.Documentation.Indexing.Tests;

public class SynonymRulesTests
{
	[Test]
	public void ToSynonymRules_OneRulePerGroup_IdIsTheFirstTermAndTermsAreJoinedInOrder()
	{
		var rules = ElasticsearchMarkdownExporter.ToSynonymRules([
			new SynonymGroup(["gelato", "ice cream", "sorbet"]),
			new SynonymGroup(["cat", "feline"])
		]);

		rules.Select(r => (r.Id, r.Synonyms)).Should().Equal(("gelato", "gelato, ice cream, sorbet"), ("cat", "cat, feline"));
	}

	[Test]
	public void ToSynonymRules_NoGroups_IsEmpty() => ElasticsearchMarkdownExporter.ToSynonymRules([]).Should().BeEmpty();
}
