// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Primitives.CopyButton;

public static class CopyButtonExamples
{
	public static ComponentSection Buttons { get; } = new(
		"Copy button",
		"An icon button that copies a value. The accessible name says what is copied.",
		"copybtn",
		[
			ComponentExample.Of(
				"Copy a URL",
				_CopyButton.Create,
				new CopyButtonModel { Text = "https://example.org/api", Label = "Copy URL" }
			),
			ComponentExample.Of(
				"Copied",
				_CopyButton.Create,
				new CopyButtonModel { Text = "https://example.org/api", Label = "Copy URL", Copied = true }
			)
		]
	);
}
