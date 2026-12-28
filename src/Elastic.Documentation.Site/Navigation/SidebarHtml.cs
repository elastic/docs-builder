// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Encodings.Web;
using Elastic.Documentation.Site.Components.Navigation.RailHead;
using Microsoft.AspNetCore.Html;

namespace Elastic.Documentation.Site.Navigation;

/// <summary>Replaces <c>[Start, End)</c> of a sidebar with <see cref="Text"/>. An insert has <c>Start == End</c>.</summary>
public readonly record struct SidebarEdit(int Start, int End, string Text);

/// <summary>
/// The sidebar of one page: the tree its island shares, plus the few edits that mark the page's own row. A sidebar is
/// hundreds of kilobytes and every page of the island renders it, so the page writes the shared string in slices around
/// its edits and never builds a copy of its own.
/// </summary>
/// <param name="source">The shared tree.</param>
/// <param name="edits">Ordered by position and not overlapping.</param>
public sealed class SidebarHtml(string source, SidebarEdit[]? edits = null) : IHtmlContent
{
	public static SidebarHtml Empty { get; } = new(string.Empty);

	private readonly string _source = source;
	private readonly SidebarEdit[] _edits = edits ?? [];

	public bool IsBlank => string.IsNullOrWhiteSpace(_source);

	/// <summary>
	/// The head above the tree on a navigation-preview page: the levels above, the section and the find field. It travels with the tree
	/// so every layout that carries the sidebar can draw it, but it is not part of the shared tree string, which is the same for every
	/// page of the island while the version menu on the head is the page's own.
	/// </summary>
	public RailHeadModel? Head { get; private init; }

	public SidebarHtml WithHead(RailHeadModel? head) => new(_source, _edits) { Head = head };

	public static implicit operator SidebarHtml(string html) => new(html);

	public void WriteTo(TextWriter writer, HtmlEncoder encoder)
	{
		var read = 0;
		foreach (var edit in _edits)
		{
			writer.Write(_source.AsSpan(read, edit.Start - read));
			writer.Write(edit.Text);
			read = edit.End;
		}

		writer.Write(_source.AsSpan(read));
	}

	public override string ToString()
	{
		if (_edits.Length == 0)
			return _source;

		var length = _source.Length;
		foreach (var edit in _edits)
			length += edit.Text.Length - (edit.End - edit.Start);

		return string.Create(length, this, static (destination, sidebar) =>
		{
			var read = 0;
			var write = 0;
			foreach (var edit in sidebar._edits)
			{
				var gap = edit.Start - read;
				sidebar._source.AsSpan(read, gap).CopyTo(destination[write..]);
				write += gap;
				edit.Text.CopyTo(destination[write..]);
				write += edit.Text.Length;
				read = edit.End;
			}

			sidebar._source.AsSpan(read).CopyTo(destination[write..]);
		});
	}
}
