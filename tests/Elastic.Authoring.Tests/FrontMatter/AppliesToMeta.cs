// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.Documentation;
using Nullean.Snapshots;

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

	[Test, DisplayName("writes one meta tag per applies_to key in the syntax authors write")]
	public async Task WritesOneMetaTagPerKey()
	{
		var result = await Docs.Converts("index.md").Inner;
		var tags = AppliesToMetaRegex().Matches(result.Html).Select(m => $"{m.Groups["name"].Value} = {m.Groups["content"].Value}");

		string.Join("\n", tags).Should().MatchInlineSnapshot("""
			docs:applies-to:stack = ga 9.1+
			""");
	}

	[GeneratedRegex("""<meta name="(?<name>docs:applies-to:[^"]+)" content="(?<content>[^"]*)"\s*/>""", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex AppliesToMetaRegex();
}

public class NoAppliesToFrontMatterInHtml : AuthoringTest
{
	protected override Scenario Scenario =>
		Setup.Document("""
			# Test Page

			This is a test page without applies_to frontmatter.
			""");

	[Test, DisplayName("does not write a meta tag when the page has no applies_to")]
	public async Task OmitsAppliesToMetaTags()
	{
		var result = await Docs.Converts("index.md").Inner;
		result.Html.Should().NotContain("docs:applies-to");
	}
}
