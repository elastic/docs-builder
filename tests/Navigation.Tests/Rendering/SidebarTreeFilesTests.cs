// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Site.Navigation;

namespace Elastic.Documentation.Navigation.Tests.Rendering;

public class SidebarTreeFilesTests
{
	private static string Group(string id, string title, params string[] pages) =>
		$"""<li class="nav-tree__group"><input class="nav-tree__toggle" type="checkbox" id="{id}" data-nav-toggle><div class="nav-tree__row"><a class="nav-tree__link" href="/api/{id}">{title}</a></div><ul class="nav-tree__children">{string.Concat(pages.Select(p => $"""<li class="nav-tree__item"><a class="nav-tree__link" href="/api/{id}/{p}">{p}</a></li>"""))}</ul></li>""";

	private static readonly string Tree = """<div class="nav-side"><nav><ul class="nav-tree" id="nav-tree-x">"""
		+ """<li class="nav-tree__item"><a class="nav-tree__link" href="/api">Overview</a></li>"""
		+ """<li class="nav-tree__group nav-tree__group--label"><span class="nav-tree__row nav-tree__row--heading">Operations</span><ul class="nav-tree__children">"""
		+ Group("alpha", "Alpha", "one", "two")
		+ Group("beta", "Beta", "three", "four")
		+ "</ul></li></ul></nav></div>";

	[Test]
	public void MarkCore_PageInAFolder_KeepsThatFolderAndLeavesTheOthersEmpty()
	{
		var sidebar = NavigationCurrentMarker.MarkCore(Tree, "/api/alpha/two", "/docs/_nav/abc.html").ToString();

		sidebar.Should().Contain("""<ul class="nav-tree" id="nav-tree-x" data-nav-src="/docs/_nav/abc.html">""");
		sidebar.Should().Contain("href=\"/api/alpha/one\"").And.Contain("href=\"/api/alpha/two\" aria-current=\"page\"");
		sidebar.Should().NotContain("/api/beta/three");
		sidebar.Should().Contain("""<ul class="nav-tree__children"></ul></li>""");
		sidebar.Should().Contain("Operations");
	}

	[Test]
	public void MarkCore_PageWithoutARow_LeavesEveryFolderWithATogglePruned()
	{
		var sidebar = NavigationCurrentMarker.MarkCore(Tree, "/elsewhere", "/docs/_nav/abc.html").ToString();

		sidebar.Should().NotContain("/api/alpha/one").And.NotContain("/api/beta/three");
		sidebar.Should().Contain("href=\"/api/alpha\"").And.Contain("href=\"/api/beta\"");
	}

	[Test]
	public void TreeRows_Sidebar_IsTheContentOfTheTreeList()
	{
		var rows = NavigationCurrentMarker.TreeRows(Tree);

		rows.Should().StartWith("""<li class="nav-tree__item"><a class="nav-tree__link" href="/api">""");
		rows.Should().EndWith("</ul></li>");
		rows.Should().Contain("/api/beta/four");
	}

	[Test]
	public void Apply_LargeSidebar_WritesTheTreeOnceAndLinksIt()
	{
		var fs = new MockFileSystem();
		var files = new SidebarTreeFiles(fs, "/out", "/docs");
		var rendered = new NavigationRenderResult { Html = Large(), Id = "tree-1" };

		var first = files.Apply(rendered, "/api/alpha/one");
		var second = files.Apply(rendered, "/api/beta/four");

		var written = fs.Directory.GetFiles("/out/_nav");
		written.Should().ContainSingle();
		first.Sidebar.ToString().Should().Contain($"data-nav-src=\"/docs/_nav/{fs.Path.GetFileName(written[0])}\"");
		second.Sidebar.ToString().Should().Contain(fs.Path.GetFileName(written[0]));
		fs.File.ReadAllText(written[0]).Should().Be(NavigationCurrentMarker.TreeRows(rendered.Html));
		first.Sidebar.ToString().Length.Should().BeLessThan(rendered.Html.Length / 2);
	}

	[Test]
	public void Apply_SmallSidebar_StaysInThePage()
	{
		var fs = new MockFileSystem();
		var files = new SidebarTreeFiles(fs, "/out", "/docs");
		var rendered = new NavigationRenderResult { Html = Tree, Id = "tree-2" };

		var result = files.Apply(rendered, "/api/alpha/one");

		fs.Directory.Exists("/out/_nav").Should().BeFalse();
		result.Sidebar.ToString().Should().NotContain("data-nav-src").And.Contain("/api/beta/three");
	}

	private static string Large()
	{
		var pages = Enumerable.Range(0, 400).Select(i => $"page-number-{i}").ToArray();
		return Tree.Replace(
			"</ul></li></ul></nav></div>",
			Group("gamma", "Gamma", pages) + Group("delta", "Delta", pages) + "</ul></li></ul></nav></div>"
		);
	}
}
