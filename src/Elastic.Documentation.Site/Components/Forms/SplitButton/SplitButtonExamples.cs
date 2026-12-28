// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Navigation.LinkMenu;

namespace Elastic.Documentation.Site.Components.Forms.SplitButton;

public static class SplitButtonExamples
{
	public static ComponentSection SplitButtons { get; } = new(
		"Split button",
		"A primary action with related actions in a menu beside it.",
		"split-button",
		[
			ComponentExample.Of(
				"Default",
				_SplitButton.Create,
				new SplitButtonModel
				{
					Label = "Deploy",
					Href = "#deploy",
					MenuLabel = "More deploy options",
					Items = [new("Deploy to staging", "#staging"), new("Schedule deploy", "#schedule")]
				}
			),
			ComponentExample.Of(
				"Secondary",
				_SplitButton.Create,
				new SplitButtonModel
				{
					Id = "split-button-menu-secondary",
					Variant = SplitButtonVariant.Secondary,
					Label = "Copy page",
					Href = "#copy",
					MenuLabel = "More page actions",
					Items = [new("View as Markdown", "#markdown"), new("Open in ChatGPT", "#chatgpt")]
				}
			),
			ComponentExample.Of(
				"Tertiary",
				_SplitButton.Create,
				new SplitButtonModel
				{
					Id = "split-button-menu-tertiary",
					Variant = SplitButtonVariant.Tertiary,
					Label = "Download source",
					Href = "#download",
					MenuLabel = "More download options",
					Items = [new("Download as ZIP", "#zip"), new("View on GitHub", "#github")]
				}
			)
		]
	);
}
