// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Operations;

namespace Elastic.ApiExplorer.Tests.Operations;

public class ResponseOrderTests
{
	[Test]
	public void InStatusCodeOrder_SortsNumericCodesAscending()
	{
		var codes = Order("201", "202", "200", "404", "400");

		codes.Should().Equal("200", "201", "202", "400", "404");
	}

	[Test]
	public void InStatusCodeOrder_KeepsNonNumericCodesLastInSpecOrder()
	{
		var codes = Order("default", "404", "2XX", "200");

		codes.Should().Equal("200", "404", "default", "2XX");
	}

	[Test]
	public void InStatusCodeOrder_LeavesAnOrderedSpecAlone()
	{
		var codes = Order("200", "400", "default");

		codes.Should().Equal("200", "400", "default");
	}

	private static string[] Order(params string[] codes) =>
		[.. OperationPageModel.InStatusCodeOrder(codes.Select(static c => new KeyValuePair<string, int>(c, 0))).Select(static p => p.Key)];
}
