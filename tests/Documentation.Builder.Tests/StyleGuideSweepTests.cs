// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Site.StyleGuide;

namespace Documentation.Builder.Tests;

/// <summary>Every state the style guide lists, requested over HTTP from an in-process Kestrel, with the design system on and off.</summary>
public class StyleGuideSweepTests
{
	private static StyleGuideHost? _host;

	[Before(Class)]
	public static async Task StartHost() => _host = await StyleGuideHost.StartAsync(CancellationToken.None);

	[After(Class)]
	public static async Task StopHost()
	{
		if (_host is not null)
			await _host.DisposeAsync();
	}

	public static IEnumerable<(string Id, bool NavigationPreview)> Requests() =>
		UiStateCatalog.All().SelectMany(s => new[] { true, false }.Where(s.SupportsFlag).Select(flag => (s.Id, flag)));

	private static string Url(string id, bool navigationPreview) => $"{UiStateCatalog.Route}/{id}{(navigationPreview ? "" : "?flags=off")}";

	[Test]
	[MethodDataSource(nameof(Requests))]
	public async Task State_IsServed_WithTheStylesheetOfItsFlag(string id, bool navigationPreview)
	{
		using var response = await _host!.Client.GetAsync(Url(id, navigationPreview), TestContext.Current!.Execution.CancellationToken);
		var html = await response.Content.ReadAsStringAsync(TestContext.Current.Execution.CancellationToken);

		response
			.StatusCode
			.Should()
			.Be(
				System.Net.HttpStatusCode.OK,
				$"{id} is listed with the design system {(navigationPreview ? "on" : "off")}: {html[..Math.Min(html.Length, 1500)]}"
			);
		if (navigationPreview)
			html.Should().NotContain("styles.css", "a flag-on page loads only the design-system bundle");
		else
			html.Should().Contain("styles.css").And.NotContain("ds.css");
	}

	[Test]
	public async Task State_WithoutAFlagOffForm_IsNotFoundWithTheFlagOff()
	{
		var state = UiStateCatalog.All().First(s => !s.SupportsFlagOff);

		using var response = await _host!.Client.GetAsync(Url(state.Id, false), TestContext.Current!.Execution.CancellationToken);

		response.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
	}
}
