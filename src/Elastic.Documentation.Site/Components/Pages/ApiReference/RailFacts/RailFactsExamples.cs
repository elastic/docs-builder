// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.RailFacts;

public static class RailFactsExamples
{
	private static RailFact BaseUrls { get; } = new(
		"Base URLs",
		[
			new RailFactValue { Text = "https://lorem.example.org", Copyable = true, Description = "Production" },
			new RailFactValue { Text = "https://staging.lorem.example.org", Copyable = true }
		]
	)
	{ Stacked = true };

	public static ComponentSection Facts { get; } = new(
		"API facts",
		"Quiet facts about an API page: base URLs in copy fields, a version, a link to the reference. They sit in the right rail on wide pages and under the intro on narrow ones.",
		"api-rail-facts",
		[
			ComponentExample.Of(
				"Base URLs and version",
				_RailFacts.Create,
				new RailFactsModel { Facts = [BaseUrls, new RailFact("Version", [new RailFactValue { Text = "9.0" }])] }
			),
			ComponentExample.Of(
				"Under the intro",
				_RailFacts.Create,
				new RailFactsModel { Placement = RailFactsPlacement.Inline, Facts = [BaseUrls] }
			),
			ComponentExample.Of(
				"Link to the reference",
				_RailFacts.Create,
				new RailFactsModel
				{
					Facts =
					[
						new RailFact(
							"Learn more",
							[new RailFactValue { Text = "Lorem concepts", Href = "https://example.org/concepts", External = true }]
						)
					]
				}
			)
		]
	);
}
