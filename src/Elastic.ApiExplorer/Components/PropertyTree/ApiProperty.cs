// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Operations;
using Elastic.ApiExplorer.Types;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Site.ApplicabilityBadges;
using Microsoft.AspNetCore.Html;

namespace Elastic.ApiExplorer.Components.PropertyTree;

/// <summary>An external documentation link with its elastic.co treatment precomputed.</summary>
public record ExternalDocLink(string Url, bool IsElasticDocs, string? Description = null)
{
	public string LinkText =>
		!string.IsNullOrWhiteSpace(Description)
			? Description
			: IsElasticDocs ? "Read the reference documentation" : "External documentation";

	/// <summary>The text for a property's name line, where the long default would wrap onto a line of its own.</summary>
	public string ShortLinkText => !string.IsNullOrWhiteSpace(Description) ? Description : IsElasticDocs ? "Reference" : "External docs";
}

/// <summary>An earlier row on the page whose fields (or union options) a row repeats; the row links back to it.</summary>
/// <remarks><see cref="Owner"/> names the variant or row the first listing sits in, since many listings share a name.</remarks>
public record RepeatedShape(string Name, string AnchorId, bool IsUnion, string? Owner = null)
{
	public string Label => IsUnion ? "Same options as" : "Same fields as";

	/// <summary>What the link reads on the page: the name the target row shows.</summary>
	public string DisplayName => ApiProperty.DisplayNameOf(Name);
}

/// <summary>A link from a group-4 property row to that schema's dedicated page.</summary>
/// <param name="TypeName">The link text where it stands on its own ("See X", "Also includes").</param>
/// <param name="SchemaId">The page's schema id; a row's type annotation links the spans that name it.</param>
public record TypePageLink(string TypeName, string? Url, string? SchemaId = null);

/// <summary>A single validation constraint, e.g. <c>min: 5</c> or <c>default: 10</c>.</summary>
public record ConstraintDisplay(string Text, string? Code = null);

/// <summary>How a union renders inline on a property row.</summary>
public enum UnionDisplayKind
{
	/// <summary>An <c>X | X[]</c> pair: rendered as a compact "One of: X or []X" row.</summary>
	SimpleArrayUnion,

	/// <summary>Everything else: rendered as "One of:" badges (empty when variants expand below).</summary>
	Badges
}

/// <summary>One "One of:" badge for a union option.</summary>
/// <param name="Url">The page of a type documented on its own (QueryContainer, …), for <c>X</c> and <c>X[]</c> alike.</param>
public record UnionBadge(string Text, bool IsTypeOption, string? Url = null)
{
	/// <summary>The linked type's name, without the <c>[]</c> an array option adds.</summary>
	public string LinkText => Text.EndsWith("[]", StringComparison.Ordinal) ? Text[..^2] : Text;

	/// <summary>What follows the link: <c>[]</c> for an array option, so the link names the type alone.</summary>
	public string AfterLink => Text.EndsWith("[]", StringComparison.Ordinal) ? "[]" : "";
}

/// <summary>The precomputed inline rendering of a union type on a property row.</summary>
public record UnionDisplay
{
	public required UnionDisplayKind Kind { get; init; }

	/// <summary>Base type name of an <c>X | X[]</c> union (<see cref="UnionDisplayKind.SimpleArrayUnion"/>).</summary>
	public string? SimpleUnionBaseName { get; init; }

	/// <summary>Whether the simple union's base type is an object (shows the <c>{}</c> icon).</summary>
	public bool SimpleUnionIsObject { get; init; }

	/// <summary>Value-type keyword prefix (e.g. <c>string </c>) for the simple union base name.</summary>
	public string SimpleUnionValueTypePrefix { get; init; } = "";

	/// <summary>Union option badges (<see cref="UnionDisplayKind.Badges"/>).</summary>
	public IReadOnlyList<UnionBadge> Badges { get; init; } = [];

	/// <summary>The schema keyword the union came from, <c>oneOf</c> or <c>anyOf</c>.</summary>
	public UnionKeyword? Keyword { get; init; }

