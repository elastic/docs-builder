// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AngleSharp.Html.Parser;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;

// Alias needed: file namespace contains 'AppliesToDirective' as a segment, which shadows the type.
using AppliesToDirectiveType = Elastic.Markdown.Myst.Directives.AppliesTo.AppliesToDirective;

namespace Elastic.Authoring.Tests.Applicability;

public class StackGaFutureApplicability : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 9.0.0
		```
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesAppliesDirective()
	{
		var parsesTask = Docs.Converts("index.md").Parses<AppliesToDirectiveType>();
		(await parsesTask).Should().HaveCount(1);
		await parsesTask.AppliesToDirective(new ApplicableTo { Stack = Applies("ga 9.0.0") });
	}

	[Test, DisplayName("renders GA with version")]
	public async Task RendersGaWithVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackPreviewFutureVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: preview 9.1.0
		```
		""";

	[Test, DisplayName("renders preview future version as planned")]
	public async Task RendersPreviewFutureVersionAsPlanned() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackBetaFutureVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: beta 8.8.0
		```
		""";

	[Test, DisplayName("renders beta future version")]
	public async Task RendersBetaFutureVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackExperimentalFutureVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: experimental 9.1.0
		```
		""";

	[Test, DisplayName("parses to AppliesDirective")]
	public async Task ParsesAppliesDirective()
	{
		var parsesTask = Docs.Converts("index.md").Parses<AppliesToDirectiveType>();
		(await parsesTask).Should().HaveCount(1);
		await parsesTask.AppliesToDirective(new ApplicableTo { Stack = Applies("experimental 9.1.0") });
	}

	[Test, DisplayName("renders experimental future version as planned")]
	public async Task RendersExperimentalFutureVersionAsPlanned() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--experimental applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--experimental">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackPlannedDeprecation : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: deprecated 8.7.0
		```
		""";

	[Test, DisplayName("renders deprecation planned")]
	public async Task RendersDeprecationPlanned() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--deprecated applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Deprecation planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--deprecated">
									<summary>Planned for deprecation</summary>
									<p>This functionality is planned to be deprecated in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackRemovalPlanned : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: removed 8.6.0
		```
		""";

	[Test, DisplayName("renders planned for removal")]
	public async Task RendersPlannedForRemoval() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--removed applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Removal planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--removed">
									<summary>Planned for removal</summary>
									<p>This functionality is planned to be removed in an upcoming Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackGaNoVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga
		```
		""";

	[Test, DisplayName("renders ga without version in badge or popover")]
	public async Task RendersGaWithoutVersionInBadgeOrPopover() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class ServerlessGa : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		serverless: ga
		```
		""";

	[Test, DisplayName("renders serverless ga")]
	public async Task RendersServerlessGa() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Serverless interfaces and procedures might differ from classic Elastic Stack deployments.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class ServerlessIndividualProjects : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		serverless:
		  elasticsearch: ga 9.0.0
		  observability: beta 9.1.0
		  security: preview 9.2.0
		```
		""";

	[Test, DisplayName("renders serverless individual projects")]
	public async Task RendersServerlessIndividualProjects() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless Elasticsearch</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Serverless Elasticsearch projects update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless Observability</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Serverless Observability projects update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless Security</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Serverless Security projects update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
			</div>
			"""
		);
}

public class ServerlessVectorDatabase : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		serverless:
		  vectordb: ga
		```
		""";

	[Test, DisplayName("renders serverless vector database")]
	public async Task RendersServerlessVectorDatabase() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless Vector Database</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Serverless interfaces and procedures might differ from classic Elastic Stack deployments.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class DeploymentEce : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		deployment:
		  ece: ga 9.0.0
		```
		""";

	[Test, DisplayName("renders ECE deployment")]
	public async Task RendersEceDeployment() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECE</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Enterprise</strong>
							is a self-managed orchestration platform for deploying and managing the Elastic Stack at scale.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud Enterprise update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class DeploymentEck : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		deployment:
		  eck: beta 9.0.0
		```
		""";

	[Test, DisplayName("renders ECK deployment")]
	public async Task RendersEckDeployment() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECK</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud on Kubernetes</strong>
							extends Kubernetes orchestration capabilities to allow you to deploy and manage components of the Elastic Stack.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud on Kubernetes update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class DeploymentEss : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		deployment:
		  ess: preview 9.0.0
		```
		""";

	[Test, DisplayName("renders ECH deployment")]
	public async Task RendersEchDeployment() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECH</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Hosted</strong>
							lets you manage and configure one or more deployments of the versioned Elastic Stack, hosted on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud Hosted update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
			</div>
			"""
		);
}

public class DeploymentSelfManaged : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		deployment:
		  self: ga 9.0.0
		```
		""";

	[Test, DisplayName("renders self-managed deployment")]
	public async Task RendersSelfManagedDeployment() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Self-managed</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Self-managed</strong>
							deployments are Elastic Stack deployments managed without the assistance of an orchestrator.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Self-managed Elastic deployments update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class ApmAgentsFutureVersions : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		apm_agent_dotnet: ga 9.0.0
		apm_agent_java: beta 9.1.0
		apm_agent_python: preview 9.2.0
		```
		""";

	[Test, DisplayName("renders APM agents planned")]
	public async Task RendersApmAgentsPlanned() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">APM Agent .NET</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic APM .NET agent</strong>
							enables you to trace the execution of operations in your .NET applications, sending performance metrics and errors to the Elastic APM server.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Application Performance Monitoring Agent for .NET update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">APM Agent Java</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic APM Java agent</strong>
							enables you to trace the execution of operations in your Java applications, sending performance metrics and errors to the Elastic APM Server.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Application Performance Monitoring Agent for Java update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">APM Agent Python</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic APM Python agent</strong>
							enables you to trace the execution of operations in your Python applications, sending performance metrics and errors to the Elastic APM Server.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Application Performance Monitoring Agent for Python update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class EdotAgentsFutureVersions : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		edot_dotnet: ga 9.0.0
		edot_java: beta 9.1.0
		edot_python: preview 9.2.0
		```
		""";

	[Test, DisplayName("renders EDOT agents planned")]
	public async Task RendersEdotAgentsPlanned() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">EDOT .NET</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Distribution of OpenTelemetry (EDOT) .NET SDK</strong>
							collects performance metrics, traces, and logs in OpenTelemetry format, and sends them to Elastic Observability.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Distribution of OpenTelemetry .NET update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">EDOT Java</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Distribution of OpenTelemetry (EDOT) Java SDK</strong>
							collects performance metrics, traces, and logs in OpenTelemetry format, and sends them to Elastic Observability.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Distribution of OpenTelemetry Java update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">EDOT Python</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Distribution of OpenTelemetry (EDOT) Python SDK</strong>
							collects performance metrics, traces, and logs in OpenTelemetry format, and sends them to Elastic Observability.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Distribution of OpenTelemetry Python update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class EdotReactNativePreview : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		product:
		  edot_react_native: preview 0.1.0
		```
		""";

	[Test]
	public async Task ParsesProductPreviewVersion()
	{
		var directives = Docs.Converts("index.md").Parses<AppliesToDirectiveType>();
		(await directives).Should().HaveCount(1);
		await directives.AppliesToDirective(new ApplicableTo
		{
			ProductApplicability = new ProductApplicability { EdotReactNative = Applies("preview 0.1.0") }
		});
	}

	[Test]
	public async Task RendersReleasedPreviewBadge()
	{
		var document = new HtmlParser().ParseDocument(await Docs.IndexHtmlAsync());
		var badge = document.QuerySelector(".applies-badge");
		badge.Should().NotBeNull();
		badge.QuerySelector(".applies-badge__product")!.TextContent.Should().Be("EDOT React Native");
		badge.QuerySelector(".applies-badge__lifecycle")!.TextContent.Should().Be("Preview");
		badge.QuerySelector(".applies-badge__version")!.TextContent.Should().Be("0.1+");
		badge.QuerySelector(".applies-badge__status")!.TextContent.Should().NotContain("Planned");
		document.QuerySelector(".applies-popover__description")!
			.TextContent
			.Should()
			.Contain("Elastic Distribution of OpenTelemetry (EDOT) React Native SDK");
	}
}

