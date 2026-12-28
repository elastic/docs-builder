// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Structural;
using Elastic.Documentation.Site.Components.Pages.ApiReference.RailFacts;

namespace Elastic.ApiExplorer.Infrastructure;

/// <summary>Builds the facts the API pages show beside or under their intro from what the page knows.</summary>
public static class ApiPageFacts
{
	public static RailFactsModel Servers(IReadOnlyList<ApiServerDisplay> servers, RailFactsPlacement placement) =>
		new() { Placement = placement, Facts = [BaseUrls(servers)] };

	/// <summary>The base URLs and the version of an API's landing page; empty when it has neither.</summary>
	public static RailFactsModel Landing(LandingViewModel page, RailFactsPlacement placement)
	{
		var facts = new List<RailFact>();
		if (page.Servers.Count > 0)
			facts.Add(BaseUrls(page.Servers));
		if (page.Version is { } version)
			facts.Add(new RailFact("Version", [new RailFactValue { Text = version }]));
		return new RailFactsModel { Placement = placement, Facts = facts };
	}

	public static RailFactsModel LearnMore(TagExternalDocsDisplay docs) =>
		new()
		{
			Facts =
			[
				new RailFact("Learn more", [new RailFactValue { Text = docs.LinkText, Href = docs.Url, External = !docs.IsElasticDocs }])
			]
		};

	private static RailFact BaseUrls(IReadOnlyList<ApiServerDisplay> servers) =>
		new(
			servers.Count > 1 ? "Base URLs" : "Base URL",
			[.. servers.Select(s => new RailFactValue { Text = s.Url, Copyable = true, Description = s.Description })]
		)
		{ Stacked = true };
}
