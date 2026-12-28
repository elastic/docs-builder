// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Site.StyleGuide;

namespace Elastic.Documentation.Navigation.Tests.DesignSystem;

/// <summary>
/// The markup of every state of every control: the classes and the ARIA and data hooks that the glass look keys on (aria-busy,
/// data-done, aria-pressed, aria-invalid, data-validity, data-copied, checked, selected). A state that loses its hook would
/// silently lose its look, so each one is a snapshot.
/// </summary>
public class ControlStateSnapshotTests
{
	private static readonly string[] Sections =
	[
		"btn",
		"input",
		"select",
		"check",
		"switch",
		"chip",
		"segmented",
		"filter-bar",
		"split-button",
		"copybtn",
		"search-field",
		"kbd",
		"tooltip",
		"toast",
		"pager",
		"breadcrumb",
		"finder",
		"page-jumper",
		"link-menu",
		"identity-menu",
		"theme-switch"
	];

	public static IEnumerable<(string Section, string Example)> States() => from sections in StyleGuideCatalog.ComponentPages.Values
																			from section in sections
																			where Sections.Contains(section.ClassName)
																			from example in section.Examples
																			select (section.ClassName, example.Title);

	private static string Slug(string title) => title.ToLowerInvariant().Replace(' ', '-');

	[Test]
	public void States_CoverEveryControlSection() => States().Select(s => s.Section).Distinct().Order().Should().Equal(Sections.Order());

	[Test]
	[MethodDataSource(nameof(States))]
	public async Task State_RendersItsHooks((string Section, string Example) state)
	{
		var section = StyleGuideCatalog.ComponentPages.Values.SelectMany(s => s).First(s => s.ClassName == state.Section);
		var html = await section
			.Examples
			.First(e => e.Title == state.Example)
			.RenderAsync(TestContext.Current!.Execution.CancellationToken);

		html.Should().MatchHtmlSnapshot(
			options: new SnapshotOptions { NameReplacesArguments = true },
			name: $"{state.Section}.{Slug(state.Example)}"
		);
	}
}
