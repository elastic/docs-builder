// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Queries;
using Elastic.Transport;
using Elastic.Transport.Extensions;
using Nullean.Snapshots;
using Nullean.Snapshots.Json;

namespace Elastic.Documentation.Api.Tests;

public class HybridSearchQueryBuilderTests
{
	private static readonly ElasticsearchClient Client = new(new ElasticsearchClientSettings(new InMemoryRequestInvoker()));

	private static readonly Query[] NoFilters = [];

	private static string Serialize<T>(T value) => Client.RequestResponseSerializer.SerializeToString(value);

	private static Retriever Build(string query, string? rulesetName = null, int resultWindow = 10) =>
		HybridSearchQueryBuilder.Build(query, NoFilters, new SearchQueryConfiguration { RulesetName = rulesetName }, resultWindow);

	[Test]
	public void Build_Question_FusesALexicalChildWithTheSemanticTitlePrefixAndTitleChildren() =>
		Serialize(Build("how do I skip rollover in ILM"))
			.Should()
			.MatchInlineJsonSnapshot(
				"""
				{
				  "linear": {
				    "filter": [],
				    "normalizer": "minmax",
				    "rank_window_size": 100,
				    "retrievers": [
				      {
				        "retriever": {
				          "standard": {
				            "query": {
				              "bool": {
				                "minimum_should_match": 1,
				                "should": [
				                  {
				                    "multi_match": {
				                      "analyzer": "synonyms_analyzer",
				                      "fields": [
				                        "title^3",
				                        "headings^2",
				                        "ai_search_query^2",
				                        "ai_questions^2",
				                        "ai_rag_optimized_summary^1.5",
				                        "body^1"
				                      ],
				                      "minimum_should_match": "2<75%",
				                      "query": "how do I skip rollover in ILM",
				                      "tie_breaker": 0.3,
				                      "type": "best_fields"
				                    }
				                  },
				                  {
				                    "dis_max": {
				                      "queries": [
				                        {
				                          "constant_score": {
				                            "boost": 5,
				                            "filter": {
				                              "terms": {
				                                "api.endpoints": [
				                                  "how do i skip rollover in ilm"
				                                ]
				                              }
				                            }
				                          }
				                        }
				                      ]
				                    }
				                  }
				                ]
				              }
				            }
				          }
				        },
				        "weight": 1.2
				      },
				      {
				        "retriever": {
				          "standard": {
				            "query": {
				              "semantic": {
				                "field": "title.semantic_text",
				                "query": "how do I skip rollover in ILM"
				              }
				            }
				          }
				        },
				        "weight": 0.5
				      },
				      {
				        "retriever": {
				          "standard": {
				            "query": {
				              "semantic": {
				                "field": "summary.semantic_text",
				                "query": "how do I skip rollover in ILM"
				              }
				            }
				          }
				        },
				        "weight": 0.5
				      },
				      {
				        "retriever": {
				          "standard": {
				            "query": {
				              "multi_match": {
				                "analyzer": "synonyms_analyzer",
				                "fields": [
				                  "search_title.completion",
				                  "search_title.completion._2gram",
				                  "search_title.completion._3gram"
				                ],
				                "operator": "and",
				                "query": "how do I skip rollover in ILM",
				                "type": "bool_prefix"
				              }
				            }
				          }
				        },
				        "weight": 1
				      },
				      {
				        "retriever": {
				          "standard": {
				            "query": {
				              "term": {
				                "title.keyword": {
				                  "value": "how do i skip rollover in ilm"
				                }
				              }
				            }
				          }
				        },
				        "weight": 2
				      },
				      {
				        "retriever": {
				          "standard": {
				            "query": {
				              "constant_score": {
				                "filter": {
				                  "match": {
				                    "search_title": {
				                      "fuzziness": "AUTO:4,100",
				                      "max_expansions": 50,
				                      "operator": "and",
				                      "prefix_length": 0,
				                      "query": "how do I skip rollover in ILM"
				                    }
				                  }
				                }
				              }
				            }
				          }
				        },
				        "weight": 1
				      }
				    ]
				  }
				}
				"""
			);

	[Test]
	public void Build_WithRuleset_WrapsTheFusedRetrieverInARuleRetriever()
	{
		using var json = JsonDocument.Parse(Serialize(Build("elasticsearch get started", "docs-ruleset-assembler-prod")));

		var rule = json.RootElement.GetProperty("rule");
		rule.GetProperty("ruleset_ids").GetString().Should().Be("docs-ruleset-assembler-prod");
		rule.GetProperty("match_criteria").GetProperty("query_string").GetString().Should().Be("elasticsearch get started");
		rule.GetProperty("rank_window_size").GetInt32().Should().Be(100);
		rule.GetProperty("retriever").TryGetProperty("linear", out _).Should().BeTrue();
	}

	[Test]
	public void Build_WithDiminishTerms_DemotesMatchingPagesInTheLexicalChildOnly()
	{
		var config = new SearchQueryConfiguration { DiminishTerms = ["plugin", "client"] };
		using var json = JsonDocument.Parse(Serialize(HybridSearchQueryBuilder.Build("rollover", NoFilters, config, 10)));

		var children = json.RootElement.GetProperty("linear").GetProperty("retrievers").EnumerateArray().ToList();
		var boosting = children[0].GetProperty("retriever").GetProperty("standard").GetProperty("query").GetProperty("boosting");
		boosting.GetProperty("negative_boost").GetDouble().Should().Be(0.8);
		boosting.GetProperty("negative").GetRawText().Should().Contain("plugin client");
		boosting.GetProperty("positive").GetRawText().Should().Contain("best_fields");
		children.Skip(1).Should().OnlyContain(c => !c.GetRawText().Contains("boosting"));
	}

