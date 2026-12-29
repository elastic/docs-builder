// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.Documentation;
using Nullean.Snapshots.Json;

namespace Elastic.Authoring.Tests.FrontMatter;

public partial class AppliesToFrontMatterInHtml : AuthoringTest
{
	protected override Scenario Scenario =>
		Setup.Document(
			"""
			---
			applies_to:
			  stack: ga 9.1
			---
			# Test Page

			This is a test page with applies_to frontmatter.
			"""
		);

	[Test, DisplayName("writes the page applies_to as a JSON meta tag")]
	public async Task WritesAppliesToMetaTag()
	{
		var result = await Docs.Converts("index.md").Inner;
		var match = AppliesToMetaRegex().Match(result.Html);

		match.Success.Should().BeTrue("the page head should carry the docs:applies-to meta tag");
		WebUtility
			.HtmlDecode(match.Groups["content"].Value)
			.Should()
			.MatchInlineJsonSnapshot(
				"""
			[
			  {
			    "type": "stack",
			    "sub_type": "stack",
			    "lifecycle": "ga",
			    "version": "9.1+"
			  }
			]
			"""
			);
	}

	[GeneratedRegex("""<meta name="docs:applies-to" content="(?<content>[^"]*)"\s*/>""", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex AppliesToMetaRegex();
}

public class NoAppliesToFrontMatterInHtml : AuthoringTest
{
	protected override Scenario Scenario =>
		Setup.Document("""
			# Test Page

			This is a test page without applies_to frontmatter.
			""");

	[Test, DisplayName("does not write the meta tag when the page has no applies_to")]
	public async Task OmitsAppliesToMetaTag()
	{
		var result = await Docs.Converts("index.md").Inner;
		result.Html.Should().NotContain("docs:applies-to");
	}
}
