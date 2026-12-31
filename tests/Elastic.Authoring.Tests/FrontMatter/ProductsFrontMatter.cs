// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;

namespace Elastic.Authoring.Tests.FrontMatter;

static file class FrontMatterHelper
{
	public static Scenario WithYaml(string yaml) =>
		Setup.Document($"---\n{yaml}\n---\n# Test Page\n\nThis is a test page with products frontmatter.\n");

	public static Scenario WithDocsetProducts(string markdown) =>
		Setup.Generate(new SetupOptions { DocsetProducts = ["elasticsearch"] }, [Index(markdown)]);
}

public class ProductsFrontMatterInHtml : AuthoringTest
{
	protected override Scenario Scenario =>
		FrontMatterHelper.WithYaml("""
			products:
			  - id: elasticsearch
			  - id: ecctl
			""");

	[Test, DisplayName("includes products meta tags when products are specified")]
	public async Task IncludesProductsMetaTags()
	{
		// The meta tags live in <head>, which ContainsHtml does not look at, so check the raw page.
		await Docs.Converts("index.md").ContainsRawHtml(
			"""<meta class="elastic" name="product_name" content="Elasticsearch,Elastic Cloud Control ECCTL"/>"""
		);
		await Docs.Converts("index.md").ContainsRawHtml(
			"""<meta name="DC.subject" content="Elasticsearch,Elastic Cloud Control ECCTL"/>"""
		);
	}

	[Test, DisplayName("does not include products meta tags when no products are specified")]
	public async Task DoesNotIncludeProductsMetaTags()
	{
		var noProducts = Setup.Document(
			"""
			# Test Page

			This is a test page without products frontmatter.
			"""
		);
		var result = await noProducts.Converts("index.md").Inner;
		result.Html.Should().NotContain("product_name");
		result.Html.Should().NotContain("DC.subject");
	}
}

public class ProductsFrontMatterInLlmMarkdown : AuthoringTest
{
	protected override Scenario Scenario =>
		FrontMatterHelper.WithYaml("""
			products:
			  - id: elasticsearch
			  - id: ecctl
			""");

	[Test, DisplayName("includes products in frontmatter when products are specified")]
	public async Task IncludesProductsInFrontMatter()
	{
		var file = await Docs.Converts("index.md").MarkdownFile();
		var frontMatter = file.YamlFrontMatter;
		frontMatter.Should().NotBeNull();
		var products = frontMatter.Products;
		products.Should().NotBeNull();
		products.Count.Should().Be(2);
		var ids = products.Select(p => p.Id).ToHashSet();
		ids.Should().Contain("elasticsearch");
		ids.Should().Contain("ecctl");
	}

	[Test, DisplayName("does not include products in frontmatter when no products are specified")]
	public async Task DoesNotIncludeProducts()
	{
		var noProducts = Setup.Document(
			"""
			# Test Page

			This is a test page without products frontmatter.
			"""
		);
		var file = await noProducts.Converts("index.md").MarkdownFile();
		var products = file.YamlFrontMatter?.Products;
		products?.Count.Should().Be(0);
	}
}

public class DocsetProductsMerging : AuthoringTest
{
	private static readonly Scenario DocsetOnly = FrontMatterHelper.WithDocsetProducts(
		"""
			# Test Page

			This is a test page without frontmatter products.
			"""
	);

	private static readonly Scenario DocsetAndFrontmatter = FrontMatterHelper.WithDocsetProducts(
		"""
			---
			products:
			  - id: ecctl
			---
			# Test Page

			This page has both docset and frontmatter products.
			"""
	);

	protected override Scenario Scenario => DocsetOnly; // satisfies abstract; tests run on static scenarios

	[Test, DisplayName("docset products appear in HTML when no frontmatter products")]
	public async Task DocsetProductsAppearInHtml() =>
		await DocsetOnly.Converts("index.md").ContainsRawHtml("""<meta class="elastic" name="product_name" content="Elasticsearch"/>""");

	[Test, DisplayName("docset products merge with frontmatter products")]
	public async Task DocsetProductsMergeWithFrontmatter()
	{
		await DocsetAndFrontmatter.Converts("index.md").ContainsRawHtml(
			"""<meta class="elastic" name="product_name" content="Elasticsearch,Elastic Cloud Control ECCTL"/>"""
		);
		await DocsetAndFrontmatter.Converts("index.md").ContainsRawHtml(
			"""<meta name="DC.subject" content="Elasticsearch,Elastic Cloud Control ECCTL"/>"""
		);
	}
}

public class ProductHubLinksUnderTheTitle : AuthoringTest
{
	protected override Scenario Scenario =>
		Setup.Document(
			"""
			---
			products:
			  - id: logstash
			  - id: kibana
			  - id: ecctl
			---
			# Test Page

			Body.
			"""
		);

