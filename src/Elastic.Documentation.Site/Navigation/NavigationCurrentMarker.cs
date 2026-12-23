// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Runtime.CompilerServices;
using Elastic.Documentation.Navigation;

namespace Elastic.Documentation.Site.Navigation;

/// <summary>
/// Stamps <c>current</c> onto the cached sidebar HTML for the page being rendered,
/// and opens every ancestor group of that link. The tree itself is shared across
/// pages of the same island; only this changes per page, which is why it is applied
/// after the render cache.
/// </summary>
public static class NavigationCurrentMarker
{
	public static NavigationRenderResult Apply(NavigationRenderResult result, INavigationItem current) =>
		Apply(result, ResolveActiveUrl(current));

	public static NavigationRenderResult Apply(NavigationRenderResult result, string? currentUrl)
	{
		if (string.IsNullOrEmpty(result.Html) || string.IsNullOrEmpty(currentUrl))
			return result;

		var html = Apply(result.Html, currentUrl);
		return ReferenceEquals(html, result.Html) ? result : result with { Html = html };
	}

	// The same string instance is applied to every page of an island, so the scan happens once per tree and
	// a page only looks up the edits of its own link.
	private static readonly ConditionalWeakTable<string, Lazy<SidebarIndex>> Indexes = [];

	public static string Apply(string html, string currentUrl)
	{
		var index = Indexes.GetValue(html, static h => new Lazy<SidebarIndex>(() => SidebarIndex.Build(h))).Value;
		var edits = index.EditsFor(html, NormalizePath(currentUrl));
		return edits.Count == 0 ? html : ApplyEdits(html, edits);
	}

	/// <summary>Where in a sidebar each page's own link sits, and which folders enclose it.</summary>
	private sealed class SidebarIndex
	{
		private readonly Dictionary<string, List<LinkHit>> _hits = [];

		public static SidebarIndex Build(string html)
		{
			var index = new SidebarIndex();
			var stack = new List<Folder?>();
			var searchFrom = 0;
			while (true)
			{
				var tagStart = html.IndexOf('<', searchFrom);
				if (tagStart < 0)
					break;

				var tagEnd = html.IndexOf('>', tagStart);
				if (tagEnd < 0)
					break;

				searchFrom = tagEnd + 1;
				var tag = html.AsSpan(tagStart, tagEnd - tagStart);
				if (IsTag(tag, "li", end: true))
				{
					if (stack.Count > 0)
						stack.RemoveAt(stack.Count - 1);
					continue;
				}

				if (IsTag(tag, "li", end: false))
				{
					var isFolder = ElementHasClass(tag, "nav-folder") || ElementHasClass(tag, "nav-tree__group");
					stack.Add(isFolder ? new Folder(NearestFolder(stack)) : null);
					continue;
				}

				NoteCheckbox(stack, tag, tagStart, tagEnd);
				NoteClip(stack, tag, tagStart);
				index.NoteLink(stack, tag, tagStart, tagEnd);
			}

			return index;
		}

		public List<SpanEdit> EditsFor(string html, string target)
		{
			var edits = new List<SpanEdit>();
			if (!_hits.TryGetValue(target, out var hits))
				return edits;

			foreach (var hit in hits)
			{
				if (hit.Marked is not null)
					edits.Add(new SpanEdit(hit.TagStart, hit.TagEnd, hit.Marked));

				// a folder only opens through what the scan had seen of it before the link
				for (var folder = hit.Folder; folder is not null; folder = folder.Parent)
					OpenFolder(html, folder, hit.TagStart, edits);
			}

			return edits;
		}

		private static Folder? NearestFolder(List<Folder?> stack)
		{
			for (var i = stack.Count - 1; i >= 0; i--)
			{
				if (stack[i] is { } folder)
					return folder;
			}

			return null;
		}

		private static void NoteCheckbox(List<Folder?> stack, ReadOnlySpan<char> tag, int tagStart, int tagEnd)
		{
			if (stack.Count == 0 || !IsCheckbox(tag) || stack[^1] is not { InputStart: < 0 } top)
				return;

			top.InputStart = tagStart;
			top.InputEnd = tagEnd;
			top.InputChecked = HasCheckedAttribute(tag);
		}

