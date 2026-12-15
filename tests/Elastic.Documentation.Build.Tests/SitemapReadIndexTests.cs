// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Assembler.Building;
using Elastic.Documentation.Configuration;

namespace Elastic.Documentation.Build.Tests;

/// <summary><c>assembler sitemap</c> reads the index that <c>assembler index</c> wrote for the same environment and instance.</summary>
public class SitemapReadIndexTests
{
	private static DocumentationEndpoints Endpoints(string? instance) =>
		new() { Elasticsearch = ElasticsearchEndpoint.Default, Environment = "preview", Instance = instance };

	[Test]
	public void ReadIndex_WithoutInstance_IsTheIndexOfTheEnvironment() =>
		AssemblerSitemapService.ReadIndex(Endpoints(instance: null)).Should().Be("docs-assembler.semantic-preview-latest");

	[Test]
	public void ReadIndex_WithInstance_IsTheIndexOfTheInstance() =>
		AssemblerSitemapService.ReadIndex(Endpoints("pr-a")).Should().Be("docs-assembler.semantic-preview_pr-a-latest");
}
