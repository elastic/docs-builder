// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Documentation.Search.Queries;
using Elastic.Transport;
using Elastic.Transport.Extensions;

namespace Elastic.Documentation.Api.Tests;

/// <summary>The weights a tool such as judy may set for the API lookup and the typeahead: the defaults are the product's, and an order the lookup depends on is kept.</summary>
public class QueryWeightsTests
{
	private static readonly ElasticsearchClient Client = new(new ElasticsearchClientSettings(new InMemoryRequestInvoker()));

	private static string Serialize<T>(T value) => Client.RequestResponseSerializer.SerializeToString(value);

	[Test]
	public void ApiWeights_TheDefaultsAreTheConstantsOfTheLookup()
	{
		var weights = ApiWeights.Default;

		weights.EndpointKey.Should().Be(ApiLookupWeights.EndpointKey);
		weights.NamespaceKey.Should().Be(ApiLookupWeights.NamespaceKey);
		weights.EndpointCompletion.Should().Be(ApiLookupWeights.EndpointCompletion);
		weights.NamespaceCompletion.Should().Be(ApiLookupWeights.NamespaceCompletion);
		weights.OperationWord.Should().Be(ApiLookupWeights.OperationWord);
		weights.OperationWordPrefix.Should().Be(ApiLookupWeights.OperationWordPrefix);
		weights.OperationWordTypo.Should().Be(ApiLookupWeights.OperationWordTypo);
		weights.GroupWord.Should().Be(ApiLookupWeights.GroupWord);
		weights.TitleWord.Should().Be(ApiLookupWeights.TitleWord);
		weights.FieldName.Should().Be(ApiLookupWeights.FieldName);
		weights.FieldNamePrefix.Should().Be(ApiLookupWeights.FieldNamePrefix);
		weights.FieldWord.Should().Be(ApiLookupWeights.FieldWord);
		weights.FieldSeveralWords.Should().Be(ApiLookupWeights.FieldSeveralWords);
		weights.ChildOption.Should().Be(ApiLookupWeights.ChildOption);
		weights.Method.Should().Be(ApiLookupWeights.Method);
		weights.BodyWord.Should().Be(ApiLookupWeights.BodyWord);
		weights.WholeTitle.Should().Be(ApiLookupWeights.WholeTitle);
		weights.TitleNamed.Should().Be(ApiLookupWeights.TitleNamed);
		weights.TitleNamedTypo.Should().Be(ApiLookupWeights.TitleNamedTypo);
		weights.ListsChildren.Should().Be(ApiLookupWeights.ListsChildren);
		weights.Specificity.Should().Be(ApiLookupWeights.Specificity);
		weights.NotDeprecated.Should().Be(ApiLookupWeights.NotDeprecated);
		weights.LandingName.Should().Be(ApiLookupWeights.LandingName);
		weights.SameApi.Should().Be(ApiLookupWeights.SameApi);
	}

	[Test]
	public void ApiWeights_TheProductsOwnWeightsKeepEveryOrder() => ApiWeights.Default.Validate().Should().BeEmpty();

	[Test]
	public void ApiWeights_EveryNameIsSettable()
	{
		// a name in Names that From does not know would answer "not an api weight" for a name it lists
		foreach (var name in ApiWeights.Names)
			FluentActions.Invoking(() => ApiWeights.From([new(name, "1")])).Should().NotThrow<ArgumentOutOfRangeException>();
		ApiWeights.Names.Should().OnlyHaveUniqueItems().And.HaveCount(23);
	}

	[Test]
	[Arguments("whole_title", "9", "endpoint_key + field_name must beat whole_title")]
	[Arguments("group_word", "2", "operation_word must beat group_word")]
	[Arguments("field_name", "2", "operation_word must beat field_name")]
	[Arguments("namespace_key", "6", "endpoint_key must beat namespace_key")]
	[Arguments("group_word", "1.6", "namespace_key + operation_word must beat endpoint_key + group_word")]
	[Arguments("endpoint_completion", "5.5", "namespace_key must beat endpoint_completion")]
	[Arguments("namespace_completion", "5", "endpoint_completion must beat namespace_completion")]
	[Arguments("field_word", "0.7", "field_word must sit between field_name_prefix and child_option")]
	[Arguments("child_option", "0.7", "child_option must score below every name match")]
	[Arguments("field_word", "1.2", "field_word must stay below field_name")]
	[Arguments("operation_word_prefix", "2.5", "operation_word_prefix must sit below operation_word")]
	[Arguments("operation_word_typo", "2.5", "operation_word_typo must sit between operation_word")]
	[Arguments("title_named_typo", "7", "title_named_typo must sit below title_named")]
	[Arguments("not_deprecated", "0.4", "not_deprecated must sit above every tie-break")]
	[Arguments("not_deprecated", "0.7", "not_deprecated must be level with field_name_prefix")]
	[Arguments("same_api", "3.5", "same_api must sit below whole_title")]
	[Arguments("landing_name", "5", "landing_name must sit far above")]
	public void ApiWeights_AValueThatBreaksAnOrderTheLookupDependsOnIsRefused(string name, string value, string rule) =>
		FluentActions
			.Invoking(() => ApiWeights.From([new(name, value)]))
			.Should()
			.Throw<ArgumentException>()
			.WithMessage($"*break the order the api lookup depends on*{rule}*");