public class MixedUnreleasedLifecyclesFallsBackToPlanned : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 8.8.0, preview 8.1.0
		```
		""";

	[Test, DisplayName("renders Planned when GA and Preview are both unreleased")]
	public async Task RendersPlannedWhenGaAndPreviewAreBothUnreleased() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned
							<span class="applies-badge__more" aria-label="More lifecycles">…</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class DeprecationPlanned : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: deprecated 9.1.0
		```
		""";

	[Test, DisplayName("renders deprecation planned for future version")]
	public async Task RendersDeprecationPlannedForFutureVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--deprecated applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Deprecation planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--deprecated">
									<summary>Planned for deprecation</summary>
									<p>This functionality is planned to be deprecated in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class RemovalPlanned : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: removed 9.1.0
		```
		""";

	[Test, DisplayName("renders removal planned for future version")]
	public async Task RendersRemovalPlannedForFutureVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--removed applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Removal planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--removed">
									<summary>Planned for removal</summary>
									<p>This functionality is planned to be removed in an upcoming Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class UnavailableLifecycle : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: unavailable
		```
		""";

	[Test, DisplayName("renders unavailable")]
	public async Task RendersUnavailable() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--unavailable applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Unavailable</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--unavailable">
									<summary>Unavailable</summary>
									<p>This functionality is not available in Elastic Stack.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class ProductAllVersions : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		product: ga
		```
		""";

	[Test, DisplayName("renders product all versions")]
	public async Task RendersProductAllVersions() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product"></span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
			</div>
			"""
		);
}

