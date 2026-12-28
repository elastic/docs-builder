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

		var sidebar = Mark(result.Html, currentUrl);
		return new NavigationRenderResult { Id = result.Id, Sidebar = sidebar, RailHead = result.RailHead };
	}

	// The same string instance is applied to every page of an island, so the scan happens once per tree and
	// a page only looks up the edits of its own link.
	private static readonly ConditionalWeakTable<string, Lazy<SidebarIndex>> Indexes = [];

	public static string Apply(string html, string currentUrl) => Mark(html, currentUrl).ToString();

	/// <summary>The sidebar for a page, as the shared tree plus the edits of that page. It copies nothing of the tree.</summary>
	public static SidebarHtml Mark(string html, string currentUrl)
	{
		var edits = IndexOf(html).EditsFor(html, NormalizePath(currentUrl));
		return edits.Count == 0 ? new SidebarHtml(html) : new SidebarHtml(html, OrderEdits(edits));
	}

	/// <summary>
	/// The sidebar of a page whose full tree is published as a file at <paramref name="treeUrl"/>: the rows of the folders that
	/// hold the page stay, the rest are left out, and the tree's list says where the whole of it can be fetched.
	/// </summary>
	public static SidebarHtml MarkCore(string html, string currentUrl, string treeUrl)
	{
		var index = IndexOf(html);
		if (index.TreeTagEnd < 0)
			return Mark(html, currentUrl);

		var target = NormalizePath(currentUrl);
		var edits = index.EditsFor(html, target);
		edits.AddRange(index.CoreEditsFor(target));
		edits.Add(new SidebarEdit(index.TreeTagEnd, index.TreeTagEnd, $" data-nav-src=\"{treeUrl}\""));
		return new SidebarHtml(html, OrderEdits(edits));
	}

	/// <summary>The rows of the tree, the part of the sidebar that the page's own copy may leave out.</summary>
	public static string? TreeRows(string html)
	{
		var index = IndexOf(html);
		return index.TreeInnerStart < 0 || index.TreeInnerEnd < index.TreeInnerStart
			? null
			: html[index.TreeInnerStart..index.TreeInnerEnd];
	}

	private static SidebarIndex IndexOf(string html) =>
		Indexes.GetValue(html, static h => new Lazy<SidebarIndex>(() => SidebarIndex.Build(h))).Value;

	/// <summary>Where in a sidebar each page's own link sits, and which folders enclose it.</summary>
	private sealed class SidebarIndex
	{
		private readonly Dictionary<string, List<LinkHit>> _hits = [];
		private readonly List<Folder> _roots = [];

		/// <summary>Where the tree's own list opens (its <c>&gt;</c>) and where its rows start and end. -1 when the html has no tree.</summary>
		public int TreeTagEnd { get; private set; } = -1;
		public int TreeInnerStart { get; private set; } = -1;
		public int TreeInnerEnd { get; private set; } = -1;

		public static SidebarIndex Build(string html)
		{
			var index = new SidebarIndex();
			var stack = new List<Folder?>();
			var searchFrom = 0;
			var lastListClose = -1;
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
					{
						if (stack[^1] is { ChildrenStart: >= 0 } closing)
							closing.ChildrenEnd = lastListClose;
						stack.RemoveAt(stack.Count - 1);
					}

					continue;
				}

				if (IsTag(tag, "li", end: false))
				{
					var isFolder = ElementHasClass(tag, "nav-folder") || ElementHasClass(tag, "nav-tree__group");
					var folder = isFolder ? new Folder(NearestFolder(stack)) : null;
					if (folder is not null)
						index.AddFolder(folder);
					stack.Add(folder);
					continue;
				}

				if (IsTag(tag, "ul", end: true))
				{
					lastListClose = tagStart;
					continue;
				}

				if (IsTag(tag, "ul", end: false))
				{
					index.NoteList(stack, tag, tagEnd);
					continue;
				}

				NoteCheckbox(stack, tag, tagStart, tagEnd);
				NoteClip(stack, tag, tagStart);
				index.NoteLink(stack, tag, tagStart, tagEnd);
			}

			index.TreeInnerEnd = index.TreeInnerStart < 0 ? -1 : html.LastIndexOf("</ul>", StringComparison.Ordinal);
			return index;
		}

		private void AddFolder(Folder folder)
		{
			if (folder.Parent is null)
				_roots.Add(folder);
			else
				folder.Parent.Kids.Add(folder);
		}

		private void NoteList(List<Folder?> stack, ReadOnlySpan<char> tag, int tagEnd)
		{
			if (TreeTagEnd < 0 && ElementHasClass(tag, "nav-tree"))
			{
				TreeTagEnd = tagEnd;
				TreeInnerStart = tagEnd + 1;
				return;
			}

			if (stack.Count > 0 && stack[^1] is { ChildrenStart: < 0 } top && ElementHasClass(tag, "nav-tree__children"))
				top.ChildrenStart = tagEnd + 1;
		}

		/// <summary>
		/// What a page of the sidebar can leave out until the whole tree has loaded: the rows of every folder with a toggle
		/// that does not hold the page's own row. Those folders are closed, so a reader sees no difference.
		/// </summary>
		public List<SidebarEdit> CoreEditsFor(string target)
		{
			var open = new HashSet<Folder>();
			if (_hits.TryGetValue(target, out var hits))
			{
				foreach (var hit in hits)
				{
					for (var folder = hit.Folder; folder is not null; folder = folder.Parent)
						_ = open.Add(folder);
				}
			}

			var edits = new List<SidebarEdit>();
			Prune(_roots, open, edits);
			return edits;
		}

		private static void Prune(List<Folder> folders, HashSet<Folder> open, List<SidebarEdit> edits)
		{
			foreach (var folder in folders)
			{
				if (folder.InputStart < 0 || open.Contains(folder))
					Prune(folder.Kids, open, edits);
				else if (folder.ChildrenStart >= 0 && folder.ChildrenEnd > folder.ChildrenStart)
					edits.Add(new SidebarEdit(folder.ChildrenStart, folder.ChildrenEnd, string.Empty));
			}
		}

		public List<SidebarEdit> EditsFor(string html, string target)
		{
			var edits = new List<SidebarEdit>();
			if (!_hits.TryGetValue(target, out var hits))
				return edits;

			foreach (var hit in hits)
			{
				if (hit.Marked is not null)
					edits.Add(new SidebarEdit(hit.TagStart, hit.TagEnd, hit.Marked));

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

		private static void OpenFolder(string html, Folder folder, int linkStart, List<SidebarEdit> edits)
		{
			if (folder.InputStart >= 0 && folder.InputStart < linkStart && !folder.InputChecked)
				edits.Add(new SidebarEdit(folder.InputStart, folder.InputEnd, html[folder.InputStart..folder.InputEnd] + " checked"));

			if (folder.ClipInsertAt >= 0 && folder.ClipStart < linkStart && !folder.ClipOpen)
				edits.Add(new SidebarEdit(folder.ClipInsertAt, folder.ClipInsertAt, " nav-subtree-clip--open"));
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

	private static SidebarEdit[] OrderEdits(List<SidebarEdit> edits)
	{
		edits.Sort(static (left, right) => left.Start.CompareTo(right.Start));
		var applied = new List<SidebarEdit>(edits.Count);
		var position = 0;
		var lastStart = -1;
		foreach (var edit in edits)
		{
			if (edit.Start == lastStart || edit.Start < position)
				continue;

			lastStart = edit.Start;
			position = edit.End;
			applied.Add(edit);
		}

		return [.. applied];
	}

	private sealed class Folder(Folder? parent)
	{
		public Folder? Parent { get; } = parent;
		public List<Folder> Kids { get; } = [];
		public int ChildrenStart = -1;
		public int ChildrenEnd = -1;
		public int InputStart = -1;
		public int InputEnd;
		public bool InputChecked;
		public int ClipStart = -1;
		public int ClipInsertAt = -1;
		public bool ClipOpen;
	}

	private readonly record struct LinkHit(int TagStart, int TagEnd, string? Marked, Folder? Folder);
}
