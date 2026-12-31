// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Authoring.Tests.Blocks;

public class AdmonitionInList : MarkdownTest
{
	protected override string Markdown => """
		- List Item 1
		  :::::{note}
		  Hello, World!
		  :::::
		""";

	[Test, DisplayName("validate HTML")]
	public async Task ValidateHtml() =>
		await Docs.ConvertsToHtml(
			"""
		<ul>
		    <li>List Item 1
		        <div class="admonition note">
		            <div class="admonition-header">
		                <span class="admonition-title">Note</span>
		            </div>
		            <div class="admonition-content">
		                <p>Hello, World!</p>
		            </div>
		        </div>
		    </li>
		</ul>
		"""
		);

	[Test, DisplayName("has no errors")]
	public async Task HasNoErrors() => await Docs.HasNoErrors();
}

public class AdmonitionWithAppliesTo : MarkdownTest
{
	protected override string Markdown =>
		"""
		:::{note}
		:applies_to: stack: ga
		This is a note with applies_to information.
		:::
		:::{warning}
		:applies_to: serverless: ga
		This is a warning with applies_to information.
		:::
		:::{tip}
		:applies_to: elasticsearch: preview
		This is a tip with applies_to information.
		:::
		:::{important}
		:applies_to: stack: ga, serverless: ga
		This is an important notice with applies_to information.
		:::
		:::{admonition} Custom Admonition
		:applies_to: stack: ga, serverless: ga, elasticsearch: preview
		This is a custom admonition with applies_to information.
		:::
		""";

	[Test, DisplayName("validate HTML")]
	public async Task ValidateHtml() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="admonition note">
				<div class="admonition-header">
					<span class="admonition-title">Note</span>
					<span class="applies applies-admonition">
						<span class="applies-popover applies-popover--inline" data-applies-popover="">
							<button type="button" class="applies-badge applies-badge--ga applies-popover__trigger" tabindex="0" data-applies-trigger="">
								<span class="applies-badge__product">Stack</span>
							</button>
							<span class="applies-popover__panel" data-applies-panel="">
								<span class="applies-popover__description">The
									<strong>Elastic Stack</strong>
									includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</span>
								<span class="applies-popover__heading">Availability</span>
								<span class="applies-popover__availability" role="list">
									<span class="applies-popover__item applies-popover__item--ga" role="listitem">
										<span class="applies-popover__item-name">Generally available</span>
										<span class="applies-popover__item-description">This functionality is generally available and ready for production usage.</span>
									</span>
								</span>
								<span class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</span>
								<span class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
									<a href="https://www.elastic.co/docs/release-notes">release notes</a>
									for changes.</span>
							</span>
						</span>
					</span>
					<span class="admonition-title__separator"></span>
				</div>
				<div class="admonition-content">
					<p>This is a note with applies_to information.</p>
				</div>
			</div>
			<div class="admonition warning">
				<div class="admonition-header">
					<span class="admonition-title">Warning</span>
					<span class="applies applies-admonition">
						<span class="applies-popover applies-popover--inline" data-applies-popover="">
							<button type="button" class="applies-badge applies-badge--ga applies-popover__trigger" tabindex="0" data-applies-trigger="">
								<span class="applies-badge__product">Serverless</span>
							</button>
							<span class="applies-popover__panel" data-applies-panel="">
								<span class="applies-popover__description">
									<strong>Elastic Cloud Serverless</strong>
									projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</span>
								<span class="applies-popover__heading">Availability</span>
								<span class="applies-popover__availability" role="list">
									<span class="applies-popover__item applies-popover__item--ga" role="listitem">
										<span class="applies-popover__item-name">Generally available</span>
										<span class="applies-popover__item-description">This functionality is generally available and ready for production usage.</span>
									</span>
								</span>
								<span class="applies-popover__info">Serverless interfaces and procedures might differ from classic Elastic Stack deployments.</span>
							</span>
						</span>
					</span>
					<span class="admonition-title__separator"></span>
				</div>
				<div class="admonition-content">
					<p>This is a warning with applies_to information.</p>
				</div>
			</div>
			<div class="admonition tip">
				<div class="admonition-header">
					<span class="admonition-title">Tip</span>
					<span class="applies applies-admonition">
						<span class="applies-popover applies-popover--inline" data-applies-popover="">
							<button type="button" class="applies-badge applies-badge--preview applies-popover__trigger" tabindex="0" data-applies-trigger="">
								<span class="applies-badge__product">Serverless Elasticsearch</span>
								<span class="applies-badge__status">
									<span class="applies-badge__lifecycle">Preview</span>
								</span>
							</button>
							<span class="applies-popover__panel" data-applies-panel="">
								<span class="applies-popover__description">
									<strong>Elastic Cloud Serverless</strong>
									projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</span>
								<span class="applies-popover__heading">Availability</span>
								<span class="applies-popover__availability" role="list">
									<span class="applies-popover__item applies-popover__item--preview" role="listitem">
										<span class="applies-popover__item-name">Preview</span>
										<span class="applies-popover__item-description">This functionality is in technical preview and is ready for evaluation. Use with caution in production; it is not recommended for mission-critical workloads. Elastic will work to fix any issues, but features in technical preview are not subject to the support SLA of official GA features. Specific Support terms apply.</span>
									</span>
								</span>
							</span>
						</span>
					</span>
					<span class="admonition-title__separator"></span>
				</div>
				<div class="admonition-content">
					<p>This is a tip with applies_to information.</p>
				</div>
			</div>
			<div class="admonition important">
				<div class="admonition-header">
					<span class="admonition-title">Important</span>
				</div>
				<div class="admonition-content">
					<p>This is an important notice with applies_to information.</p>
				</div>
			</div>
			<div class="admonition admonition plain">
				<div class="admonition-header">
					<span class="admonition-title">Custom Admonition</span>
				</div>
				<div class="admonition-content">
					<p>This is a custom admonition with applies_to information.</p>
				</div>
			</div>
			"""
		);

	[Test, DisplayName("has no errors")]
	public async Task HasNoErrors() => await Docs.HasNoErrors();
}

public class NestedAdmonitionInList : MarkdownTest
{
	protected override string Markdown =>
		"""
		:::{note}

