// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Site.Navigation;

namespace Elastic.Documentation.Navigation.Tests.Rendering;

public class SidebarHtmlTests
{
	private const string Tree =
		"""<ul><li><a href="/a" class="sidebar-link">A</a></li><li><a href="/b" class="sidebar-link">B</a></li></ul>""";

	[Test]
	public void WriteTo_MarkedPage_WritesTheSameHtmlAsTheString()
	{
		var sidebar = NavigationCurrentMarker.Mark(Tree, "/b");
		using var writer = new StringWriter();

		sidebar.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);

		writer.ToString().Should().Be(sidebar.ToString());
		writer
			.ToString()
			.Should()
			.Be("""<ul><li><a href="/a" class="sidebar-link">A</a></li><li><a href="/b" class="sidebar-link current">B</a></li></ul>""");
	}

	[Test]
	public void Mark_PageWithoutARow_KeepsTheSharedString()
	{
		var sidebar = NavigationCurrentMarker.Mark(Tree, "/missing");

		sidebar.ToString().Should().BeSameAs(Tree);
	}

	[Test]
	public void Sidebar_MarkedResult_BuildsHtmlOnlyWhenAsked()
	{
		var result = NavigationCurrentMarker.Apply(new NavigationRenderResult { Html = Tree, Id = "x" }, "/a");

		result.Html.Should().Contain("sidebar-link current\">A</a>");
		result.Sidebar.ToString().Should().Be(result.Html);
	}
}
