// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Model;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Tests.Schemas;

public class SchemaAnalysisCacheTests
{
	private const string Spec =
		"""
		{"openapi":"3.1.0","info":{"title":"t","version":"1"},"paths":{},
		"components":{"schemas":{
		"Base":{"type":"object","properties":{"id":{"type":"string"}}},
		"Child":{"allOf":[{"$ref":"#/components/schemas/Base"},{"type":"object","properties":{"kind":{"type":"string","enum":["child"]}}}]}
		}}}
		""";

	[Test]
	public async Task Flatten_AnalyzersSharingACache_FoldTheSchemaOnce()
	{
		var document = await TestSpecs.LoadSpecAsync(Spec);
		var cache = new SchemaAnalysisCache();
		var child = document.Components!.Schemas!["Child"];

		var first = new SchemaAnalyzer(document, analysisCache: cache).Flatten(child);
		var second = new SchemaAnalyzer(document, analysisCache: cache).Flatten(child);

		second.Should().BeSameAs(first);
		first.Properties.Keys.Should().BeEquivalentTo(["id", "kind"]);
	}

	[Test]
	public async Task Flatten_AnalyzersWithoutASharedCache_EachFoldTheSchema()
	{
		var document = await TestSpecs.LoadSpecAsync(Spec);
		var child = document.Components!.Schemas!["Child"];

		var first = new SchemaAnalyzer(document).Flatten(child);
		var second = new SchemaAnalyzer(document).Flatten(child);

		second.Should().NotBeSameAs(first);
		second.Properties.Keys.Should().Equal(first.Properties.Keys);
	}

	[Test]
	public async Task GetEnumValues_AnalyzersSharingACache_ReadTheValuesOnce()
	{
		var document = await TestSpecs.LoadSpecAsync(Spec);
		var cache = new SchemaAnalysisCache();
		var kind = document.Components!.Schemas!["Child"].AllOf![1].Properties!["kind"];

		var first = new SchemaAnalyzer(document, analysisCache: cache).GetEnumValues(kind);
		var second = new SchemaAnalyzer(document, analysisCache: cache).GetEnumValues(kind);

		second.Should().BeSameAs(first);
		first.Should().Equal("child");
	}

	[Test]
	public async Task GetTypeInfo_AnalyzersSharingACache_ClassifyTheSchemaOnce()
	{
		var document = await TestSpecs.LoadSpecAsync(Spec);
		var cache = new SchemaAnalysisCache();
		var child = document.Components!.Schemas!["Child"];

		var first = new SchemaAnalyzer(document, analysisCache: cache).GetTypeInfo(child);
		var second = new SchemaAnalyzer(document, analysisCache: cache).GetTypeInfo(child);

		second.Should().BeSameAs(first);
	}

	[Test]
	public async Task GetTypeInfo_AnalyzerOfATypePage_DoesNotShareWhatItClassified()
	{
		var document = await TestSpecs.LoadSpecAsync(Spec);
		var cache = new SchemaAnalysisCache();
		var child = document.Components!.Schemas!["Child"];

		var onTypePage = new SchemaAnalyzer(document, "Child", analysisCache: cache).GetTypeInfo(child);
		var elsewhere = new SchemaAnalyzer(document, analysisCache: cache).GetTypeInfo(child);

		elsewhere.Should().NotBeSameAs(onTypePage);
		cache.TypeInfos.Should().ContainSingle();
	}

	[Test]
	public async Task GetListedUnion_AnalyzersSharingACache_BuildTheOptionsOnce()
	{
		var document = await TestSpecs.LoadSpecAsync(Union);
		var cache = new SchemaAnalysisCache();
		var either = document.Components!.Schemas!["Either"];

		var first = new SchemaAnalyzer(document, analysisCache: cache).GetListedUnion(either);
		var second = new SchemaAnalyzer(document, analysisCache: cache).GetListedUnion(either);

		first.Should().NotBeNull();
		second!.Value.Options.Should().BeSameAs(first!.Value.Options);
		new SchemaAnalyzer(document, "Either", analysisCache: cache).GetListedUnion(either)!
			.Value
			.Options
			.Should()
			.NotBeSameAs(first.Value.Options);
	}

	private const string Union =
		"""
		{"openapi":"3.1.0","info":{"title":"t","version":"1"},"paths":{},
		"components":{"schemas":{
		"A":{"type":"object","properties":{"a":{"type":"string"}}},
		"B":{"type":"object","properties":{"b":{"type":"string"}}},
		"Either":{"oneOf":[{"$ref":"#/components/schemas/A"},{"$ref":"#/components/schemas/B"}]}
		}}}
		""";
}
