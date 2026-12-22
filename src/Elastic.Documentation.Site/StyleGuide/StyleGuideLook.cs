// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.StyleGuide;

/// <summary>
/// Pins the theme family and mode of a style-guide page from <c>?family=&amp;theme=</c>, so any state can be linked in any look.
/// The pin is a script placed after the head script that applies the reader's saved choice, so it wins before first paint.
/// </summary>
public static class StyleGuideLook
{
	public static readonly IReadOnlyList<string> Families = ["aurora", "aurora-mono", "labs", "bold", "calm"];
	public static readonly IReadOnlyList<string> Themes = ["light", "dark", "black"];

	/// <summary>Controls a page can be shown with already open, so their states have an address too.</summary>
	public static readonly IReadOnlyList<string> Opens = ["drawer", "theme-menu"];

	/// <summary>The html with the look pinned, or unchanged when neither value is a known choice.</summary>
	public static string Apply(string html, string? family, string? theme, string? open = null)
	{
		var f = Pick(Families, family);
		var t = Pick(Themes, theme);
		var o = Pick(Opens, open);
		if (f is null && t is null && o is null)
			return html;

		var script = "<script>(function(d){"
			+ (f is null ? string.Empty : $"d.dataset.family=\"{FamilyAttribute(f)}\";" + TypeScript(f))
			+ (t is null ? string.Empty : $"d.dataset.theme=\"{t}\";")
			+ "})(document.documentElement)</script>"
			+ (o is null ? string.Empty : OpenScript(o));
		var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
		return head < 0 ? html : html.Insert(head, script);
	}

	private static string FamilyAttribute(string family) => family == "aurora-mono" ? "aurora" : family;

	private static string TypeScript(string family) => family == "aurora-mono" ? "d.dataset.type=\"mono\";" : "delete d.dataset.type;";

	private static string OpenScript(string open) => open switch
	{
		"drawer" =>
			"<script>addEventListener(\"load\",function(){var c=document.querySelector(\".layout__drawer-toggle\");if(c)c.checked=true})</script>",
		_ =>
			"<script>addEventListener(\"load\",function(){var m=document.querySelector(\".theme-menu\");if(m&&m.showPopover)m.showPopover()})</script>"
	};

	// Only the known choices are echoed into the page.
	private static string? Pick(IReadOnlyList<string> choices, string? value) =>
		choices.FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase));
}
