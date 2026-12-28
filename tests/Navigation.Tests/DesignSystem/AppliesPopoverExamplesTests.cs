// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Site.Components;
using Elastic.Documentation.Site.Components.Primitives.AppliesPopover;
using Nullean.Snapshots;

namespace Elastic.Documentation.Navigation.Tests.DesignSystem;

/// <summary>
/// The markup of every state the style guide shows for the applies-to badge: lifecycles with and without versions, planned, several
/// lifecycles, versioned and unversioned products, the page-level row and badges in prose. A change to what the badge or its panel
/// emits shows as a diff of the verified file.
/// </summary>
public class AppliesPopoverExamplesTests
{
	private static IEnumerable<ComponentSection> Sections =>
		[AppliesPopoverExamples.Popovers, AppliesPopoverExamples.Lifecycles, AppliesPopoverExamples.Several, AppliesPopoverExamples.InPage];

	public static IEnumerable<(string Section, string Example)> Examples() =>
		Sections.SelectMany(s => s.Examples.Select(e => (s.ClassName, e.Title)));

	private static string Slug(string text) => text.ToLowerInvariant().Replace(' ', '-').Replace(',', '-').Replace("--", "-");

	[Test]
	[MethodDataSource(nameof(Examples))]
	public async Task Example_RendersTheMarkupTheBadgeAndItsPanelNeed((string Section, string Example) e)
	{
		var example = Sections.First(s => s.ClassName == e.Section).Examples.First(x => x.Title == e.Example);
		var html = await example.RenderAsync(TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchHtmlSnapshot(
			name: $"{e.Section}.{Slug(e.Example)}",
			options: new SnapshotOptions { NameReplacesArguments = true }
		);
	}

	[Test]
	public void Examples_CoverEveryLifecycleInEveryVersionForm()
	{
		var titles = AppliesPopoverExamples.Lifecycles.Examples.Select(x => x.Title).ToList();

		titles.Should().BeEquivalentTo([
			"No version",
			"GA",
			"Preview",
			"Beta",
			"Experimental",
			"Planned",
			"Development",
			"Deprecated",
			"Removed",
			"Discontinued",
			"Unavailable"
		]);
	}
}
