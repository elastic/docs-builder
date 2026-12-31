// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Markdown.Page;

namespace Elastic.Markdown.Tests;

public class ProductHubLinksTests
{
	private static readonly Product Kibana = new() { Id = "kibana", DisplayName = "Kibana", Hub = "products/kibana" };
	private static readonly Product Elasticsearch = new()
	{
		Id = "elasticsearch",
		DisplayName = "Elasticsearch",
		Hub = "products/elasticsearch"
	};
	private static readonly Product Ecctl = new() { Id = "ecctl", DisplayName = "Elastic Cloud Control ECCTL" };

	[Test]
	public void For_AssemblerBuild_PrefixesTheHubWithTheSitePath()
	{
		var links = ProductHubLinks.For([Kibana], BuildType.Assembler, "/docs", "/docs/reference/kibana/settings");

		links.Should().Equal(new ProductHubLink("kibana", "Kibana", "/docs/products/kibana"));
	}

	[Test]
	public void For_IsolatedBuild_LinksToThePublishedHub()
	{
		var links = ProductHubLinks.For([Kibana], BuildType.Isolated, "/elastic/kibana/pull/1", "/elastic/kibana/pull/1/settings");

		links.Should().Equal(new ProductHubLink("kibana", "Kibana", "https://www.elastic.co/docs/products/kibana"));
	}

	[Test]
	public void For_CodexBuild_HasNoLinks()
	{
		var links = ProductHubLinks.For([Kibana], BuildType.Codex, null, "/settings");

		links.Should().BeEmpty();
	}

	[Test]
	public void For_SeveralProducts_KeepsThoseWithAHubInDisplayNameOrder()
	{
		var links = ProductHubLinks.For([Kibana, Ecctl, Elasticsearch], BuildType.Assembler, "/docs", "/docs/explore");

		links.Select(l => l.ProductName).Should().Equal("Elasticsearch", "Kibana");
	}

	[Test]
	public void For_TheHubPageItself_DoesNotLinkToItself()
	{
		var links = ProductHubLinks.For([Kibana, Elasticsearch], BuildType.Assembler, "/docs", "/docs/products/kibana/");

		links.Select(l => l.ProductName).Should().Equal("Elasticsearch");
	}
}