public class ProductPreview : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		product: preview 1.3.0
		```
		""";

	[Test, DisplayName("renders product preview")]
	public async Task RendersProductPreview() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product"></span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Preview</span>
							<span class="applies-badge__version">1.3+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Preview since 1.3</summary>
									<p>This functionality is in technical preview and is ready for evaluation. Use with caution in production; it is not recommended for mission-critical workloads. Elastic will work to fix any issues, but features in technical preview are not subject to the support SLA of official GA features. Specific Support terms apply.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
			</div>
			"""
		);
}

public class ComplexMixedScenario : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		stack: ga 8.8.0
		serverless:
		  elasticsearch: beta 9.0.0
		  observability: preview 9.1.0
		deployment:
		  ece: ga 8.8.0
		  eck: beta 9.0.0
		apm_agent_dotnet: ga 9.0.0
		apm_agent_java: beta 9.1.0
		```
		""";

	[Test, DisplayName("renders complex mixed scenario")]
	public async Task RendersComplexMixedScenario() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless Elasticsearch</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Serverless Elasticsearch projects update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless Observability</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Serverless Observability projects update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECK</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud on Kubernetes</strong>
							extends Kubernetes orchestration capabilities to allow you to deploy and manage components of the Elastic Stack.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud on Kubernetes update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECE</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Enterprise</strong>
							is a self-managed orchestration platform for deploying and managing the Elastic Stack at scale.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud Enterprise update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">APM Agent .NET</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic APM .NET agent</strong>
							enables you to trace the execution of operations in your .NET applications, sending performance metrics and errors to the Elastic APM server.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Application Performance Monitoring Agent for .NET update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">APM Agent Java</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic APM Java agent</strong>
							enables you to trace the execution of operations in your Java applications, sending performance metrics and errors to the Elastic APM Server.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Application Performance Monitoring Agent for Java update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackAndEceFutureVersions : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		stack: beta 9.1.0
		deployment:
		  ece: ga 9.1.0
		```
		""";

	[Test, DisplayName("renders stack and ece planned")]
	public async Task RendersStackAndEcePlanned() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECE</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Enterprise</strong>
							is a self-managed orchestration platform for deploying and managing the Elastic Stack at scale.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud Enterprise update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackEmptyDefaultsToGa : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack:
		```
		""";

	[Test, DisplayName("no version defaults to ga")]
	public async Task NoVersionDefaultsToGa() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class AllProductsFutureVersionCoverage : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		stack: ga 9.0.0
		serverless: ga
		deployment:
		  ece: ga 9.0.0
		  eck: ga 9.0.0
		  ess: ga 9.0.0
		  self: ga 9.0.0
		product: ga 9.0.0
		```
		""";

	[Test, DisplayName("renders VersioningSystemId coverage")]
	public async Task RendersVersioningSystemIdCoverage() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Serverless</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Serverless</strong>
							projects are autoscaled environments, fully managed by Elastic and available on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Serverless interfaces and procedures might differ from classic Elastic Stack deployments.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Stack update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECH</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Hosted</strong>
							lets you manage and configure one or more deployments of the versioned Elastic Stack, hosted on Elastic Cloud.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud Hosted update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECK</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud on Kubernetes</strong>
							extends Kubernetes orchestration capabilities to allow you to deploy and manage components of the Elastic Stack.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud on Kubernetes update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECE</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Enterprise</strong>
							is a self-managed orchestration platform for deploying and managing the Elastic Stack at scale.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud Enterprise update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Self-managed</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Self-managed</strong>
							deployments are Elastic Stack deployments managed without the assistance of an orchestrator.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Self-managed Elastic deployments update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product"></span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future  update. Subject to changes.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
			</div>
			"""
		);
}

