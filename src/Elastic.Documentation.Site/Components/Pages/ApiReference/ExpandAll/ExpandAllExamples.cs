// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.ExpandAll;

public static class ExpandAllExamples
{
	public static ComponentSection Toggles { get; } = new(
		"Expand all",
		"Opens or folds every section and property of an API page. It sits in the section-links bar, or on a row of its own where there is no bar.",
		"api-expand-toggle",
		[
			ComponentExample.Of("In the section-links bar", _ExpandAll.Create, new ExpandAllModel()),
			ComponentExample.Of("On its own row", _ExpandAll.Create, new ExpandAllModel { Standalone = true })
		]
	);
}