		private static void NoteClip(List<Folder?> stack, ReadOnlySpan<char> tag, int tagStart)
		{
			if (stack.Count == 0 || !IsTag(tag, "div", end: false) || !ElementHasClass(tag, "nav-subtree-clip"))
				return;
			if (stack[^1] is not { ClipInsertAt: < 0 } top)
				return;

			var classEnd = ClassValueEnd(tag, tagStart);
			if (classEnd < 0)
				return;

			top.ClipStart = tagStart;
			top.ClipInsertAt = classEnd;
			top.ClipOpen = ElementHasClass(tag, "nav-subtree-clip--open");
		}

		private void NoteLink(List<Folder?> stack, ReadOnlySpan<char> tag, int tagStart, int tagEnd)
		{
			if (!IsTag(tag, "a", end: false))
				return;

			// The legacy tree marks the link with a class; the design-system tree marks it with aria-current.
			var isDesignSystemLink = ElementHasClass(tag, "nav-tree__link");
			if (!isDesignSystemLink && !ElementHasClass(tag, "sidebar-link"))
				return;

			// A link to a heading on the page is not the page itself, so only the page's own row is current.
			if (!TryGetQuotedAttribute(tag, "href", out var href) || href.Contains('#'))
				return;

			var key = NormalizePath(href).ToString();
			var marked = isDesignSystemLink ? WithAriaCurrent(tag) : WithCurrentClass(tag);
			if (!_hits.TryGetValue(key, out var hits))
				_hits[key] = hits = [];
			hits.Add(new LinkHit(tagStart, tagEnd, marked, NearestFolder(stack)));
		}

		private static void OpenFolder(string html, Folder folder, int linkStart, List<SpanEdit> edits)
		{
			if (folder.InputStart >= 0 && folder.InputStart < linkStart && !folder.InputChecked)
				edits.Add(new SpanEdit(folder.InputStart, folder.InputEnd, html[folder.InputStart..folder.InputEnd] + " checked"));

			if (folder.ClipInsertAt >= 0 && folder.ClipStart < linkStart && !folder.ClipOpen)
				edits.Add(new SpanEdit(folder.ClipInsertAt, folder.ClipInsertAt, " nav-subtree-clip--open"));
		}
	}

	/// <summary>
	/// Hidden pages have no sidebar row; highlight the nearest visible ancestor, matching
	/// <c>docs:nav-active</c>. Island pages keep their own URL because they have a sidebar.
	/// </summary>
	public static string ResolveActiveUrl(INavigationItem current)
	{
		if (!current.Hidden || current.FindIslandRoot() is not null)
			return current.Url;

		for (var parent = current.Parent; parent is not null; parent = parent.Parent)
		{
			if (!parent.Hidden)
				return parent.Url;
		}

		return current.Url;
	}

	internal static string NormalizePath(string url)
	{
		var path = NormalizePath(url.AsSpan());
		return path.Length == url.Length ? url : path.ToString();
	}

	private static ReadOnlySpan<char> NormalizePath(ReadOnlySpan<char> url)
	{
		var path = url;
		var cut = path.IndexOfAny('?', '#');
		if (cut >= 0)
			path = path[..cut];

		path = path.TrimEnd('/');
		return path.Length == 0 ? "/".AsSpan() : path;
	}

	private static bool TryGetQuotedAttribute(ReadOnlySpan<char> tag, string name, out ReadOnlySpan<char> value)
	{
		value = default;
		var start = IndexOfAttribute(tag, name);
		if (start < 0)
			return false;

		var end = tag[start..].IndexOf('"');
		if (end < 0)
			return false;

		value = tag.Slice(start, end);
		return true;
	}

	private static int IndexOfAttribute(ReadOnlySpan<char> tag, string name)
	{
		var offset = 0;
		while (true)
		{
			var index = tag[offset..].IndexOf(name, StringComparison.Ordinal);
			if (index < 0)
				return -1;

			var valueStart = offset + index + name.Length;
			if (tag.Length > valueStart + 1 && tag[valueStart] == '=' && tag[valueStart + 1] == '"')
				return valueStart + 2;

			offset = offset + index + 1;
		}
	}

	/// <summary>Returns the tag with <c>current</c> added to its class list, or <see langword="null"/> when nothing changes.</summary>
	private static string? WithCurrentClass(ReadOnlySpan<char> tag)
	{
		const string prefix = " class=\"";
		var classStart = tag.IndexOf(prefix, StringComparison.Ordinal);
		if (classStart < 0)
			return null;

		var valueStart = classStart + prefix.Length;
		var valueLength = tag[valueStart..].IndexOf('"');
		if (valueLength < 0)
			return null;

		var valueEnd = valueStart + valueLength;
		if (HasClass(tag[valueStart..valueEnd], "current"))
			return null;

		return string.Concat(tag[..valueEnd], " current", tag[valueEnd..]);
	}