public class GaWithBetaUsesVersionInference : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 8.0.0, beta 8.1.0
		```
		""";

	[Test, DisplayName("renders multiple lifecycles with ellipsis and shows GA lifecycle")]
	public async Task RendersMultipleLifecyclesWithEllipsisAndShowsGaLifecycle() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">GA</span>
							<span class="applies-badge__version">8.0</span>
							<span class="applies-badge__more" aria-label="More lifecycles">…</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available in 8.0</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackGaReleasedVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 7.0.0
		```
		""";

	[Test, DisplayName("renders ga since released version")]
	public async Task RendersGaSinceReleasedVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__version">7.0+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available since 7.0</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackPreviewReleasedVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: preview 7.0.0
		```
		""";

	[Test, DisplayName("renders preview since released version")]
	public async Task RendersPreviewSinceReleasedVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Preview</span>
							<span class="applies-badge__version">7.0+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Preview since 7.0</summary>
									<p>This functionality is in technical preview and is ready for evaluation. Use with caution in production; it is not recommended for mission-critical workloads. Elastic will work to fix any issues, but features in technical preview are not subject to the support SLA of official GA features. Specific Support terms apply.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackBetaReleasedVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: beta 7.0.0
		```
		""";

	[Test, DisplayName("renders beta since released version")]
	public async Task RendersBetaSinceReleasedVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Beta</span>
							<span class="applies-badge__version">7.0+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Beta since 7.0</summary>
									<p>This functionality is in beta and is not ready for production usage. For beta features, the design and code is less mature than official GA features and is being provided as-is with no warranties. Beta features are not subject to the support SLA of official GA features. Specific Support terms apply.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackDeprecatedReleasedVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: deprecated 7.0.0
		```
		""";

	[Test, DisplayName("renders deprecated since released version")]
	public async Task RendersDeprecatedSinceReleasedVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--deprecated applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Deprecated</span>
							<span class="applies-badge__version">7.0+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--deprecated">
									<summary>Deprecated since 7.0</summary>
									<p>This functionality is deprecated. You can still use it, but it'll be removed in a future Elastic Stack update.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackRemovedReleasedVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: removed 7.0.0
		```
		""";

	[Test, DisplayName("renders removed in released version")]
	public async Task RendersRemovedInReleasedVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--removed applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Removed</span>
							<span class="applies-badge__version">7.0</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--removed">
									<summary>Removed in 7.0</summary>
									<p>This functionality was removed. You can no longer use it if you're running on this version or a later one.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackGaExactVersionReleased : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga =7.5
		```
		""";

	[Test, DisplayName("renders ga in exact released version")]
	public async Task RendersGaInExactReleasedVersion() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__version">7.5</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available in 7.5</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackGaRangeBothReleased : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 7.0-8.0
		```
		""";

	[Test, DisplayName("renders ga from-to when both ends released")]
	public async Task RendersGaFromToWhenBothEndsReleased() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__version">7.0-8.0</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available from 7.0 to 8.0</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackGaRangeMaxUnreleased : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 7.0-9.0
		```
		""";

	[Test, DisplayName("renders ga since min when max unreleased")]
	public async Task RendersGaSinceMinWhenMaxUnreleased() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__version">7.0+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available since 7.0</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class PreviewAndGaBothReleased : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: preview 7.0, ga 7.5
		```
		""";

	[Test, DisplayName("renders ga badge with both lifecycles in popover")]
	public async Task RendersGaBadgeWithBothLifecyclesInPopover() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">GA</span>
							<span class="applies-badge__version">7.5+</span>
							<span class="applies-badge__more" aria-label="More lifecycles">…</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available since 7.5</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Preview from 7.0 to 7.4</summary>
									<p>This functionality is in technical preview and is ready for evaluation. Use with caution in production; it is not recommended for mission-critical workloads. Elastic will work to fix any issues, but features in technical preview are not subject to the support SLA of official GA features. Specific Support terms apply.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class ExplicitPatchVersionWithExclamationMark : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: preview 7.5.4!
		```
		""";

	[Test, DisplayName("renders patch version when explicitly requested with exclamation mark")]
	public async Task RendersPatchVersionWhenExplicitlyRequestedWithExclamationMark() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Preview</span>
							<span class="applies-badge__version">7.5.4+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Preview since 7.5.4</summary>
									<p>This functionality is in technical preview and is ready for evaluation. Use with caution in production; it is not recommended for mission-critical workloads. Elastic will work to fix any issues, but features in technical preview are not subject to the support SLA of official GA features. Specific Support terms apply.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class PatchVersionHiddenWithoutExclamationMark : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: preview 7.5.4
		```
		""";

	[Test, DisplayName("hides patch version when no exclamation mark used")]
	public async Task HidesPatchVersionWhenNoExclamationMarkUsed() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--preview applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Preview</span>
							<span class="applies-badge__version">7.5+</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--preview">
									<summary>Preview since 7.5</summary>
									<p>This functionality is in technical preview and is ready for evaluation. Use with caution in production; it is not recommended for mission-critical workloads. Elastic will work to fix any issues, but features in technical preview are not subject to the support SLA of official GA features. Specific Support terms apply.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class RangeWithExplicitPatchOnBothEnds : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: beta 7.0.3!-7.5.2!
		```
		""";

	[Test, DisplayName("renders range with patch versions when both have exclamation marks")]
	public async Task RendersRangeWithPatchVersionsWhenBothHaveExclamationMarks() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--beta applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__lifecycle">Beta</span>
							<span class="applies-badge__version">7.0.3-7.5.2</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--beta">
									<summary>Beta from 7.0.3 to 7.5.2</summary>
									<p>This functionality is in beta and is not ready for production usage. For beta features, the design and code is less mature than official GA features and is being provided as-is with no warranties. Beta features are not subject to the support SLA of official GA features. Specific Support terms apply.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class RangeWithExplicitPatchOnlyOnMinimumVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 7.0.5!-7.5
		```
		""";

	[Test, DisplayName("renders range with patch on mininum version only when explicit operator is used")]
	public async Task RendersRangeWithPatchOnMinimumVersionOnlyWhenExplicitOperatorIsUsed() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__version">7.0.5-7.5</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available from 7.0.5 to 7.5</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class RangeWithExplicitPatchOnlyOnMaximumVersion : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 7.0-7.5.3!
		```
		""";

	[Test, DisplayName("renders range with patch on maxinum version only when explicit operator is used")]
	public async Task RendersRangeWithPatchOnMaximumVersionOnlyWhenExplicitOperatorIsUsed() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__version">7.0-7.5.3</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available from 7.0 to 7.5.3</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class ExactVersionWithExplicitPatch : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga =7.5.3!
		```
		""";

	[Test, DisplayName("renders exact version with patch when explicit operator is used")]
	public async Task RendersExactVersionWithPatchWhenExplicitOperatorIsUsed() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Stack</span>
						<span class="applies-badge__status">
							<span class="applies-badge__version">7.5.3</span>
						</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">The
							<strong>Elastic Stack</strong>
							includes Elastic's core products such as Elasticsearch, Kibana, Logstash, and Beats.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available in 7.5.3</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__info">Unless stated otherwise on the page, this functionality is available when your Elastic Stack is deployed on Elastic Cloud Hosted, Elastic Cloud Enterprise, Elastic Cloud on Kubernetes, and self-managed environments.</p>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}

public class StackGaThenDeprecatedKeepsAdditionalInfo : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: ga 8.0.0, deprecated 9.0.0
		```
		""";

	[Test, DisplayName("keeps the additional info when only some lifecycles are negative")]
	public async Task KeepsAdditionalInfoWhenOnlySomeLifecyclesAreNegative()
	{
		var html = await Docs.IndexHtmlAsync();

		html.Should().Contain("Unless stated otherwise on the page, this functionality is available when your Elastic Stack");
		html.Should().NotContain("\"additionalInfo\":null");
	}
}

public class StackRemovedThenDeprecatedDropsAdditionalInfo : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		stack: deprecated 8.0.0, removed 9.0.0
		```
		""";

	[Test, DisplayName("drops the additional info when every lifecycle is negative")]
	public async Task DropsAdditionalInfoWhenEveryLifecycleIsNegative()
	{
		var html = await Docs.IndexHtmlAsync();

		html.Should().NotContain("applies-popover__info");
		html.Should().NotContain("Unless stated otherwise on the page, this functionality is available when your Elastic Stack");
	}
}