	/// <summary>"Any of:" when any number of options can match, "One of:" otherwise.</summary>
	public string Label => SchemaHelpers.UnionLabel(Keyword);

	/// <summary>Discriminator property name shown next to the badges.</summary>
	public string? DiscriminatorProperty { get; init; }

	/// <summary>
	/// Closes the badges of a union that mixes literal values with objects, pointing at the variants listed below, so the
	/// literals and the objects read as one list of options.
	/// </summary>
	public string? MoreOptions { get; init; }
}

/// <summary>Which nested rendering a property expands into.</summary>
public enum ChildKind
{
	None,

	/// <summary>Dictionary value properties nested under a synthetic <c>&lt;string&gt;</c> key row.</summary>
	Dictionary,

	/// <summary>A plain nested property list (object, array items or simple-union base type).</summary>
	PropertyList,

	/// <summary>The variants of a union, or of <c>X</c> in an <c>X | X[]</c> union; hidden until found when collapsed.</summary>
	UnionVariants
}

/// <summary>The id of the container that holds a row's nested rows, which its show/hide toggle controls.</summary>
public static class NestedRowsId
{
	// A field's anchor is "{row}-{name}", so a field named "children" would take a single-dash suffix: the double dash keeps them apart.
	public static string Of(string anchorId) => $"{anchorId}--children";
}

/// <summary>The synthetic <c>&lt;string&gt;</c> key row a dictionary property nests its value properties under.</summary>
public record DictionaryChildDisplay
{
	public required string KeyAnchorId { get; init; }

	/// <summary>The JSON path of the map's values, such as <c>aggs.&lt;string&gt;</c>; null where paths are not shown.</summary>
	public string? JsonPath { get; init; }

	/// <summary>The hover tooltip of the key row: the JSON path, with <c>*</c> for the map's key.</summary>
	public string? TooltipPath => JsonPath is { } path ? ApiProperty.ShownPath(path) : null;
	public string ChildrenId => NestedRowsId.Of(KeyAnchorId);
	public required int Depth { get; init; }
	public required bool IsCollapsible { get; init; }
	public required bool DefaultExpanded { get; init; }
	public required int NestedCount { get; init; }
	public required bool UseHidden { get; init; }
	public required TypeAnnotation ValueType { get; init; }

	/// <summary>The literals a map value can take, as a "Values:" row under the key.</summary>
	public IReadOnlyList<string> EnumValues { get; init; } = [];
	public required ApiPropertyList Properties { get; init; }

	/// <summary>The variants of a map whose values are a union, listed after the value's own properties.</summary>
	public ApiUnionVariants? Variants { get; init; }
}

/// <summary>The precomputed children of a property, discriminated by <see cref="Kind"/>.</summary>
public record ApiPropertyChildren
{
	public static readonly ApiPropertyChildren None = new() { Kind = ChildKind.None, UseHidden = false };

	public required ChildKind Kind { get; init; }

	/// <summary>Whether the child wrapper renders with hidden="until-found".</summary>
	public required bool UseHidden { get; init; }

	public ApiPropertyList? Properties { get; init; }
	public ApiUnionVariants? Variants { get; init; }
	public DictionaryChildDisplay? Dictionary { get; init; }

	/// <summary>
	/// Every row nested directly under the property, in page order: its fields, its map values' fields, then the fields of each
	/// listed variant, nested variants included. Walkers that visit rows (the search index, row counts) read this, so a new
	/// kind of child needs one change here.
	/// </summary>
	public IEnumerable<ApiProperty> NestedRows =>
		(Properties?.Items ?? [])
			.Concat(Dictionary?.Properties.Items ?? [])
			.Concat(Dictionary?.Variants?.Rows ?? [])
			.Concat(Variants?.Rows ?? []);
}

/// <summary>
/// A single renderable property row, with every structural and display decision the view needs precomputed. It does not
/// depend on where the fields come from: <see cref="ApiPropertyTreeBuilder"/> builds it from OpenAPI schemas, and other
/// schema formats (Arrow) build it from their own, so they share the views and styles.
/// </summary>
public record ApiProperty
{
	/// <summary>What a map's key row is called on the page. The builder names the row <c>&lt;string&gt;</c> internally.</summary>
	public const string MapKeyDisplayName = "property name*";

