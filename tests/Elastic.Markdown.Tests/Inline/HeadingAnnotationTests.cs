// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Markdig.Syntax;

namespace Elastic.Markdown.Tests.Inline;

public class HeadingAnnotationTests() : InlineTest(
	"""
	## Plain heading

	## Icon heading {icon}`check`

	## Anchored heading [my-anchor]

	## Both {icon}`check` [icon-anchor]

	## Annotated heading {applies_to}`stack: ga 9.0`
	"""
)
{
	[Test]
	public void Headings_KeepTheirTextWithoutIconsAndAnchors()
	{
		var headings = Document
			.Descendants<HeadingBlock>()
			.Where(h => h.Level == 2)
			.Select(h => (Header: h.GetData("header") as string, Anchor: h.GetData("anchor") as string))
			.ToArray();

		headings.Should().Equal(
			("Plain heading", null),
			("Icon heading", null),
			("Anchored heading", "[my-anchor]"),
			("Both", "[icon-anchor]"),
			("Annotated heading {applies_to}`stack: ga 9.0`", null)
		);
	}

	[Test]
	public void Headings_WarnAboutInlineAppliesToOnlyWhenTheyHaveIt() =>
		Collector
			.Diagnostics
			.Where(d => d.Message.Contains("inline 'applies_to' annotations with headings", StringComparison.Ordinal))
			.Should()
			.ContainSingle();
}
