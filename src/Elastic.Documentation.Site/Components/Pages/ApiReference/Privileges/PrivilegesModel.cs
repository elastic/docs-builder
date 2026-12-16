// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Microsoft.AspNetCore.Html;

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.Privileges;

/// <summary>
/// One kind of privilege: its label beside the names, which are small tags. A group with no names is a note that spans
/// the row. The names arrive encoded, with any break opportunities already in them.
/// </summary>
public sealed record PrivilegeGroup
{
	public string Label { get; init; } = "";
	public IReadOnlyList<HtmlString> Names { get; init; } = [];

	/// <summary>Written between the names, such as "or" for alternatives.</summary>
	public string? Join { get; init; }

	/// <summary>The text of a group that has no names.</summary>
	public HtmlString? Note { get; init; }
}

/// <summary>What the caller needs before using an operation, as rows of labelled tags.</summary>
public sealed record PrivilegesModel
{
	public required IReadOnlyList<PrivilegeGroup> Groups { get; init; }
}
