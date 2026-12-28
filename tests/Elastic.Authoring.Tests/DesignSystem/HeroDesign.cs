// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Authoring.Tests.DesignSystem;

public class HeroWithActions : DesignSystemDirectiveTest
{
	protected override string Markdown =>
		"""
		:::{hero}
		:title: Kibana documentation hub
		:primary-action: [Get started](#get-started)
		:secondary-action: [What's new](#whats-new)
		:::
		""";

	[Test, DisplayName("renders the first action as the call to action and the rest as secondary buttons")]
	public async Task RendersHtml() =>
		await Docs.ConvertsToHtml(
			"""
		<section class="hub-hero hero-block">
			<div class="hub-hero-inner">
				<div class="hub-hero-top">
					<h1>Kibana documentation hub</h1>
				</div>
				<div class="hero-block__actions hub-hero-actions">
					<a class="btn btn--cta" href="#get-started">Get started</a>
					<a class="btn btn--secondary" href="#whats-new">What's new</a>
				</div>
			</div>
		</section>
		"""
		);

	[Test, DisplayName("has no errors")]
	public async Task HasNoErrors() => await Docs.HasNoErrors();
}
