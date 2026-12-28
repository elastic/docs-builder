// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.ExpandAll;

/// <summary>One button that opens or folds every section and property of a page. The page script keeps its label in step with the page.</summary>
public sealed record ExpandAllModel
{
	/// <summary>Shows the button on a row of its own, for a page without the section-links bar to hold it.</summary>
	public bool Standalone { get; init; }
}