	[Test]
	public void Build_WithoutDiminishTerms_SendsNoBoostingQuery() => Serialize(Build("rollover")).Should().NotContain("boosting");

	[Test]
	public void Build_Elasticsearch_HasNoExactTitleChildBecauseTooManyTitlesMatchIt()
	{
		Serialize(Build("elasticsearch")).Should().NotContain("title.keyword");
		Serialize(Build("elasticsearch reference")).Should().Contain("\"title.keyword\":{\"value\":\"elasticsearch reference\"}");
	}

	[Test]
	public void Build_RouteQuery_KeepsTheEndpointMatchInTheLexicalChild() =>
		Serialize(HybridSearchQueryBuilder.BuildLexicalChild("GET /_search"))
			.Should()
			.MatchInlineJsonSnapshot(
				"""
			{
			  "bool": {
			    "minimum_should_match": 1,
			    "should": [
			      {
			        "multi_match": {
			          "analyzer": "synonyms_analyzer",
			          "fields": [
			            "title^3",
			            "headings^2",
			            "ai_search_query^2",
			            "ai_questions^2",
			            "ai_rag_optimized_summary^1.5",
			            "body^1"
			          ],
			          "minimum_should_match": "2<75%",
			          "query": "GET /_search",
			          "tie_breaker": 0.3,
			          "type": "best_fields"
			        }
			      },
			      {
			        "dis_max": {
			          "queries": [
			            {
			              "constant_score": {
			                "boost": 5,
			                "filter": {
			                  "terms": {
			                    "api.endpoints": [
			                      "_search"
			                    ]
			                  }
			                }
			              }
			            }
			          ]
			        }
			      }
			    ]
			  }
			}
			"""
			);

	[Test]
	[Arguments(10, 100)]
	[Arguments(100, 100)]
	[Arguments(101, 200)]
	[Arguments(120, 200)]
	[Arguments(200, 200)]
	[Arguments(240, 300)]
	public void Build_RankWindow_IsTheSameForEveryPageInsideAStepOfOneHundred(int resultWindow, int expectedWindow)
	{
		using var json = JsonDocument.Parse(Serialize(Build("rollover", resultWindow: resultWindow)));

		json.RootElement.GetProperty("linear").GetProperty("rank_window_size").GetInt32().Should().Be(expectedWindow);
	}

	[Test]
	public void Weights_TheDefaultsAreTheConstantsOfTheProduct()
	{
		var weights = SearchWeights.Default;

		weights.Lexical.Should().Be(DocsSearchWeights.Lexical);
		weights.TitleSemantic.Should().Be(DocsSearchWeights.TitleSemantic);
		weights.SummarySemantic.Should().Be(DocsSearchWeights.SummarySemantic);
		weights.ExactTitle.Should().Be(DocsSearchWeights.ExactTitle);
		weights.TitlePrefix.Should().Be(DocsSearchWeights.TitlePrefix);
		weights.TitleTypo.Should().Be(DocsSearchWeights.TitleTypo);
		weights.TieBreaker.Should().Be(DocsSearchWeights.TieBreaker);
		weights.LexicalFields.Should().Equal(DocsSearchWeights.LexicalFields);
		DocsSearchWeights.LexicalFields[0].Should().Be("title^" + DocsSearchWeights.TitleBoost);
	}

	[Test]
	public void Weights_AnExplicitDefaultBuildsTheSameRequestAsNoWeights() =>
		Serialize(
			HybridSearchQueryBuilder.Build("rollover", NoFilters, new SearchQueryConfiguration { Weights = SearchWeights.From([]) }, 10)
		).Should().Be(Serialize(HybridSearchQueryBuilder.Build("rollover", NoFilters, new SearchQueryConfiguration(), 10)));

	[Test]
	public void Weights_TunedValuesReachTheRequest()
	{
		var weights = SearchWeights.From([new("title_boost", "5"), new("tie_breaker", "0.5"), new("lexical", "2.5")]);
		var tuned = Serialize(
			HybridSearchQueryBuilder.Build("rollover", NoFilters, new SearchQueryConfiguration { Weights = weights }, 10)
		);
		var product = Serialize(HybridSearchQueryBuilder.Build("rollover", NoFilters, new SearchQueryConfiguration(), 10));

		tuned.Should().Contain("title^5").And.NotContain("title^3");
		tuned.Should().Contain("\"tie_breaker\":0.5").And.Contain("2.5");
		product.Should().Contain("title^3");
	}

	[Test]
	[Arguments("title_bost", "5", "not a search weight")]
	[Arguments("lexical", "-1", "not a number of at least zero")]
	[Arguments("lexical", "heavy", "not a number of at least zero")]
	public void Weights_AnUnknownNameOrABadValueIsRefusedSoATypoShows(string name, string value, string message) =>
		FluentActions.Invoking(() => SearchWeights.From([new(name, value)])).Should().Throw<ArgumentException>().WithMessage($"*{message}*");

	[Test]
	public void Weights_LexicalChildOutweighsBothSemanticChildrenTogether() =>
		DocsSearchWeights.Lexical.Should().BeGreaterThan(DocsSearchWeights.TitleSemantic + DocsSearchWeights.SummarySemantic);

	[Test]
	public void Weights_AnExactTitleOutweighsATitleWithinOneTypo() =>
		DocsSearchWeights.ExactTitle.Should().BeGreaterThan(DocsSearchWeights.TitleTypo);

	[Test]
	[Arguments("ab cd", false)]
	[Arguments("Troublsehooting connectors", true)]
	public void Build_AddsTheTitleTypoChildOnlyForAWordLongEnoughForATypo(string query, bool expected) =>
		Serialize(Build(query)).Contains("\"fuzziness\"").Should().Be(expected);
}