	[Test]
	public void ApiWeights_ABrokenOrderIsReportedWithEveryRuleItBreaks()
	{
		var broken = (ApiWeights.Default with { OperationWord = 0.5f }).Validate();

		broken.Should().HaveCountGreaterThan(1);
		broken.Should().Contain(r => r.StartsWith("operation_word must beat group_word", StringComparison.Ordinal));
		broken.Should().Contain(r => r.StartsWith("operation_word must beat field_name", StringComparison.Ordinal));
	}

	[Test]
	[Arguments("operation_wrd", "2", "not an api weight")]
	[Arguments("operation_word", "-1", "not a number of at least zero")]
	[Arguments("operation_word", "heavy", "not a number of at least zero")]
	public void ApiWeights_AnUnknownNameOrABadValueIsRefusedSoATypoShows(string name, string value, string message) =>
		FluentActions.Invoking(() => ApiWeights.From([new(name, value)])).Should().Throw<ArgumentException>().WithMessage($"*{message}*");

	[Test]
	public void ApiWeights_AValueThatKeepsTheOrderChangesTheLookup()
	{
		var tuned = ApiWeights.From([new("operation_word", "2.2")]);

		tuned.OperationWord.Should().Be(2.2f);
		var product = Serialize(ApiLookupQueryBuilder.Build("cluster health"));
		var changed = Serialize(ApiLookupQueryBuilder.Build("cluster health", tuned));
		changed.Should().NotBe(product);
		changed.Should().Contain("\"boost\":2.2");
		Serialize(ApiLookupQueryBuilder.Build("cluster health", ApiWeights.Default)).Should().Be(product);
	}

	[Test]
	public void ApiWeights_ALiftOfTheCurrentApiFollowsTheWeight()
	{
		var tuned = ApiWeights.From([new("same_api", "0.4")]);

		var product = Serialize(SearchQueryBuilder.LiftApi(new MatchAllQuery(), "es"));
		var changed = Serialize(SearchQueryBuilder.LiftApi(new MatchAllQuery(), "es", tuned));

		product.Should().Contain("\"boost\":0.5");
		changed.Should().Contain("\"boost\":0.4").And.NotContain("\"boost\":0.5");
	}

	[Test]
	public void NavigationWeights_TheDefaultsAreTheProductsBoosts()
	{
		var weights = NavigationWeights.Default;

		weights.TitlePrefix.Should().Be(LexicalWeights.TitlePrefix);
		weights.BodyBestFields.Should().Be(LexicalWeights.BodyBestFields);
		weights.UrlMatch.Should().Be(LexicalWeights.UrlMatch);
		weights.PhraseInBody.Should().Be(LexicalWeights.PhraseInBody);
		weights.Endpoint.Should().Be(LexicalWeights.Endpoint);
		weights.NavigationDepth.Should().Be(LexicalWeights.NavigationDepth);
		weights.NavigationTableOfContents.Should().Be(LexicalWeights.NavigationTableOfContents);
		weights.SectionReference.Should().Be(LexicalWeights.SectionReference);
		weights.SectionGettingStarted.Should().Be(LexicalWeights.SectionGettingStarted);
		SearchQueryBuilder.ScoringQueriesFor(weights).Select(Serialize).Should().Equal(SearchQueryBuilder.ScoringQueries.Select(Serialize));
	}

	[Test]
	[Arguments("title_prefix", "4", "title query boost")]
	[Arguments("body_best_fields", "0.7", "body boost")]
	[Arguments("url_match", "0.9", "url boost")]
	[Arguments("phrase_in_body", "0.6", "phrase boost")]
	public void NavigationWeights_AValueChangesTheLexicalQuery(string name, string value, string what)
	{
		// one word reads the url match, three the phrase match
		var query = name == "phrase_in_body" ? "set up a cluster" : "snapshot";
		var tuned = NavigationWeights.From([new(name, value)]);
		var config = new SearchQueryConfiguration { Navigation = tuned };

		var product = Serialize(SearchQueryBuilder.BuildLexicalQuery(query, new SearchQueryConfiguration()));
		var changed = Serialize(SearchQueryBuilder.BuildLexicalQuery(query, config));

		changed.Should().NotBe(product, what);
		changed.Should().Contain("\"boost\":" + value);
	}

	[Test]
	public void NavigationWeights_TheSectionAndNavigationBoostsFollowTheWeights()
	{
		var tuned = NavigationWeights.From([new("section_reference", "0.9"), new("navigation_depth", "1.5")]);

		var scoring = string.Join(' ', SearchQueryBuilder.ScoringQueriesFor(tuned).Select(Serialize));

		scoring.Should().Contain("\"boost\":0.9").And.Contain("\"boost\":1.5");
	}

	[Test]
	[Arguments("title_prefx", "4", "not a navigation weight")]
	[Arguments("title_prefix", "-1", "not a number of at least zero")]
	public void NavigationWeights_AnUnknownNameOrABadValueIsRefusedSoATypoShows(string name, string value, string message) =>
		FluentActions
			.Invoking(() => NavigationWeights.From([new(name, value)]))
			.Should()
			.Throw<ArgumentException>()
			.WithMessage($"*{message}*");
}