	/// <summary>What a map's key row says it is, and what a screen reader announces in place of the key, since a bare <c>*</c> can be skipped.</summary>
	public const string MapKeyKind = "additional property";

	public required string Name { get; init; }

	/// <summary>Whether this is the synthetic row that holds a map's value fields, not a field of the schema.</summary>
	public bool IsMapKey => Name == ApiPropertyPath.MapKeyMarker;

	/// <summary>The name the page shows: <see cref="Name"/>, except on a map's key row.</summary>
	public string DisplayName => DisplayNameOf(Name);

	/// <summary>The name the page shows for a row called <paramref name="name"/>.</summary>
	public static string DisplayNameOf(string name) => name == ApiPropertyPath.MapKeyMarker ? MapKeyDisplayName : name;

	public required string AnchorId { get; init; }

	/// <summary>Where the field sits in the body, such as <c>query.bool.must[].match</c>; null where paths are not shown.</summary>
	public string? JsonPath { get; init; }
	public string ChildrenId => NestedRowsId.Of(AnchorId);

	/// <summary>
	/// The hover tooltip: the JSON path, except on a top-level field, where it would only repeat the name. A map's key reads <c>*</c>,
	/// the JSONPath wildcard, in place of the <c>&lt;string&gt;</c> marker.
	/// </summary>
	public string? TooltipPath => JsonPath is { } path && path != Name ? ShownPath(path) : null;

	/// <summary>
	/// What the permalink announces: the JSON path where there is one, since the hover tooltip is out of keyboard reach.
	/// A map's key reads as <see cref="MapKeyKind"/> in place of the <c>&lt;string&gt;</c> marker.
	/// </summary>
	public string PermalinkLabel => JsonPath is { Length: > 0 } path ? WithMapKeysAs(path, MapKeyKind) : IsMapKey ? MapKeyKind : Name;

	/// <summary>
	/// The name's own tooltip, written only where the one tooltip.ts reads from the permalink label would be wrong: under a map,
	/// where the label says <see cref="MapKeyKind"/> and the tooltip <c>*</c>, and on a map's key row. Empty shows no tooltip.
	/// tooltip.ts shows the label after "Link to ", or nothing where that is the name itself.
	/// </summary>
	public string? NameTooltip => (PermalinkLabel == DisplayName ? null : PermalinkLabel) == TooltipPath ? null : TooltipPath ?? "";

	/// <summary>A JSON path as the page shows it: a map's key reads <c>*</c>, the JSONPath wildcard.</summary>
	public static string ShownPath(string path) => WithMapKeysAs(path, "*");

	/// <summary>
	/// <paramref name="path"/> with each map-key segment, and any <c>[]</c> after it, reading <paramref name="key"/>. Only a whole
	/// segment counts, so a field whose name merely contains the marker keeps its name.
	/// </summary>
	private static string WithMapKeysAs(string path, string key) =>
		string.Join('.', path.Split('.').Select(segment => MapKeyOr(segment, key)));

	private static string MapKeyOr(string segment, string key)
	{
		if (!segment.StartsWith(ApiPropertyPath.MapKeyMarker, StringComparison.Ordinal))
			return segment;

		var rest = segment[ApiPropertyPath.MapKeyMarker.Length..];
		return rest.Replace(ApiPropertyPath.ItemsMarker, "", StringComparison.Ordinal).Length == 0 ? key + rest : segment;
	}
	public required int Depth { get; init; }
	public required bool IsRequired { get; init; }

	/// <summary>For a path parameter that some routes leave out, the route to use without it; the row reads "optional".</summary>
	public string? OptionalRoute { get; init; }

	/// <summary>Whether a path parameter is optional, either because some routes leave it out or because it is not required; the row reads "optional".</summary>
	public bool IsOptionalPath { get; init; }