	[Test, DisplayName("links to the hub of each product that has one, in display-name order")]
	public async Task RendersHtml() =>
		await Docs.ConvertsToHtml(
			"""
			<nav class="product-hubs" aria-labelledby="product-hubs-label">
				<span class="product-hubs__label" id="product-hubs-label">This page includes content about:</span>
				<ul class="product-hubs__list">
					<li>
						<a class="product-hub-link" href="https://www.elastic.co/docs/products/kibana" title="View all Kibana docs" aria-label="View all Kibana docs">
							<span class="product-hub-link__icon">
								<svg xmlns="http://www.w3.org/2000/svg" viewBox="4 0 24.935 31.991" aria-hidden="true">
									<g fill="none" fill-rule="evenodd" transform="translate(4)">
										<polygon fill="#F04E98" points="0 0 0 28.789 24.935 .017"></polygon>
										<path class="euiIcon__fillNegative" d="M0,12 L0,28.789 L11.906,15.051 C8.368,13.115 4.317,12 0,12"></path>
										<path fill="#00BFB3" d="M14.4785,16.664 L2.2675,30.754 L1.1945,31.991 L24.3865,31.991 C23.1345,25.699 19.5035,20.272 14.4785,16.664"></path>
									</g>
								</svg>
							</span>
							Kibana
						</a>
					</li>
					<li>
						<a class="product-hub-link" href="https://www.elastic.co/docs/products/logstash" title="View all Logstash docs" aria-label="View all Logstash docs">
							<span class="product-hub-link__icon">
								<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" aria-hidden="true">
									<g transform="translate(3)">
										<polygon fill="#3EBEB0" points="16 32 27 32 27 20 16 20"></polygon>
										<path fill="#FEC514" d="M1,0 L0,0 L0,20 L13,20 L13,12 C13,5.373 7.627,0 1,0"></path>
										<path class="euiIcon__fillNegative" d="M0,20 L0,20 C0,26.627 5.373,32 12,32 L13,32 L13,20 L0,20 Z"></path>
									</g>
								</svg>
							</span>
							Logstash
						</a>
					</li>
				</ul>
			</nav>
			<p>Body.</p>
			"""
		);
}

public class ProductHubLinksAfterAppliesTo : AuthoringTest
{
	protected override Scenario Scenario =>
		Setup.Document(
			"""
			---
			products:
			  - id: kibana
			applies_to:
			  stack: ga
			---
			# Test Page

			Body.
			"""
		);

	[Test, DisplayName("follows the applies-to badges on their own line")]
	public async Task RendersHtml() =>
		await Docs.ConvertsToHtml(
			"""
			<p class="applies applies-block">
				<applies-to-popover badge-key="Stack" lifecycle-class="ga" lifecycle-name="GA" show-lifecycle-name="false" show-version="false" has-multiple-lifecycles="false" popover-data="{&quot;productDescription&quot;:&quot;The \u003Cstrong\u003EElastic Stack\u003C/strong\u003E includes Elastic\u0027s core products such as Elasticsearch, Kibana, Logstash, and Beats.&quot;,&quot;availabilityItems&quot;:[{&quot;text&quot;:&quot;Generally available&quot;,&quot;lifecycleDescription&quot;:&quot;This functionality is generally available and ready for production usage.&quot;}],&quot;additionalInfo&quot;:&quot;Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.&quot;,&quot;showVersionNote&quot;:true,&quot;versionNote&quot;:&quot;This documentation corresponds to the latest patch available for each minor version. If you\u0027re not using the latest patch, check the \u003Ca href=\u0022https://www.elastic.co/docs/release-notes\u0022\u003Erelease notes\u003C/a\u003E for changes.&quot;}" show-popover="true" is-inline="false"></applies-to-popover>
			</p>
			<nav class="product-hubs" aria-labelledby="product-hubs-label">
				<span class="product-hubs__label" id="product-hubs-label">This page includes content about:</span>
				<ul class="product-hubs__list">
					<li>
						<a class="product-hub-link" href="https://www.elastic.co/docs/products/kibana" title="View all Kibana docs" aria-label="View all Kibana docs">
							<span class="product-hub-link__icon">
								<svg xmlns="http://www.w3.org/2000/svg" viewBox="4 0 24.935 31.991" aria-hidden="true">
									<g fill="none" fill-rule="evenodd" transform="translate(4)">
										<polygon fill="#F04E98" points="0 0 0 28.789 24.935 .017"></polygon>
										<path class="euiIcon__fillNegative" d="M0,12 L0,28.789 L11.906,15.051 C8.368,13.115 4.317,12 0,12"></path>
										<path fill="#00BFB3" d="M14.4785,16.664 L2.2675,30.754 L1.1945,31.991 L24.3865,31.991 C23.1345,25.699 19.5035,20.272 14.4785,16.664"></path>
									</g>
								</svg>
							</span>
							Kibana
						</a>
					</li>
				</ul>
			</nav>
			<p>Body.</p>
			"""
		);
}

public class NoProductHubLinksWithoutAHub : AuthoringTest
{
	protected override Scenario Scenario =>
		FrontMatterHelper.WithYaml("""
			products:
			  - id: elasticsearch
			""");

	[Test, DisplayName("renders no hub links when no product has a hub")]
	public async Task RendersNoHubLinks() => await Docs.DoesNotConvertToContainingHtml("product-hubs");
}