	/// <summary>Returns the tag with <c>aria-current="page"</c> added, or <see langword="null"/> when it is already marked.</summary>
	private static string? WithAriaCurrent(ReadOnlySpan<char> tag) =>
		tag.IndexOf("aria-current=", StringComparison.Ordinal) >= 0 ? null : string.Concat(tag, " aria-current=\"page\"");

	private static bool HasClass(ReadOnlySpan<char> classes, string name)
	{
		foreach (var range in classes.Split(' '))
		{
			if (classes[range].Equals(name, StringComparison.Ordinal))
				return true;
		}

		return false;
	}

	private static bool ElementHasClass(ReadOnlySpan<char> tag, string name) =>
		TryGetQuotedAttribute(tag, "class", out var classes) && HasClass(classes, name);

	private static bool IsTag(ReadOnlySpan<char> tag, string name, bool end)
	{
		var isEndTag = tag.StartsWith("</", StringComparison.Ordinal);
		if (isEndTag != end)
			return false;

		var offset = end ? 2 : 1;
		if (tag.Length < offset + name.Length)
			return false;
		if (!tag.Slice(offset, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase))
			return false;

		if (tag.Length == offset + name.Length)
			return true;

		var next = tag[offset + name.Length];
		return char.IsWhiteSpace(next) || next == '/';
	}

	private static bool IsCheckbox(ReadOnlySpan<char> tag) =>
		IsTag(tag, "input", end: false)
			&& TryGetQuotedAttribute(tag, "type", out var type)
			&& type.Equals("checkbox", StringComparison.OrdinalIgnoreCase);

	private static bool HasCheckedAttribute(ReadOnlySpan<char> tag)
	{
		const string attribute = "checked";
		var index = 0;
		while (true)
		{
			var found = tag[index..].IndexOf(attribute, StringComparison.OrdinalIgnoreCase);
			if (found < 0)
				return false;

			index += found;
			var before = index == 0 ? ' ' : tag[index - 1];
			var afterIndex = index + attribute.Length;
			var after = afterIndex < tag.Length ? tag[afterIndex] : ' ';
			if ((char.IsWhiteSpace(before) || before == '<') && (char.IsWhiteSpace(after) || after is '=' or '/'))
				return true;

			index = afterIndex;
		}
	}

	private static int ClassValueEnd(ReadOnlySpan<char> tag, int tagStart)
	{
		const string prefix = " class=\"";
		var classStart = tag.IndexOf(prefix, StringComparison.Ordinal);
		if (classStart < 0)
			return -1;

		var valueStart = classStart + prefix.Length;
		var valueLength = tag[valueStart..].IndexOf('"');
		return valueLength < 0 ? -1 : tagStart + valueStart + valueLength;
	}

	// Edits are applied in one pass, into a string of the exact final length: a sidebar is megabytes and the page it
	// belongs to is rendered thousands of times, so a builder and its final copy would double what each page allocates.
	private static string ApplyEdits(string html, List<SpanEdit> edits)
	{
		edits.Sort(static (left, right) => left.Start.CompareTo(right.Start));
		var applied = new List<SpanEdit>(edits.Count);
		var position = 0;
		var lastStart = -1;
		var length = html.Length;
		foreach (var edit in edits)
		{
			if (edit.Start == lastStart || edit.Start < position)
				continue;

			lastStart = edit.Start;
			position = edit.End;
			applied.Add(edit);
			length += edit.Text.Length - (edit.End - edit.Start);
		}

		return string.Create(length, (html, applied), static (destination, state) =>
		{
			var (source, edits) = state;
			var read = 0;
			var write = 0;
			foreach (var edit in edits)
			{
				var gap = edit.Start - read;
				source.AsSpan(read, gap).CopyTo(destination[write..]);
				write += gap;
				edit.Text.CopyTo(destination[write..]);
				write += edit.Text.Length;
				read = edit.End;
			}

			source.AsSpan(read).CopyTo(destination[write..]);
		});
	}

	private readonly record struct SpanEdit(int Start, int End, string Text);

	private sealed class Folder(Folder? parent)
	{
		public Folder? Parent { get; } = parent;
		public int InputStart = -1;
		public int InputEnd;
		public bool InputChecked;
		public int ClipStart = -1;
		public int ClipInsertAt = -1;
		public bool ClipOpen;
	}

	private readonly record struct LinkHit(int TagStart, int TagEnd, string? Marked, Folder? Folder);
}
