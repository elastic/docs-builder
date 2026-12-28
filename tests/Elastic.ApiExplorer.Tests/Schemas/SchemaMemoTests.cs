// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Model;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Tests.Schemas;

public class SchemaMemoTests
{
	private const string Spec =
		"""
		{"openapi":"3.1.0","info":{"title":"t","version":"1"},"paths":{},
		"components":{"schemas":{
		"A":{"type":"object","title":"A title"},
		"B":{"type":"object","title":"B title"}
		}}}
		""";

	[Test]
	public async Task Get_SameSchemaTwice_ComputesOnce()
	{
		var document = await TestSpecs.LoadSpecAsync(Spec);
		var a = document.Components!.Schemas!["A"];
		var calls = 0;
		var memo = new SchemaMemo<string?>(s =>
		{
			_ = Interlocked.Increment(ref calls);
			return s.Title;
		});

		var first = memo.Get(a);
		var second = memo.Get(a);

		first.Should().Be("A title");
		second.Should().BeSameAs(first);
		calls.Should().Be(1);
	}

	[Test]
	public async Task Get_DifferentSchemas_KeepsEachValue()
	{
		var document = await TestSpecs.LoadSpecAsync(Spec);
		var memo = new SchemaMemo<string?>(s => s.Title);

		memo.Get(document.Components!.Schemas!["A"]).Should().Be("A title");
		memo.Get(document.Components!.Schemas!["B"]).Should().Be("B title");
	}
}
