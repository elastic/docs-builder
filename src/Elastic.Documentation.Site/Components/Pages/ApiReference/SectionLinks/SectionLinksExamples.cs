// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.SectionLinks;

public static class SectionLinksExamples
{
	private static readonly SectionLink[] Links =
	[
		new("Path parameters", "path-params"),
		new("Query parameters", "query-params"),
		new("Request body", "request-body"),
		new("Responses", "responses")
	];

	public static ComponentSection Bars { get; } = new(
		"Section links",
		"A row of links to the sections of an operation page. It pins under the header as the reader scrolls, and the section in view reads as the current one.",
		"api-section-links",
		[
			ComponentExample.Of("Links", _SectionLinks.Create, new SectionLinksModel { Links = Links }),
			ComponentExample.Of("With a title row", _SectionLinks.Create, new SectionLinksModel { Links = Links, Title = "Get a document" })
		]
	);
}
