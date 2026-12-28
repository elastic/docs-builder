// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using Elastic.Documentation.Navigation;

namespace Elastic.Documentation.Site.Navigation;

/// <summary>
/// Gives a very large sidebar to the browser once instead of in every page. The whole tree is written to a file named
/// after its content, <c>_nav/&lt;hash&gt;.html</c>, and a page carries only the folders that hold it plus that file's address;
/// the browser fills in the rest and keeps it while the reader moves through the section. Only the navigation preview
/// publishes trees this way, and only the ones too large to repeat on every page.
/// </summary>
/// <param name="fileSystem">Where the files are written.</param>
/// <param name="outputDirectory">The folder the site's pages and <c>_static</c> are written to.</param>
/// <param name="urlPathPrefix">The address that folder is served under: empty, or a path such as <c>/docs</c>.</param>
public sealed class SidebarTreeFiles(IFileSystem fileSystem, string outputDirectory, string? urlPathPrefix)
{
	/// <summary>A sidebar shorter than this stays in the page: fetching it would cost more than repeating it.</summary>
	public const int MinimumLength = 48_000;

	private const string Folder = "_nav";

	private readonly string _prefix = string.IsNullOrWhiteSpace(urlPathPrefix) ? "" : $"/{urlPathPrefix.Trim('/')}";
	private readonly ConcurrentDictionary<string, Lazy<string?>> _published = new(StringComparer.Ordinal);

	/// <summary>The sidebar of the page <paramref name="current"/>, in the page's own copy or as the folders that hold it.</summary>
	public NavigationRenderResult Apply(NavigationRenderResult rendered, INavigationItem current) =>
		Apply(rendered, NavigationCurrentMarker.ResolveActiveUrl(current));

	/// <inheritdoc cref="Apply(NavigationRenderResult, INavigationItem)"/>
	public NavigationRenderResult Apply(NavigationRenderResult rendered, string url)
	{
		if (rendered.Html.Length < MinimumLength || string.IsNullOrEmpty(url))
			return NavigationCurrentMarker.Apply(rendered, url);

		var treeUrl = _published.GetOrAdd(rendered.Id, _ => new Lazy<string?>(() => Publish(rendered.Html))).Value;
		return treeUrl is null
			? NavigationCurrentMarker.Apply(rendered, url)
			: new NavigationRenderResult
			{
				Id = rendered.Id,
				Sidebar = NavigationCurrentMarker.MarkCore(rendered.Html, url, treeUrl),
				RailHead = rendered.RailHead
			};
	}

	private string? Publish(string html)
	{
		if (NavigationCurrentMarker.TreeRows(html) is not { } rows)
			return null;

		var name = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rows)))[..24];
		var directory = fileSystem.Path.Join(outputDirectory, Folder);
		_ = fileSystem.Directory.CreateDirectory(directory);
		fileSystem.File.WriteAllText(fileSystem.Path.Join(directory, $"{name}.html"), rows);
		return $"{_prefix}/{Folder}/{name}.html";
	}
}