public class CloudGaApplicability : MarkdownTest
{
	protected override string Markdown => """
		```{applies_to}
		cloud: ga
		```
		""";

	[Test, DisplayName("renders cloud badge")]
	public async Task RendersCloudBadge() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Cloud</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud</strong>
							is a managed service that lets you centrally administer Elastic Cloud Hosted deployments, Elastic Cloud Serverless projects, and cloud connected services.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
			</div>
			"""
		);
}

public class CloudAndEceApplicability : MarkdownTest
{
	protected override string Markdown =>
		"""
		```{applies_to}
		deployment:
		  ece: ga 9.0.0
		cloud: ga
		```
		""";

	[Test, DisplayName("renders cloud badge before ece badge")]
	public async Task RendersCloudBeforeEce() =>
		await Docs.ConvertsToHtml(
			"""
			<div class="applies applies-block">
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">Cloud</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud</strong>
							is a managed service that lets you centrally administer Elastic Cloud Hosted deployments, Elastic Cloud Serverless projects, and cloud connected services.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Generally available</summary>
									<p>This functionality is generally available and ready for production usage.</p>
								</details>
							</li>
						</ul>
					</div>
				</div>
				<span class="sr-only">,
				</span>
				<div class="applies-popover" data-applies-popover="">
					<button type="button" class="applies-badge applies-badge--ga applies-badge--block applies-popover__trigger" tabindex="0" data-applies-trigger="">
						<span class="applies-badge__product">ECE</span>
						<span class="applies-badge__status">
							Planned</span>
					</button>
					<div class="applies-popover__panel" data-applies-panel="">
						<p class="applies-popover__description">
							<strong>Elastic Cloud Enterprise</strong>
							is a self-managed orchestration platform for deploying and managing the Elastic Stack at scale.</p>
						<p class="applies-popover__heading">Availability</p>
						<ul class="applies-popover__availability">
							<li>
								<details class="applies-popover__item applies-popover__item--ga">
									<summary>Planned</summary>
									<p>We plan to add this functionality in a future Elastic Cloud Enterprise update. Subject to changes.</p>
								</details>
							</li>
						</ul>
						<p class="applies-popover__note">This documentation corresponds to the latest patch available for each minor version. If you're not using the latest patch, check the
							<a href="https://www.elastic.co/docs/release-notes">release notes</a>
							for changes.</p>
					</div>
				</div>
			</div>
			"""
		);
}
