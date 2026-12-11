// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Documentation.Tests.Diagnostics;

public class DiagnosticDetailsTests
{
	private static readonly Diagnostic Detailed = new()
	{
		Severity = Severity.Error,
		File = "docs/a.md",
		Line = 3,
		Message = "bad link",
		Category = "links",
		Help = "Point it at an existing page.",
		Detail = "The target was removed in 9.0.",
		Related =
		[
			new DiagnosticLocation("docs/b.md", 7, 2, 4, "linked from here"),
			new DiagnosticLocation(@"C:\docs\c.md", null, null, null, null)
		]
	};

	[Test]
	public void Default_Diagnostic_HasNoDetails()
	{
		var d = new Diagnostic();
		d.Category.Should().BeNull();
		d.Help.Should().BeNull();
		d.Detail.Should().BeNull();
		d.Related.Should().BeNull();
		d.RelatedLocations.Should().BeEmpty();
	}

	[Test]
	public void ToSnapshotText_IncludeDetails_RendersCategoryHelpDetailAndRelated() =>
		new[] { Detailed }
			.ToSnapshotText(includeDetails: true)
			.Should()
			.MatchInlineSnapshot(
				"""
			error docs/a.md:3 bad link
			  category: links
			  help: Point it at an existing page.
			  detail: The target was removed in 9.0.
			  related: docs/b.md:7:2 length=4 linked from here
			  related: /docs/c.md

			"""
			);

	[Test]
	public void ToSnapshotText_Default_IgnoresDetails() =>
		new[] { Detailed }.ToSnapshotText().Should().MatchInlineSnapshot("""
			error docs/a.md:3 bad link

			""");
}
