// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using AppliesToRole = Elastic.Markdown.Myst.Roles.AppliesTo.AppliesToRole;

namespace Elastic.Authoring.Tests.Inline;

public class ParsesInlineAppliesToRole : MarkdownTest
{
	protected override string Markdown => """

		This is an inline {applies_to}`stack: preview 9.1` element.
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(1);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo { Stack = Applies("preview 9.1.0") });
	}

	[Test, DisplayName("validate HTML: generates link and alt attr")]
	public async Task ValidateHtml() =>
		await Docs.ConvertsToHtml(
			"""
			<p>This is an inline
				<span class="applies applies-inline">
					<span class="applies-popover applies-popover--inline" data-applies-popover="">
						<button type="button" class="applies-badge applies-badge--preview applies-popover__trigger" tabindex="0" data-applies-trigger="">
							<span class="applies-badge__product">Stack</span>
							<span class="applies-badge__status">
								Planned</span>
						</button>
						<span class="applies-popover__panel" data-applies-panel="">
							<span class="applies-popover__description">The
								<strong>Elastic Stack</strong>
								includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</span>
							<span class="applies-popover__heading">Availability</span>
							<span class="applies-popover__availability" role="list">
								<span class="applies-popover__item applies-popover__item--preview" role="listitem">
									<span class="applies-popover__item-name">Planned</span>
									<span class="applies-popover__item-description">We plan to add this functionality in a future Elastic Stack update. Subject to changes.</span>
								</span>
							</span>
							<span class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</span>
							<span class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
								<a href="https://www.elastic.co/docs/release-notes">release notes</a>
								for changes.</span>
						</span>
					</span>
				</span>
				element.</p>
			"""
		);
}

public class ParsesNestedEssMoniker : MarkdownTest
{
	protected override string Markdown => """

		This is an inline {applies_to}`ess: preview` element.
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(1);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo
		{
			Deployment = new DeploymentApplicability { Ess = Applies("preview") }
		});
	}
}

public class ParsesNestedEchMonikerAsEss : MarkdownTest
{
	protected override string Markdown => """

		This is an inline {applies_to}`ech: preview` element.
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(1);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo
		{
			Deployment = new DeploymentApplicability { Ess = Applies("preview") }
		});
	}
}

public class ParsesPreviewShortcut : MarkdownTest
{
	protected override string Markdown => """

		This is an inline {preview}`9.1` element.
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(1);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo { Product = Applies("preview 9.1.0") });
	}
}

public class ParsesAppliesToWithoutVersionInTable : MarkdownTest
{
	protected override string Markdown =>
		"""
		| col1 | col2                         |
		|------|------------------------------|
		| test | {applies_to}`ece: removed`   |
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(1);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo
		{
			Deployment = new DeploymentApplicability { Ece = Applies("removed") }
		});
	}
}

public class ParsesAppliesToWithTextAfterwards : MarkdownTest
{
	protected override string Markdown => """
		{applies_to}`ece: removed` hello world
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(1);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo
		{
			Deployment = new DeploymentApplicability { Ece = Applies("removed") }
		});
	}
}

public class ParsesMultipleAppliesToInOneLine : MarkdownTest
{
	protected override string Markdown => """
		{applies_to}`ece: removed` {applies_to}`ece: removed`
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(2);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo
		{
			Deployment = new DeploymentApplicability { Ece = Applies("removed") }
		});
	}
}

public class RenderPreviewForGaInFutureVersion : MarkdownTest
{
	protected override string Markdown => """

		This is an inline {applies_to}`stack: preview 8.0, ga 8.1` element.
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesToAppliesDirective()
	{
		var directives = await Docs.Converts("index.md").Parses<AppliesToRole>();
		directives.Should().HaveCount(1);
		await Task.FromResult(directives).AppliesToDirective(new ApplicableTo { Stack = Applies("ga 8.1, preview 8.0") });
	}

	[Test, DisplayName("validate HTML: generates single combined badge")]
	public async Task ValidateHtml() =>
		await Docs.ConvertsToHtml(
			"""
			<p>This is an inline
				<span class="applies applies-inline">
					<span class="applies-popover applies-popover--inline" data-applies-popover="">
						<button type="button" class="applies-badge applies-badge--preview applies-popover__trigger" tabindex="0" data-applies-trigger="">
							<span class="applies-badge__product">Stack</span>
							<span class="applies-badge__status">
								<span class="applies-badge__lifecycle">Preview</span>
								<span class="applies-badge__version">8.0</span>
								<span class="applies-badge__more" aria-label="More lifecycles">…</span>
							</span>
						</button>
						<span class="applies-popover__panel" data-applies-panel="">
							<span class="applies-popover__description">The
								<strong>Elastic Stack</strong>
								includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</span>
							<span class="applies-popover__heading">Availability</span>
							<span class="applies-popover__availability" role="list">
								<span class="applies-popover__item applies-popover__item--preview" role="listitem">
									<span class="applies-popover__item-name">Preview in 8.0</span>
									<span class="applies-popover__item-description">This functionality is in technical preview and is ready for evaluation. Use with caution in production; it is not recommended for mission-critical workloads. Elastic will work to fix any issues, but features in technical preview are not subject to the support SLA of official GA features. Specific Support terms apply.</span>
								</span>
							</span>
							<span class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</span>
							<span class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
								<a href="https://www.elastic.co/docs/release-notes">release notes</a>
								for changes.</span>
						</span>
					</span>
				</span>
				element.</p>
			"""
		);
}
