// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AwesomeAssertions;
using Documentation.Fake;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Fake.Tests;

/// <summary>The fake navigation search answers from the pages of the built fake site, in the shape the finder reads.</summary>
public class FakeNavigationSearchTests
{
	private static readonly FakeOptions WithApi = FakeOptions.Default with { Size = WorldSize.Small, Api = true };

	private static async Task<JsonElement> SearchAsync(string q, string type, Cancel ct)
	{
		var site = await FakeSites.BuildAsync("assembler", WithApi, ct);
		return JsonElement.Parse(FakeNavigationSearch.Search(site, q, type, "1"));
	}

	[Test]
	public async Task Search_ForAnOperationName_GivesOperationsWithMethodRouteAndParents()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var root = await SearchAsync("create", "api", ct);

		var results = root.GetProperty("results").EnumerateArray().ToArray();
		results.Should().NotBeEmpty();
		var operation = results.First(r => r.GetProperty("url").GetString()!.Contains("/operation/", StringComparison.Ordinal));
		operation.GetProperty("title").GetString().Should().Contain("<mark>");
		operation.GetProperty("routes")[0].GetProperty("methods")[0].GetString().Should().Be("post");
		operation
			.GetProperty("parents")
			.EnumerateArray()
			.Select(p => p.GetProperty("title").GetString())
			.Should()
			.StartWith("Docs", "APIs");
		results
			.Select(r => r.GetProperty("url").GetString())
			.Should()
			.OnlyHaveUniqueItems()
			.And
			.NotContain(u => u!.Contains("/v9", StringComparison.Ordinal));
	}

	[Test]
	public async Task Search_ForNothingThatExists_GivesNoResults()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var root = await SearchAsync("zzzz-no-such-page", "api", ct);

		root.GetProperty("results").GetArrayLength().Should().Be(0);
		root.GetProperty("totalResults").GetInt32().Should().Be(0);
	}
}
