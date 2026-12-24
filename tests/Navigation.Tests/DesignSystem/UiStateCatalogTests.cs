// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Site.StyleGuide;

namespace Elastic.Documentation.Navigation.Tests.DesignSystem;

public class UiStateCatalogTests
{
	private static string StaticUrl(string path) => $"/_static/{path}";

	private static Cancel Ct => TestContext.Current!.Execution.CancellationToken;

	public static IEnumerable<string> ComponentIds() => UiStateCatalog.All().Where(s => s.Kind == UiStateKind.Component).Select(s => s.Id);

	[Test]
	public void States_HaveUniqueIds() =>
		UiStateCatalog
			.All()
			.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
			.Where(g => g.Count() > 1)
			.Select(g => g.Key)
			.Should()
			.BeEmpty("an id is the address of a state, so two states cannot share one");

	[Test]
	public void States_ListEveryPageLayoutAndPreview()
	{
		var ids = UiStateCatalog.All().Select(s => s.Id).ToHashSet();

		ids.Should().Contain(StyleGuideCatalog.Pages.Select(p => $"page/{p.Slug}"));
		ids.Should().Contain(LayoutSamples.Names.Select(n => $"layout/{n}"));
		ids.Should().Contain(StyleGuidePreviewCatalog.Entries.Select(e => UiStateCatalog.PreviewId(e.Id)));
	}

	[Test]
	public void States_ListEveryComponentExample() =>
		UiStateCatalog
			.All()
			.Count(s => s.Kind == UiStateKind.Component)
			.Should()
			.Be(StyleGuideCatalog.ComponentPages.Values.SelectMany(s => s).Sum(s => s.Examples.Count));

	[Test]
	[MethodDataSource(nameof(ComponentIds))]
	public void ComponentState_NamesItsExample(string id) => UiStateCatalog.FindExample(id).Should().NotBeNull();

	[Test]
	[MethodDataSource(nameof(ComponentIds))]
	public async Task ComponentState_RendersAlone_WithTheDesignSystemOnly(string id)
	{
		var html = await UiStateFrame.RenderComponentAsync(id, navigationPreview: true, StaticUrl, Ct);

		html.Should().NotBeNull().And.Contain("/_static/ds.css").And.Contain("/_static/ds.js");
		html.Should().NotContain("styles.css").And.Contain("name=\"docs:features\" content=\"navigation-preview\"");
	}

	[Test]
	public async Task ComponentState_WithoutALegacyCounterpart_IsNotRenderedFlagOff()
	{
		var id = ComponentIds().First();

		UiStateCatalog.Find(id)!.SupportsFlagOff.Should().BeFalse();
		(await UiStateFrame.RenderComponentAsync(id, navigationPreview: false, StaticUrl, Ct)).Should().BeNull();
	}

	[Test]
	public async Task StatesPage_LinksEveryStateAndOffersFlagOffOnlyWhereItExists()
	{
		var html = await StyleGuideCatalog.RenderAsync(UiStateCatalog.StatesPage, StaticUrl, Ct);

		html.Should().NotBeNull();
		foreach (var state in UiStateCatalog.All())
		{
			html.Should().Contain($"href=\"{state.Url()}\"");
			if (state.SupportsFlagOff)
				html.Should().Contain($"href=\"{state.Url(false)}\"");
			else
				html.Should().NotContain($"href=\"{state.Url(false)}\"");
		}
	}

	[Test]
	public async Task StatesPage_MakesEveryStateTitleALinkInTheSameTab()
	{
		var html = await StyleGuideCatalog.RenderAsync(UiStateCatalog.StatesPage, StaticUrl, Ct);

		html.Should().NotBeNull();
		foreach (var state in UiStateCatalog.All())
			html.Should().Contain($"<a class=\"sg-states__open\" href=\"{state.Url()}\">");
	}

	[Test]
	public async Task StatesPage_IsLeftOutOfTheExportedGuide()
	{
		var html = await StyleGuideCatalog.RenderPageAsync("foundations", StaticUrl, offline: true, Ct);

		html.Should().NotBeNull().And.NotContain($"/style-guide/{UiStateCatalog.StatesPage}");
	}

	[Test]
	[Arguments(null, true)]
	[Arguments("on", true)]
	[Arguments("off", false)]
	[Arguments("OFF", false)]
	[Arguments("nonsense", true)]
	public void NavigationPreviewOn_OnlyOffTurnsTheDesignSystemOff(string? flags, bool expected) =>
		UiStateCatalog.NavigationPreviewOn(flags).Should().Be(expected);

	[Test]
	public void StyleGuideLook_PinsKnownChoicesAfterTheHeadScripts()
	{
		var html = StyleGuideLook.Apply("<html><head><script>saved()</script></head><body></body></html>", "aurora", "black");

		html.Should().Contain("d.dataset.family=\"aurora\";delete d.dataset.type;d.dataset.theme=\"black\";");
		html.IndexOf("saved()", StringComparison.Ordinal).Should().BeLessThan(html.IndexOf("d.dataset.family", StringComparison.Ordinal));
	}

	[Test]
	public void StyleGuideLook_PinsAuroraMonoAsAuroraWithTheMonoType()
	{
		var html = StyleGuideLook.Apply("<html><head></head></html>", "aurora-mono", null);

		html.Should().Contain("d.dataset.family=\"aurora\";d.dataset.type=\"mono\";");
	}

	[Test]
	[Arguments("\"><script>x</script>", "nope")]
	[Arguments(null, null)]
	public void StyleGuideLook_IgnoresValuesThatAreNotKnownChoices(string? family, string? theme)
	{
		const string html = "<html><head></head></html>";

		StyleGuideLook.Apply(html, family, theme).Should().Be(html);
	}
}
