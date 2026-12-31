// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Products;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Versions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Configuration.Tests;

public class ProductsConfigurationTests
{
	[Test]
	public void GetProductsByRepositoryName_ProductIdMatch_ReturnsSingleElement()
	{
		var config = ParseProducts(
			"""
			products:
			  elasticsearch:
			    display: Elasticsearch
			    versioning: stack
			"""
		);

		var results = config.GetProductsByRepositoryName("elasticsearch");

		results.Should().HaveCount(1);
		results[0].Id.Should().Be("elasticsearch");
	}

	[Test]
	public void GetProductsByRepositoryName_OwnerRepoForm_UsesLastSegment()
	{
		var config = ParseProducts(
			"""
			products:
			  elasticsearch:
			    display: Elasticsearch
			    versioning: stack
			"""
		);

		var results = config.GetProductsByRepositoryName("elastic/elasticsearch");

		results.Should().HaveCount(1);
		results[0].Id.Should().Be("elasticsearch");
	}

	[Test]
	public void GetProductsByRepositoryName_ThreeProductsSharingRepository_ReturnsAllThree()
	{
		var config = ParseProducts(
			"""
			products:
			  cloud-hosted:
			    display: Cloud Hosted
			    repository: 'cloud'
			    features:
			      public-reference: false
			  cloud-serverless:
			    display: Cloud Serverless
			    repository: 'cloud'
			    features:
			      public-reference: false
			  cloud-enterprise:
			    display: Cloud Enterprise
			    repository: 'cloud'
			    features:
			      public-reference: false
			"""
		);

		var results = config.GetProductsByRepositoryName("cloud");

		results.Should().HaveCount(3);
		results.Select(p => p.Id).Should().Contain(["cloud-hosted", "cloud-serverless", "cloud-enterprise"]);
	}

	[Test]
	public void GetProductsByRepositoryName_BlankRepository_ReturnsEmpty()
	{
		var config = ParseProducts(
			"""
			products:
			  elasticsearch:
			    display: Elasticsearch
			    versioning: stack
			"""
		);

		var results = config.GetProductsByRepositoryName(string.Empty);

		results.Should().BeEmpty();
	}

	[Test]
	public void GetProductsByRepositoryName_UnknownRepository_ReturnsEmpty()
	{
		var config = ParseProducts(
			"""
			products:
			  elasticsearch:
			    display: Elasticsearch
			    versioning: stack
			"""
		);

		var results = config.GetProductsByRepositoryName("nonexistent");

		results.Should().BeEmpty();
	}

	[Test]
	public void GetProductByRepositoryName_SingleMatch_ReturnsProduct()
	{
		var config = ParseProducts(
			"""
			products:
			  elasticsearch:
			    display: Elasticsearch
			    versioning: stack
			"""
		);

		var product = config.GetProductByRepositoryName("elasticsearch");

		product.Should().NotBeNull();
		product.Id.Should().Be("elasticsearch");
	}

	[Test]
	public void GetProductByRepositoryName_MultipleMatches_ReturnsNull()
	{
		var config = ParseProducts(
			"""
			products:
			  cloud-hosted:
			    display: Cloud Hosted
			    repository: 'cloud'
			    features:
			      public-reference: false
			  cloud-serverless:
			    display: Cloud Serverless
			    repository: 'cloud'
			    features:
			      public-reference: false
			"""
		);

		var product = config.GetProductByRepositoryName("cloud");

		product.Should().BeNull();
	}

	[Test]
	public void GetProductByRepositoryName_NoMatch_ReturnsNull()
	{
		var config = ParseProducts(
			"""
			products:
			  elasticsearch:
			    display: Elasticsearch
			    versioning: stack
			"""
		);

		var product = config.GetProductByRepositoryName("nonexistent");

		product.Should().BeNull();
	}

	[Test]
	public void GetProductsByRepositoryName_ActualCloudProducts_ReturnsThreeProducts()
	{
		var config = LoadActualProductsConfiguration();

		var results = config.GetProductsByRepositoryName("cloud");

		results.Should().HaveCount(3, "elastic/cloud hosts cloud-hosted, cloud-serverless, and cloud-enterprise");
		results.Select(p => p.Id).Should().Contain(["cloud-hosted", "cloud-serverless", "cloud-enterprise"]);
	}

	[Test]
	public void CreateProducts_VersioningSystemUnknownToTheCode_ResolvesFromVersionsYml()
	{
		var system = new VersioningSystem
		{
			Id = new VersioningSystemId("my-library"),
			Base = new SemVersion(1, 0, 0),
			Current = new SemVersion(1, 4, 0)
		};
		var versions = new VersioningSystemCatalog
		{
			VersioningSystems = new Dictionary<VersioningSystemId, VersioningSystem> { [system.Id] = system }
		};
		using var reader = new StringReader(
			"""
			products:
			  my-library:
			    display: My Library
			    versioning: My-Library
			"""
		);

		var config = ProductExtensions.CreateProducts(reader, versions);

		config.Products["my-library"].VersioningSystem.Should().BeSameAs(system);
	}

	[Test]
	public void Hub_SlashesAroundThePath_AreDropped()
	{
		var config = ParseProducts(
			"""
			products:
			  kibana:
			    display: Kibana
			    versioning: stack
			    hub: '/products/kibana/'
			"""
		);

		config.Products["kibana"].Hub.Should().Be("products/kibana");
	}

	[Test]
	public void Hub_Omitted_IsNull()
	{
		var config = ParseProducts(
			"""
			products:
			  kibana:
			    display: Kibana
			    versioning: stack
			"""
		);

		config.Products["kibana"].Hub.Should().BeNull();
	}

	[Test]
	public void Hub_AbsoluteUrl_Throws()
	{
		var act =
			() => ParseProducts(
				"""
			products:
			  kibana:
			    display: Kibana
			    versioning: stack
			    hub: 'https://www.elastic.co/docs/products/kibana'
			"""
			);

		act.Should().Throw<InvalidOperationException>().WithMessage("*'kibana'*'hub'*products/kibana*");
	}

	[Test]
	public void Hub_ActualConfiguration_LinksTheStackProductsToTheirHubs()
	{
		var config = LoadActualProductsConfiguration();

		var hubs = config.Products.Values.Where(p => p.Hub is not null).ToDictionary(p => p.Id, p => p.Hub);

		hubs.Should().BeEquivalentTo(new Dictionary<string, string?>
		{
			["elastic-stack"] = "products/elastic-stack",
			["elasticsearch"] = "products/elasticsearch",
			["kibana"] = "products/kibana",
			["logstash"] = "products/logstash"
		});
	}

	private static ProductCatalog ParseProducts(string yaml)
	{
		var provider = new ConfigurationFileProvider(new NullLoggerFactory(), new ConfigurationFileSystem());
		var versionsConfig = provider.CreateVersionConfiguration();
		using var reader = new StringReader(yaml);
		return ProductExtensions.CreateProducts(reader, versionsConfig);
	}

	private static ProductCatalog LoadActualProductsConfiguration()
	{
		var provider = new ConfigurationFileProvider(new NullLoggerFactory(), new ConfigurationFileSystem());
		var versionsConfig = provider.CreateVersionConfiguration();
		return provider.CreateProducts(versionsConfig);
	}
}
