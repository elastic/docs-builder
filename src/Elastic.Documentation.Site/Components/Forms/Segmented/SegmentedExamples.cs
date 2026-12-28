// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Forms.Segmented;

public static class SegmentedExamples
{
	public static ComponentSection Segmenteds { get; } = new(
		"Segmented control",
		"A single choice among a few short options, such as a view mode.",
		"segmented",
		[
			ComponentExample.Of(
				"Default",
				_Segmented.Create,
				new SegmentedModel
				{
					Name = "ex-view",
					Legend = "View",
					Options = [new("list", "List", Selected: true), new("grid", "Grid"), new("table", "Table")]
				}
			),
			ComponentExample.Of(
				"With icons",
				_Segmented.Create,
				new SegmentedModel
				{
					Name = "ex-layout",
					Legend = "Layout",
					Options = [new("list", "List", Selected: true, Icon: "list"), new("grid", "Grid", Icon: "apps")]
				}
			),
			ComponentExample.Of(
				"With counts",
				_Segmented.Create,
				new SegmentedModel
				{
					Name = "ex-scope",
					Legend = "Scope",
					Options =
					[
						new("all", "All", Selected: true, Count: 42),
						new("guides", "Guides", Count: 28),
						new("api", "API", Count: 14)
					]
				}
			)
		]
	);
}