		- List Item 1
		  :::::{note}
		  Hello, World!
		  :::::

		## What

		:::
		""";

	[Test, DisplayName("validate HTML")]
	public async Task ValidateHtml() =>
		await Docs.ConvertsToHtml(
			"""
		<div class="admonition note">
			<div class="admonition-header">
				<span class="admonition-title">Note</span>
			</div>
			<div class="admonition-content">
				<ul>
					<li>List Item 1
						<div class="admonition note">
							<div class="admonition-header">
								<span class="admonition-title">Note</span>
							</div>
							<div class="admonition-content">
								<p>Hello, World!</p>
							</div>
						</div>
					</li>
				</ul>
			</div>
		</div>
		<div class="heading-wrapper" id="what">
			<h2>
				<a class="headerlink" href="#what">What</a>
			</h2>
		</div>
		"""
		);

	[Test, DisplayName("has no errors")]
	public async Task HasNoErrors() => await Docs.HasNoErrors();
}

public class NestedAdmonitionInListWithHeading : MarkdownTest
{
	protected override string Markdown =>
		"""
		# heading

		:::{note}

		- List Item 1
		  :::{note}
		  Hello, World!
		  :::

		## What

		:::
		""";

	[Test, DisplayName("validate HTML")]
	public async Task ValidateHtml() =>
		await Docs.ConvertsToHtml(
			"""
		<div class="heading-wrapper" id="heading">
			<h1>
				<a class="headerlink" href="#heading">heading</a>
			</h1>
		</div>
		<div class="admonition note">
			<div class="admonition-header">
				<span class="admonition-title">Note</span>
			</div>
			<div class="admonition-content">
				<ul>
					<li>List Item 1
						<div class="admonition note">
							<div class="admonition-header">
								<span class="admonition-title">Note</span>
							</div>
							<div class="admonition-content">
								<p>Hello, World!</p>
							</div>
						</div>
					</li>
				</ul>
			</div>
		</div>
		<div class="heading-wrapper" id="what">
			<h2>
				<a class="headerlink" href="#what">What</a>
			</h2>
		</div>
		"""
		);

	[Test, DisplayName("has no errors")]
	public async Task HasNoErrors() => await Docs.HasNoErrors();
}

public class NestedAdmonitionInListWithHeadingInsideAdmonition : MarkdownTest
{
	protected override string Markdown =>
		"""
		# heading

		:::::{note}

		- List Item 1
		  ::::{note}
		  Hello, World!
		  ::::

		## What

		:::::
		""";

	[Test, DisplayName("validate HTML")]
	public async Task ValidateHtml() =>
		await Docs.ConvertsToHtml(
			"""
		<div class="heading-wrapper" id="heading">
			<h1>
				<a class="headerlink" href="#heading">heading</a>
			</h1>
		</div>
		<div class="admonition note">
			<div class="admonition-header">
				<span class="admonition-title">Note</span>
			</div>
			<div class="admonition-content">
				<ul>
					<li>List Item 1
						<div class="admonition note">
							<div class="admonition-header">
								<span class="admonition-title">Note</span>
							</div>
							<div class="admonition-content">
								<p>Hello, World!</p>
							</div>
						</div>
					</li>
				</ul>
				<div class="heading-wrapper" id="what">
					<h2>
						<a class="headerlink" href="#what">What</a>
					</h2>
				</div>
			</div>
		</div>
		"""
		);

	[Test, DisplayName("has no errors")]
	public async Task HasNoErrors() => await Docs.HasNoErrors();
}
