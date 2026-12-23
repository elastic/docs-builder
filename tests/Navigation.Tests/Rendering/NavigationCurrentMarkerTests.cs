// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Site.Navigation;
using RazorSlices;

namespace Elastic.Documentation.Navigation.Tests.Rendering;

public class NavigationCurrentMarkerTests
{
	[Test]
	public void Apply_MatchingSidebarLink_AddsCurrent()
	{
		const string html =
			"""
		                    <a href="/getting-started/installation" class="sidebar-link nav-link nav-v2-link">
		                    	<span>Installation</span>
		                    </a>
		                    """;

		var marked = NavigationCurrentMarker.Apply(html, "/getting-started/installation");

		marked.Should().Contain("class=\"sidebar-link nav-link nav-v2-link current\"");
	}

	[Test]
	public void Apply_TrailingSlash_StillMatches()
	{
		const string html = """<a href="/getting-started/" class="sidebar-link nav-folder-link nav-v2-link">Started</a>""";

		var marked = NavigationCurrentMarker.Apply(html, "/getting-started");

		marked.Should().Contain("nav-v2-link current\"");
	}

	[Test]
	public void Apply_PrefixUrl_DoesNotMatch()
	{
		const string html =
			"""
		                    <a href="/getting-started" class="sidebar-link nav-folder-link nav-v2-link">Started</a>
		                    <a href="/getting-started/installation" class="sidebar-link nav-link nav-v2-link">Install</a>
		                    """;

		var marked = NavigationCurrentMarker.Apply(html, "/getting-started/installation");

		marked.Should().Contain("href=\"/getting-started/installation\" class=\"sidebar-link nav-link nav-v2-link current\"");
		marked.Should().Contain("href=\"/getting-started\" class=\"sidebar-link nav-folder-link nav-v2-link\">");
		marked.Should().NotContain("href=\"/getting-started\" class=\"sidebar-link nav-folder-link nav-v2-link current\"");
	}

	[Test]
	public void Apply_InPageHeadingLinks_AreNotCurrent()
	{
		const string html =
			"""
		                    <a href="/api/kibana/group/endpoint-dashboards" class="sidebar-link nav-folder-link">Dashboards</a>
		                    <a href="/api/kibana/group/endpoint-dashboards#get-started" class="sidebar-link nav-link">Get started</a>
		                    """;

		var marked = NavigationCurrentMarker.Apply(html, "/api/kibana/group/endpoint-dashboards");

		marked.Should().Contain("class=\"sidebar-link nav-folder-link current\"");
		marked.Should().Contain("#get-started\" class=\"sidebar-link nav-link\">");
	}

	[Test]
	public void Apply_AlreadyCurrent_IsIdempotent()
	{
		const string html = """<a href="/guide" class="sidebar-link nav-link nav-v2-link current">Guide</a>""";

		var marked = NavigationCurrentMarker.Apply(html, "/guide");

		marked.Should().Be(html);
	}

	[Test]
	public void Apply_RootPath_MatchesIndex()
	{
		const string html = """<a href="/" class="sidebar-link nav-link nav-v2-link">docs-builder</a>""";

		var marked = NavigationCurrentMarker.Apply(html, "/");

		marked.Should().Contain("nav-v2-link current\"");
	}

	[Test]
	public void Apply_NonSidebarAnchor_IsIgnored()
	{
		const string html = """<a href="/getting-started" class="pages-nav-v2__back">Back</a>""";

		var marked = NavigationCurrentMarker.Apply(html, "/getting-started");

		marked.Should().Be(html);
	}

	[Test]
	public async Task TocTree_StampedHtml_MarksTheCurrentLeaf()
	{
		var model = new NavigationRenderModel
		{
			IsUsingNavigationDropdown = false,
			CurrentTopLevelNavigationTitle = "Docs",
			CurrentTopLevelUrl = "/",
			DropdownItems = [],
			BackLinks = [],
			RootIndex = new NavigationRenderNode
			{
				Kind = NavigationRenderNodeKind.Leaf,
				IsTopLevel = true,
				NavigationTitle = "docs-builder",
				Url = "/"
			},
			Tree =
			[
				new NavigationRenderNode
				{
					Kind = NavigationRenderNodeKind.Leaf,
					IsTopLevel = true,
					NavigationTitle = "Installation",
					Url = "/getting-started/installation"
				}
			],
			ContentHash = "current-leaf",
			NavigationPreviewEnabled = true
		};

		var html = await _TocTree.Create(model).RenderAsync(cancellationToken: TestContext.Current!.Execution.CancellationToken);
		var marked = NavigationCurrentMarker.Apply(html, "/getting-started/installation");

		marked.Should().Contain("href=\"/getting-started/installation\" aria-current=\"page\"");
		marked.Should().NotContain("href=\"/\" aria-current=\"page\"");
	}