	/// <summary>Whether the value can be <c>null</c>; the type annotation leaves <c>null</c> out, so a badge says it.</summary>
	public bool IsNullable { get; init; }
	public required bool IsLast { get; init; }
	public required bool IsRecursive { get; init; }

	/// <summary>Whether the row is part of the request, in its body or its parameters, rather than a response or a type page.</summary>
	public required bool IsRequest { get; init; }

	public required TypeAnnotation Type { get; init; }

	/// <summary>Markdown-rendered description; empty when the schema has none.</summary>
	public required HtmlString DescriptionHtml { get; init; }
	public required string? DescriptionMarkdown { get; init; }
	public bool HasDescription => DescriptionHtml.Value is { Length: > 0 };

	public required bool ShowDeprecatedBadge { get; init; }
	public ApplicableToViewModel? Availability { get; init; }
	public ExternalDocLink? ExternalDocs { get; init; }
	public IReadOnlyList<ConstraintDisplay> Constraints { get; init; } = [];

	/// <summary>Key-value metadata attached to a field (for example Arrow field metadata), shown on a row below the header.</summary>
	public IReadOnlyList<KeyValuePair<string, string>> Metadata { get; init; } = [];
	public IReadOnlyList<string> EnumValues { get; init; } = [];

	/// <summary>An example that tells the reader more than the type does, as it should read; null when the row has none worth showing.</summary>
	public string? Example { get; init; }

	/// <summary>An object or array default too long for a chip, as one compact line; shown in a "Default:" row that wraps.</summary>
	public string? DefaultValue { get; init; }
	public UnionDisplay? Union { get; init; }

	/// <summary>Item type name for primitive arrays, rendered as an "Array of:" row.</summary>
	public string? ArrayItemTypeName { get; init; }

	public TypePageLink? TypeLink { get; init; }

	/// <summary>The earlier row whose fields or options this row repeats; set instead of listing them a second time.</summary>
	public RepeatedShape? Repeats { get; init; }

	/// <summary>Further schemas an <c>allOf</c> merges in; the row's type names only the first.</summary>
	public IReadOnlyList<TypePageLink> AlsoIncludes { get; init; } = [];

	/// <summary>Which of the object's fields it needs, when a <c>oneOf</c>/<c>anyOf</c> only lists <c>required</c> sets.</summary>
	public RequiredAlternatives? Requires { get; init; }

	/// <summary>
	/// The two shapes of an <c>X | X[]</c> row whose type does not say so and whose fields list <c>X</c>'s: the row reads
	/// "X or X[]", since nothing else tells the reader an array is accepted too.
	/// </summary>
	public SingleOrArray? SingleOrArray { get; init; }

	public required bool IsCollapsible { get; init; }
	public required bool DefaultExpanded { get; init; }
	public required int NestedCount { get; init; }

	public required ApiPropertyChildren Children { get; init; }
}

/// <summary>An ordered list of property rows; the model for <c>_PropertyList</c>.</summary>
public record ApiPropertyList(IReadOnlyList<ApiProperty> Items);

/// <summary>
/// How an <c>X | X[]</c> row names its two shapes: <c>Rescore</c> and <c>Rescore[]</c>. A map's array takes the
/// <c>[]</c> in front, <c>[] map string to X</c>, since <c>map string to X[]</c> would read as a map of arrays.
/// </summary>
public record SingleOrArray(string One, string Many);

/// <summary>A "Requires at least one of:" row; each option is a field, or fields joined by <c>+</c> that go together.</summary>
public record RequiredAlternatives(string Label, IReadOnlyList<string> Options);

/// <summary>A "Values:" row; long lists show the first few literals and fold the rest behind a toggle.</summary>
public record EnumValueList(IReadOnlyList<string> Values)
{
	private const int CollapseAbove = 20;
	private const int VisibleWhenCollapsed = 12;

	private bool Folds => Values.Count > CollapseAbove;
	public IReadOnlyList<string> Visible => Folds ? Values.Take(VisibleWhenCollapsed).ToArray() : Values;
	public IReadOnlyList<string> Folded => Folds ? Values.Skip(VisibleWhenCollapsed).ToArray() : [];
}
