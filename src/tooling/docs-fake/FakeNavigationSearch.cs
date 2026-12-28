// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Documentation.Fake;

/// <summary>
/// The navigation search of a fake site, answered from the site's own built pages, so the finder in the API sidebar and the landing
/// pages searches the pages it sits beside. It reads each page's title, description and, for an API operation, its method and route.
/// </summary>
public static partial class FakeNavigationSearch
{
	private const int PageSize = 20;

	[GeneratedRegex("<title>(?<v>.*?)</title>", RegexOptions.Singleline, 1000)]
	private static partial Regex TitleTag();

	[GeneratedRegex("<meta name=\"description\" content=\"(?<v>[^\"]*)\"", RegexOptions.None, 1000)]
	private static partial Regex DescriptionTag();

	[GeneratedRegex("data-copy=\"(?<m>[A-Z]+) (?<r>[^\"]+)\"", RegexOptions.None, 1000)]
	private static partial Regex RouteTag();

	[GeneratedRegex("api-method-label\">(?<m>[A-Z]+)<", RegexOptions.None, 1000)]
	private static partial Regex MethodLabel();

	private sealed record Entry(
		string Type,
		string Url,
		string Title,
		string Description,
		string[] Parents,
		string? Method,
		string? Route,
		string Kind
	)
	{
		public string Haystack { get; } = $"{Title} {Description} {Route}".ToLowerInvariant();
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FakeSite, IReadOnlyList<Entry>> Indexes = [];

	public static IResult Handle(FakeSite site, IQueryCollection query) =>
		Results.Bytes(Search(site, query["q"].ToString(), query["type"].ToString(), query["page"].ToString()), "application/json");

	public static byte[] Search(FakeSite site, string q, string type, string pageNumber)
	{
		var entries = Indexes.GetValue(site, Index);
		var words = q.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
		var page = int.TryParse(pageNumber, out var p) && p > 0 ? p : 1;
		var matches = entries.Where(e => words.Length > 0 && words.All(w => e.Haystack.Contains(w, StringComparison.Ordinal))).ToArray();
		var shown = matches
			.Where(e => type.Length == 0 || e.Type == type)
			.OrderByDescending(e => words.Count(w => e.Title.Contains(w, StringComparison.OrdinalIgnoreCase)))
			.ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
			.ToArray();
		return Write(shown, matches, page, words);
	}

	private static byte[] Write(Entry[] shown, Entry[] matches, int page, string[] words)
	{
		using var stream = new MemoryStream();
		using (var json = new Utf8JsonWriter(stream))
		{
			json.WriteStartObject();
			json.WriteStartArray("results");
			foreach (var entry in shown.Skip((page - 1) * PageSize).Take(PageSize))
				WriteEntry(json, entry, words);
			json.WriteEndArray();
			json.WriteNumber("totalResults", shown.Length);
			json.WriteNumber("pageCount", shown.Length == 0 ? 0 : (shown.Length + PageSize - 1) / PageSize);
			json.WriteNumber("pageNumber", page);
			json.WriteNumber("pageSize", PageSize);
			json.WriteStartObject("aggregations");
			json.WriteStartObject("type");
			json.WriteNumber("docs", matches.Count(e => e.Type == "docs"));
			json.WriteNumber("api", matches.Count(e => e.Type == "api"));
			json.WriteEndObject();
			json.WriteEndObject();
			json.WriteEndObject();
		}
		return stream.ToArray();
	}

	private static void WriteEntry(Utf8JsonWriter json, Entry entry, string[] words)
	{
		json.WriteStartObject();
		json.WriteString("type", entry.Type);
		json.WriteString("url", entry.Url);
		json.WriteString("title", Mark(entry.Title, words));
		json.WriteString("description", Mark(entry.Description, words));
		json.WriteNumber("score", 1);
		json.WriteStartArray("parents");
		foreach (var parent in entry.Parents)
		{
			var split = parent.Split('|');
			json.WriteStartObject();
			json.WriteString("url", split[1]);
			json.WriteString("title", split[0]);
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteStartArray("properties");
		json.WriteEndArray();
		json.WriteStartArray("routes");
		if (entry.Method is not null && entry.Route is not null)
		{
			json.WriteStartObject();
			json.WriteString("path", entry.Route);
			json.WriteStartArray("methods");
			json.WriteStringValue(entry.Method.ToLowerInvariant());
			json.WriteEndArray();
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteBoolean("deprecated", false);
		json.WriteBoolean("landing", entry.Kind == "landing");
		json.WriteBoolean("page", entry.Kind == "page");
		json.WriteString("apiKey", entry.Type == "api" ? "elasticsearch" : null);
		json.WriteEndObject();
	}

	private static string Mark(string text, string[] words)
	{
		var encoded = WebUtility.HtmlEncode(text);
		foreach (var word in words)
			encoded = Regex.Replace(
				encoded,
				Regex.Escape(WebUtility.HtmlEncode(word)),
				"<mark>$0</mark>",
				RegexOptions.IgnoreCase,
				TimeSpan.FromSeconds(1)
			);
		return encoded;
	}

	private static IReadOnlyList<Entry> Index(FakeSite site)
	{
		var entries = new List<Entry>();
		foreach (var file in site.Files.Where(
			f => f.EndsWith("/index.html", StringComparison.Ordinal) && f.StartsWith("docs/", StringComparison.Ordinal)
		))
		{
			if (site.Read(file) is not { } bytes)
				continue;
			var html = Encoding.UTF8.GetString(bytes);
			var title = TitleTag().Match(html) is { Success: true } t
				? WebUtility.HtmlDecode(t.Groups["v"].Value).Split(" | ")[0].Trim()
				: file;
			var description = DescriptionTag().Match(html) is { Success: true } d ? WebUtility.HtmlDecode(d.Groups["v"].Value) : "";
			var url = "/" + file[..^"/index.html".Length];
			if (IsVersioned(url))
				continue;
			entries.Add(ToEntry(url, title, description, html));
		}
		return entries;
	}

	// A versioned copy of an API page repeats its unversioned page, so search lists the page once.
	private static bool IsVersioned(string url) =>
		url.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(s => s.Length > 1 && s[0] == 'v' && char.IsDigit(s[1]));

	private static Entry ToEntry(string url, string title, string description, string html)
	{
		var isApi = url.StartsWith("/docs/api/", StringComparison.Ordinal);
		if (!isApi)
			return new Entry("docs", url, title, description, ["Docs|/docs"], null, null, "doc");
		var segments = url.Split('/', StringSplitOptions.RemoveEmptyEntries);
		var parents = new List<string> { "Docs|/docs", "APIs|/docs/api" };
		if (segments.Length > 3)
			parents.Add($"{segments[2]}|/docs/api/{segments[2]}");
		var route = RouteTag().Match(html);
		var method = route.Success
			? route.Groups["m"].Value
			: MethodLabel().Match(html) is { Success: true } m ? m.Groups["m"].Value : null;
		var kind = segments.Length == 3 ? "landing" : url.Contains("/operation/", StringComparison.Ordinal) ? "operation" : "page";
		return new Entry("api", url, title, description, [.. parents], method, route.Success ? route.Groups["r"].Value : null, kind);
	}
}
