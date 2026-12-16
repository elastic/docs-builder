// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.Documentation.Journeys.Tests.Targets;
using Nullean.Cdp;
using Nullean.Snapshots;

namespace Elastic.Documentation.Journeys.Tests.Areas;

/// <summary>
/// Every whole-page state of the style guide, as <c>/style-guide/states</c> links it, opens in a real browser with the design
/// system on and off, and fits the window at a phone and a laptop width. The addresses come from that page, so a new preview
/// is swept without being named here.
/// </summary>
[ClassDataSource<JourneyTarget>(Shared = SharedType.PerTestSession)]
[NotInParallel]
public partial class StyleGuideStatesTests(JourneyTarget target)
{
	[Test]
	public async Task WholePageStates_FitTheWindow_WithTheDesignSystemOnAndOff()
	{
		if (target.Name != "isolated")
			Skip.Test($"The style guide is a dev-server route of the isolated site, not '{target.Name}'.");

		using var http = new HttpClient();
		var index = await http.GetStringAsync(new Uri(target.BaseUrl, "style-guide/states")).ConfigureAwait(false);
		var addresses = StateLink()
			.Matches(index)
			.Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value))
			.Where(
				a => a.StartsWith("/style-guide/state/preview/", StringComparison.Ordinal) || a.StartsWith(
					"/style-guide/state/layout/",
					StringComparison.Ordinal
				)
			)
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)
			.ToList();
		addresses.Should().NotBeEmpty("the states page links every preview and layout");

		var overflowing = new List<string>();
		await using var browser = await Browser.LaunchAsync(new BrowserLaunchOptions()).ConfigureAwait(false);
		await using var context = await browser.NewContextAsync().ConfigureAwait(false);
		var page = await context.NewPageAsync().ConfigureAwait(false);

		foreach (var address in addresses)
		{
			await page.GotoAsync(new Uri(target.BaseUrl, address).ToString()).ConfigureAwait(false);
			await page.WaitForLoadStateAsync("networkidle").ConfigureAwait(false);
			foreach (var width in new[] { 375, 1280 })
			{
				await page.SetViewportAsync(width, 900, 1).ConfigureAwait(false);
				// Layout settles after the resize: the page script and the rail move things for a moment.
				await Task.Delay(500).ConfigureAwait(false);
				var fits = await page.EvaluateAsync("document.documentElement.scrollWidth <= window.innerWidth + 1").ConfigureAwait(false);
				if (!fits.GetBoolean())
					overflowing.Add(string.Create(CultureInfo.InvariantCulture, $"{address} at {width}px"));
			}
		}

		_ = string
			.Join('\n', overflowing)
			.Should()
			.MatchInlineSnapshot(
				"""
				/style-guide/state/preview/api-group at 375px
				/style-guide/state/preview/api-markdown at 375px
				/style-guide/state/preview/api-operation at 375px
				/style-guide/state/preview/api-operation-auth at 375px
				/style-guide/state/preview/api-operation-deprecated at 375px
				/style-guide/state/preview/api-operation-next at 375px
				/style-guide/state/preview/api-operation-older-major at 375px
				/style-guide/state/preview/api-operation-plain at 375px
				/style-guide/state/preview/api-operation-union at 375px
				/style-guide/state/preview/api-product at 375px
				/style-guide/state/preview/api-schema at 375px
				/style-guide/state/preview/api-structural-auth at 375px
				/style-guide/state/preview/api-structural-servers at 375px
				/style-guide/state/preview/isolated-article?flags=off at 375px
				/style-guide/state/preview/isolated-branded?flags=off at 375px
				/style-guide/state/preview/isolated-directives?flags=off at 375px
				/style-guide/state/preview/isolated-nested?flags=off at 375px
				"""
			);
	}

	[GeneratedRegex(@"href=""(/style-guide/state/[^""]+)""", RegexOptions.None, Elastic
		.Documentation
		.RegexTimeouts
		.MatchTimeoutMilliseconds)]
	private static partial Regex StateLink();
}
