// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components;
using Elastic.Documentation.Site.Components.Primitives.AppliesPopover;
using Microsoft.AspNetCore.Html;

namespace Elastic.Markdown.Components.AppliesSwitch;

public static class AppliesSwitchExamples
{
	private static AppliesSwitchItemModel Item(string product, string spec, string body) =>
		new(new HtmlString($"<p>{body}</p>"), AppliesPopoverCases.Model(product, spec));

	public static ComponentSection Switches { get; } = new(
		"Applies switch",
		"Content that differs by what applies, as tabs titled with applies-to badges. A tab whose definition has no badge shows it as text.",
		"applies-switch",
		[
			ComponentExample.Of(
				"By deployment",
				_AppliesSwitch.Create,
				new AppliesSwitchModel
				{
					SetIndex = 900,
					Items =
					[
						Item("Serverless", "ga", "Serverless projects scale on their own."),
						Item("ECH", "preview", "Elastic Cloud Hosted shows the setting under Edit deployment."),
						Item("Self-managed", "ga 9.1", "Set it in <code>elasticsearch.yml</code>.")
					]
				}
			),
			ComponentExample.Of(
				"By version",
				_AppliesSwitch.Create,
				new AppliesSwitchModel
				{
					SetIndex = 901,
					Items =
					[
						Item("Stack", "ga 9.1", "From 9.1 the setting is generally available."),
						Item("Stack", "beta 9.0-9.1", "In 9.0 and 9.1 it is in beta."),
						new(new HtmlString("<p>Before 9.0 the setting does not exist.</p>"), Fallback: "Stack 8.x")
					]
				}
			)
		]
	);
}