	[Test]
	public void Apply_DesignSystemTree_OpensEveryAncestorFolder()
	{
		const string html =
			"""
			<ul class="nav-tree">
			<li class="nav-tree__group"><input class="nav-tree__toggle" type="checkbox" id="outer" data-nav-toggle><div class="nav-tree__row"><a class="nav-tree__link" href="/a">A</a></div>
			<ul class="nav-tree__children"><li class="nav-tree__group"><input class="nav-tree__toggle" type="checkbox" id="inner" data-nav-toggle><div class="nav-tree__row"><a class="nav-tree__link" href="/a/b">B</a></div>
			<ul class="nav-tree__children"><li class="nav-tree__item"><a class="nav-tree__link" href="/a/b/c">C</a></li></ul></li></ul></li>
			<li class="nav-tree__group"><input class="nav-tree__toggle" type="checkbox" id="other" data-nav-toggle><div class="nav-tree__row"><a class="nav-tree__link" href="/z">Z</a></div></li>
			</ul>
			""";

		var marked = NavigationCurrentMarker.Apply(html, "/a/b/c");

		marked.Should().Contain("href=\"/a/b/c\" aria-current=\"page\"");
		marked.Should().Contain("id=\"outer\" data-nav-toggle checked");
		marked.Should().Contain("id=\"inner\" data-nav-toggle checked");
		marked.Should().NotContain("id=\"other\" data-nav-toggle checked");
	}

	[Test]
	public void Apply_DesignSystemTree_IsIdempotent()
	{
		const string html = """<a class="nav-tree__link" href="/a" aria-current="page">A</a>""";

		NavigationCurrentMarker.Apply(html, "/a").Should().Be(html);
	}

	private const string Tree =
		"""
		<ul>
		<li class="nav-folder"><input type="checkbox" id="a"><a href="/a" class="sidebar-link">A</a>
		<div class="nav-subtree-clip"><ul>
		<li><a href="/a/one" class="sidebar-link">One</a></li>
		<li class="nav-folder"><input type="checkbox" id="b"><div class="nav-subtree-clip"><ul>
		<li><a href="/a/b/two" class="sidebar-link">Two</a></li>
		</ul></div></li>
		</ul></div></li>
		<li class="nav-folder"><a href="/c" class="sidebar-link">C</a><input type="checkbox" id="c">
		</li>
		</ul>
		""";

	[Test]
	public void Apply_ManyPagesOfTheSameHtml_EachGetsOnlyItsOwnEdits()
	{
		var forOne = NavigationCurrentMarker.Apply(Tree, "/a/one");
		var forTwo = NavigationCurrentMarker.Apply(Tree, "/a/b/two");
		var forOneAgain = NavigationCurrentMarker.Apply(Tree, "/a/one");

		forOneAgain.Should().Be(forOne);
		forOne.Should().Contain("""<a href="/a/one" class="sidebar-link current">""");
		forOne.Should().Contain("""id="a" checked""").And.NotContain("""id="b" checked""");
		forTwo.Should().Contain("""id="a" checked""").And.Contain("""id="b" checked""");
		forTwo.Should().NotContain("""class="sidebar-link current">One""");
	}

	[Test]
	public void Apply_LinkBeforeItsFolderCheckbox_LeavesTheFolderClosed()
	{
		var marked = NavigationCurrentMarker.Apply(Tree, "/c");

		marked.Should().Contain("""<a href="/c" class="sidebar-link current">""");
		marked.Should().NotContain("""id="c" checked""");
	}

	[Test]
	public void Apply_NoMatchingLink_ReturnsTheSameInstance() => NavigationCurrentMarker.Apply(Tree, "/nowhere").Should().BeSameAs(Tree);
}
