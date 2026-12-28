// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Journeys.Tests.Targets;
using Nullean.Cdp;
using Nullean.Snapshots;

namespace Elastic.Documentation.Journeys.Tests.Areas;

/// <summary>
/// Moving through a section with the navigation preview on must not rebuild the page chrome: the elastic.co header and the
/// sidebar keep their element, so their state (open menus, scroll, folders) survives. A journey cannot set a property on an
/// element, so a marker is put on each node here and read back after the click. A full page load, or a boosted swap that
/// replaces the sidebar, loses it. The large preview world publishes its big sidebars as a file that the page fills in; those
/// links only work as swaps when htmx is told about them. Run with <c>JOURNEY_TARGET=fake-assembler-preview</c>.
/// </summary>
[ClassDataSource<JourneyTarget>(Shared = SharedType.PerTestSession)]
[NotInParallel]
public class NavSwapTests(JourneyTarget target)
{
	private const string Start = "docs/explore-analyze/customize-11/monitor-21/customize-31/restore-41/enable-51/inspect-61/page-01";
	private const string Next = "/docs/explore-analyze/customize-11/monitor-21/customize-31/restore-41/enable-51/inspect-61/page-03";

	private const string Mark =
		"""
		(() => {
			for (const selector of ['#elastic-nav', '#pages-nav', '#pages-nav .nav-side'])
				document.querySelector(selector).dataset.nodeMarker = 'kept';
			return true;
		})()
		""";

	private const string Marked =
		"""
		(() => ['#elastic-nav', '#pages-nav', '#pages-nav .nav-side']
			.map(selector => `${selector} ${document.querySelector(selector)?.dataset.nodeMarker ?? 'replaced'}`)
			.join(', '))()
		""";

	[Test]
	public async Task ClickingARailLink_OfALargeLazilyFilledSidebar_KeepsTheChromeAndTheRail()
	{
		var report = string.Empty;
		await WithPageAsync(async page =>
		{
			// The tree is published once as a file and filled in by script, after the page loaded.
			await page.WaitForFunctionAsync(
				"!document.querySelector('.nav-tree[data-nav-src]') && !!document.querySelector('.nav-tree a')"
			).ConfigureAwait(false);
			_ = await page.EvaluateAsync(Mark).ConfigureAwait(false);

			await page.Css($"#pages-nav a.nav-tree__link[href='{Next}']").ClickAsync().ConfigureAwait(false);
			await page.WaitForUrlAsync($"**{Next}").ConfigureAwait(false);
			await page.WaitForFunctionAsync(
				$"document.querySelector('#pages-nav a[aria-current=page]')?.getAttribute('href') === '{Next}'"
			).ConfigureAwait(false);
			report = (await page.EvaluateAsync(Marked).ConfigureAwait(false)).GetString() ?? string.Empty;
		}).ConfigureAwait(false);

		_ = report.Should().Be("#elastic-nav kept, #pages-nav kept, #pages-nav .nav-side kept");
	}

	[Test]
	public async Task ClickingADocsBarTab_KeepsTheGlobalNavAndTheBar()
	{
		var report = string.Empty;
		await WithPageAsync(async page =>
		{
			await page.WaitForFunctionAsync("!document.querySelector('.nav-tree[data-nav-src]')").ConfigureAwait(false);
			_ = await page.EvaluateAsync(
				"""
				(() => {
					document.querySelector('#elastic-nav').dataset.nodeMarker = 'kept';
					document.querySelector('#docs-bar').dataset.nodeMarker = 'kept';
					return true;
				})()
				"""
			).ConfigureAwait(false);

			const string tab = "#docs-bar .docs-bar__link[href^='/docs/']:not([target]):not([aria-current])";
			var href = await page.Css(tab).Nth(0).AttributeAsync("href").ConfigureAwait(false);
			await page.Css(tab).Nth(0).ClickAsync().ConfigureAwait(false);
			await page.WaitForUrlAsync($"**{href}").ConfigureAwait(false);
			await page.WaitForFunctionAsync(
				$"document.querySelector('#docs-bar .docs-bar__link[aria-current=page]')?.getAttribute('href') === '{href}'"
			).ConfigureAwait(false);
			report = (await page.EvaluateAsync(
				"(() => ['#elastic-nav', '#docs-bar'].map(s => `${s} ${document.querySelector(s)?.dataset.nodeMarker ?? 'replaced'}`).join(', '))()"
			).ConfigureAwait(false)).GetString()
				?? string.Empty;
		}).ConfigureAwait(false);

		_ = report.Should().Be("#elastic-nav kept, #docs-bar kept");
	}

	private async Task WithPageAsync(Func<Page, Task> body)
	{
		if (target.Name != "fake-assembler-preview")
			Skip.Test(
				$"These tests target the large preview world (JOURNEY_TARGET=fake-assembler-preview); the target is '{target.Name}'."
			);

		await using var browser = await Browser.LaunchAsync(new BrowserLaunchOptions()).ConfigureAwait(false);
		await using var context = await browser.NewContextAsync().ConfigureAwait(false);
		var page = await context.NewPageAsync().ConfigureAwait(false);
		await page.SetViewportAsync(1280, 800, 1).ConfigureAwait(false);
		await page.GotoAsync(new Uri(target.BaseUrl, Start).ToString()).ConfigureAwait(false);
		await page.WaitForLoadStateAsync("networkidle").ConfigureAwait(false);
		await body(page).ConfigureAwait(false);
	}
}
