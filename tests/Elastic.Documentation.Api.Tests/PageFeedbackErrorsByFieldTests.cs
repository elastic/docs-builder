// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.PageFeedback;

namespace Elastic.Documentation.Api.Tests;

public class PageFeedbackErrorsByFieldTests
{
	private static PageFeedbackRequest Valid { get; } = new(
		"/docs/page",
		"A page",
		PageFeedbackReaction.ThumbsDown,
		[PageFeedbackReason.Inaccurate],
		1,
		"It was wrong"
	);

	[Test]
	public void ErrorsByField_ValidRequest_IsEmpty() => PageFeedbackRequestConstraints.ErrorsByField(Valid).Should().BeEmpty();

	[Test]
	[Arguments("pageUrl", "pageUrl")]
	[Arguments("pageTitle", "pageTitle")]
	[Arguments("reaction", "reaction")]
	[Arguments("comment", "comment")]
	[Arguments("reasons", "reasons")]
	[Arguments("reasonSetVersion", "reasonSetVersion")]
	public void ErrorsByField_BrokenField_IsNamedByItsJsonName(string breakage, string field)
	{
		var request = breakage switch
		{
			"pageUrl" => Valid with { PageUrl = "https://example.org" },
			"pageTitle" => Valid with { PageTitle = " " },
			"reaction" =>
				Valid with { Reaction = PageFeedbackReaction.Unspecified, Reasons = null, ReasonSetVersion = null, Comment = null },
			"comment" => Valid with { Reasons = null, ReasonSetVersion = null },
			"reasons" => Valid with { Reasons = [PageFeedbackReason.Accurate] },
			"reasonSetVersion" => Valid with { ReasonSetVersion = null },
			_ => throw new ArgumentOutOfRangeException(nameof(breakage))
		};

		var errors = PageFeedbackRequestConstraints.ErrorsByField(request);

		errors.Should().ContainKey(field);
		errors[field].Should().NotBeEmpty();
	}

	[Test]
	public void ErrorsByField_SeveralBrokenFields_NamesEachOnce()
	{
		var errors = PageFeedbackRequestConstraints.ErrorsByField(Valid with { PageUrl = "", PageTitle = "" });

		errors.Keys.Should().BeEquivalentTo("pageUrl", "pageTitle");
	}

	[Test]
	public void ErrorsByField_HostileValues_AreNeverEchoed()
	{
		const string hostile = "<script>alert(1)</script>\r\nforged";

		var errors = PageFeedbackRequestConstraints.ErrorsByField(Valid with
		{
			PageUrl = hostile,
			PageTitle = new string('t', 501),
			Comment = hostile + new string('c', 2001)
		});

		errors.Should().NotBeEmpty();
		var text = string.Join('|', errors.SelectMany(e => e.Value));
		text.Should().NotContain("script").And.NotContain("forged");
	}
}
