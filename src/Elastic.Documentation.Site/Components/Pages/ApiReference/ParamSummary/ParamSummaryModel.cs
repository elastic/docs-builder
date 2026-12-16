// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.ParamSummary;

/// <summary>How a section's one-line name summary is written, so its punctuation says what the names are.</summary>
public enum ParamSummaryStyle
{
	/// <summary>The fields of a JSON object: <c>{ a, b }</c>.</summary>
	Fields,

	/// <summary>The fields of each object in a JSON array: <c>[{ a, b }]</c>.</summary>
	ArrayOfFields,

	/// <summary>Alternatives, as when a body is a union: <c>A | B</c>.</summary>
	Variants,

	/// <summary>Names that are neither an object's fields nor alternatives, such as parameters or the fields of a form: <c>a, b</c>.</summary>
	List
}

/// <summary>
/// The names of a section on one line, shown beside its title while the section is folded. The names are drawn from
/// <c>data-name</c> by the stylesheet, so find-in-page skips them and a search for a field opens its section instead.
/// </summary>
public sealed record ParamSummaryModel
{
	public required IReadOnlyList<string> Names { get; init; }
	public ParamSummaryStyle Style { get; init; } = ParamSummaryStyle.Fields;

	public bool Variants => Style == ParamSummaryStyle.Variants;

	// An object with no named fields, such as a binary upload, has nothing to brace.
	public bool Braces => Style is ParamSummaryStyle.Fields or ParamSummaryStyle.ArrayOfFields && Names.Count > 0;

	public string Open => Style == ParamSummaryStyle.ArrayOfFields ? "[{ " : "{ ";
	public string Close => Style == ParamSummaryStyle.ArrayOfFields ? " }]" : " }";
}
