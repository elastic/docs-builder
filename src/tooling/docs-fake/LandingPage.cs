// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text;
using Elastic.Documentation.Fakes;

namespace Documentation.Fake;

/// <summary>The page at the landing port: one card for each fake site, and a form that rebuilds them with other options.</summary>
public static class LandingPage
{
	public static string Render(FakeSession session)
	{
		var options = session.Options;
		var page = new StringBuilder();
		_ = page.Append(
			"""
			<!doctype html><html lang="en"><head><meta charset="utf-8"><title>docs-fake</title>
			<style>
			body{font:16px/1.5 system-ui,sans-serif;margin:0;background:#f6f9fc;color:#1a1c21}
			main{max-width:60rem;margin:2rem auto;padding:0 1rem}
			h1{margin:.2rem 0}
			form{display:flex;flex-wrap:wrap;gap:.75rem 1rem;align-items:end;background:#fff;border:1px solid #d3dae6;border-radius:6px;padding:1rem}
			label{display:flex;flex-direction:column;font-size:.8rem;color:#535966}
			select,input{font:inherit;padding:.3rem}
			button{font:inherit;padding:.4rem 1rem;background:#0b64dd;color:#fff;border:0;border-radius:4px;cursor:pointer}
			.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(18rem,1fr));gap:1rem;margin-top:1.5rem}
			.card{background:#fff;border:1px solid #d3dae6;border-radius:6px;padding:1rem}
			.card h2{margin:0 0 .3rem;font-size:1.1rem}
			.error{color:#bd271e;font-size:.85rem}
			code{background:#eef2f7;padding:0 .2rem}
			</style></head><body><main>
			<h1>docs-fake</h1>
			<p>Fake documentation worlds, built in memory with the real builds. Nothing is read from the network or the registries.</p>
			<form action="/rebuild" method="get">
			"""
		);
		_ = page.Append(Select("size", options.Size, Enum.GetValues<WorldSize>()));
		_ = page.Append($"<label>seed<input name=\"seed\" type=\"number\" value=\"{options.Seed}\"></label>");
		_ = page.Append(Select("links", options.Links, Enum.GetValues<LinksChoice>()));
		_ = page.Append(Select("navigation", options.Navigation, Enum.GetValues<NavigationChoice>()));
		_ = page.Append(Select("broken", options.Broken, Enum.GetValues<BrokenChoice>()));
		_ = page.Append(
			$"<label>versioned<input name=\"versioned\" type=\"checkbox\"{(options.Versioned ? " checked" : string.Empty)}></label>"
		);
		_ = page.Append(
			$"<label>navigation preview<input name=\"preview\" type=\"checkbox\"{(options.NavigationPreview ? " checked" : string.Empty)}></label>"
		);
		_ = page.Append("<button type=\"submit\">Rebuild</button></form><div class=\"cards\">");
		foreach (var kind in FakeSites.Kinds)
			_ = page.Append(Card(session, kind));
		_ = page.Append(
			"</div><p>The codex, the isolated site and the release notes build from the same world without links between products, which they cannot resolve.</p></main></body></html>"
		);
		return page.ToString();
	}

	private static string Card(FakeSession session, string kind)
	{
		var site = session.SiteOf(kind);
		var port = session.PortOf(kind);
		if (site is null)
			return $"<div class=\"card\"><h2>{kind}</h2><p>Not built yet.</p></div>";
		var link = $"http://localhost:{port}{site.StartPath}";
		var errors = string.Concat(site.Errors.Take(3).Select(e => $"<div class=\"error\">{WebUtility.HtmlEncode(e)}</div>"));
		var more = site.Errors.Count > 3 ? $"<div class=\"error\">and {site.Errors.Count - 3} more</div>" : string.Empty;
		return $"<div class=\"card\"><h2><a href=\"{link}\">{kind}</a></h2><p>{site.Description}</p><p>{site.Files.Count} files on port {port}.</p>{errors}{more}</div>";
	}

	private static string Select<T>(string name, T current, IEnumerable<T> values) where T : struct, Enum =>
		$"<label>{name}<select name=\"{name}\">{string.Concat(values.Select(v => $"<option value=\"{v}\"{(EqualityComparer<T>.Default.Equals(v, current) ? " selected" : string.Empty)}>{v}</option>"))}</select></label>";
}
