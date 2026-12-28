// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components;

namespace Elastic.Documentation.Site.Components.Primitives.AppliesPopover;

/// <summary>
/// The states of the applies-to badge, as <c>syntax/applies</c> describes them. The models come from <see cref="AppliesPopoverCases"/>,
/// which a test checks against the real build, so each badge is what a page with that <c>applies_to</c> value shows.
/// </summary>
public static class AppliesPopoverExamples
{
	private static AppliesPopoverModel Inline(string product, string spec) => AppliesPopoverCases.Model(product, spec);

	private static AppliesPopoverModel Page(string product, string spec) => AppliesPopoverCases.Model(product, spec, block: true);

	/// <summary>Every <c>applies_to</c> version form of one lifecycle, as inline badges in a row.</summary>
	private static AppliesPopoverRowModel VersionForms(string lifecycle) =>
		new()
		{
			Groups =
			[
				new(
					lifecycle,
					[
						Inline("Stack", lifecycle + " 9.1"),
						Inline("Stack", lifecycle + " 9.0-9.1"),
						Inline("Stack", lifecycle + " 9.1-9.3"),
						Inline("Stack", lifecycle + " =9.1")
					]
				)
			]
		};

	private static AppliesPopoverRowModel NoVersion() =>
		new() { Groups = [new("Lifecycles", [.. AppliesPopoverCases.LifecycleWords.Select(l => Inline("Stack", l))])] };

	private static AppliesPopoverRowModel Row(string name, params string[][] badges) =>
		new() { Groups = [new(name, [.. badges.Select(b => Inline(b[0], b[1]))])] };

	private static ComponentExample Forms(string title, string lifecycle) =>
		ComponentExample.Of(title, _AppliesPopoverRow.Create, VersionForms(lifecycle));

	public static ComponentSection Popovers { get; } = new(
		"Applies to",
		"Where a feature applies and at what stage. The badge is the product with a lifecycle dot, the lifecycle word in its colour and the version in bold. Hover or focus it to open the panel, press Enter or click to keep it open and Escape to close it; on touch, tap. A badge with no details is a static pill.",
		"applies-popover",
		[
			ComponentExample.Of("With details", _AppliesPopover.Create, Inline("APM Agent Java", "ga 1.2, beta 1.0-1.1")),
			ComponentExample.Of("Page level", _AppliesPopover.Create, Page("Stack", "ga 9.1")),
			ComponentExample.Of("Static", _AppliesPopover.Create, Inline("Serverless", "preview") with { Popover = null }),
			ComponentExample.Of("Deprecated, no additional info", _AppliesPopover.Create, Inline("Stack", "deprecated 9.1")),
			ComponentExample.Of("Unavailable", _AppliesPopover.Create, Inline("ECK", "unavailable")),
			ComponentExample.Of("Serverless", _AppliesPopover.Create, Inline("Serverless", "ga")),
			ComponentExample.Of("Elastic Cloud Hosted", _AppliesPopover.Create, Inline("ECH", "preview")),
			ComponentExample.Of("Elastic Cloud Enterprise", _AppliesPopover.Create, Inline("ECE", "ga 4.0"))
		]
	);

	public static ComponentSection Lifecycles { get; } = new(
		"Applies to: lifecycles and versions",
		"Every lifecycle with no version, then each one as `x+`, a range whose end is released, a range whose end is not released yet (it reads as `x+`), and an exact version. Removed shows no plus, and an unavailable product is struck through.",
		"applies-lifecycles",
		[
			ComponentExample.Of("No version", _AppliesPopoverRow.Create, NoVersion()),
			Forms("GA", "ga"),
			Forms("Preview", "preview"),
			Forms("Beta", "beta"),
			Forms("Experimental", "experimental"),
			Forms("Planned", "planned"),
			Forms("Development", "development"),
			Forms("Deprecated", "deprecated"),
			Forms("Removed", "removed"),
			Forms("Discontinued", "discontinued"),
			Forms("Unavailable", "unavailable")
		]
	);

	public static ComponentSection Several { get; } = new(
		"Applies to: planned and several lifecycles",
		"A version that is not released yet reads as planned. With several lifecycles the badge shows the highest released one and an ellipsis, and falls back to the lifecycle before it when the newest is not released.",
		"applies-several",
		[
			ComponentExample.Of(
				"Planned",
				_AppliesPopoverRow.Create,
				Row("Planned", ["Stack", "ga 9.4"], ["Stack", "preview 9.4"], ["Stack", "deprecated 9.4"], ["Stack", "removed 9.4"])
			),
			ComponentExample.Of(
				"Several lifecycles",
				_AppliesPopoverRow.Create,
				Row(
					"Several",
					["Stack", "ga 9.2, beta 9.0-9.1"],
					["Stack", "deprecated 9.1, ga 8.0-9.0"],
					["Stack", "removed 9.1, deprecated 8.4-9.0"]
				)
			),
			ComponentExample.Of(
				"Newest not released",
				_AppliesPopoverRow.Create,
				Row("Fallback", ["Stack", "ga 9.4, beta 9.1"], ["Stack", "removed 9.4, deprecated 9.1-9.3"], ["Stack", "ga 9.4, beta 9.3"])
			)
		]
	);

	public static ComponentSection InPage { get; } = new(
		"Applies to: in the page",
		"Under a title the badges sit in a row grouped by dimension, and wrap when the row is full. Inline, they sit in a sentence at the size of the text.",
		"applies-page",
		[
			ComponentExample.Of(
				"Page-level row",
				_AppliesPopoverRow.Create,
				new AppliesPopoverRowModel
				{
					Groups =
					[
						new("Stack", [Page("Stack", "ga 9.1")]),
						new("Serverless", [Page("Serverless", "ga")]),
						new(
							"Deployment",
							[Page("ECH", "preview"), Page("ECE", "ga 4.0"), Page("ECK", "unavailable"), Page("Self-managed", "ga 9.1")]
						)
					]
				}
			),
			ComponentExample.Of(
				"Wrapping row",
				_AppliesPopoverRow.Create,
				new AppliesPopoverRowModel
				{
					Groups =
					[
						new("Stack", [Page("Stack", "ga 9.2, beta 9.0-9.1"), Page("Stack", "deprecated 9.1, ga 8.0-9.0")]),
						new(
							"Deployment",
							[Page("ECH", "preview"), Page("ECE", "ga 4.0"), Page("ECK", "unavailable"), Page("Self-managed", "ga 9.1")]
						),
						new("Products", [Page("APM Agent Java", "ga 1.2, beta 1.0-1.1")])
					]
				}
			),
			ComponentExample.Of(
				"Inline in prose",
				_AppliesPopoverProse.Create,
				new AppliesPopoverProseModel
				{
					Segments =
					[
						new("Set the policy name ", Inline("Stack", "ga 9.1")),
						new(" and the rollover action ", Inline("Stack", "beta 9.0-9.1")),
						new(" runs once the index is large enough. Frozen tiers ", Inline("Serverless", "ga")),
						new(" are billed separately.")
					]
				}
			)
		]
	);
}
