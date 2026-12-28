// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using Elastic.ApiExplorer.Infrastructure;

namespace Elastic.ApiExplorer.Components.PropertyTree;

/// <summary>Serializes a property tree to readable CommonMark.</summary>
public static class ApiPropertyMarkdown
{
	public static void WriteList(StringBuilder markdown, ApiPropertyList? properties, string apiBaseUrl, int depth = 0)
	{
		if (properties is null || properties.Items.Count == 0)
			return;

		foreach (var property in properties.Items)
			WriteProperty(markdown, property, apiBaseUrl, depth);
	}

	public static void WriteVariants(StringBuilder markdown, ApiUnionVariants? variants, string apiBaseUrl, int depth = 0)
	{
		if (variants is null || variants.Variants.Count == 0)
			return;

		if (variants.Label is { Length: > 0 } unionLabel)
			_ = markdown.AppendLine(Indent(depth) + unionLabel);

		foreach (var variant in variants.Variants)
		{
			var name = variant.PageUrl is { Length: > 0 } pageUrl
				? ApiCommonMark.TextLink(variant.DisplayName, pageUrl)
				: ApiCommonMark.Text(variant.DisplayName);
			var label = variant.IsArrayVariant ? $"[]{name}" : name;
			_ = markdown.Append(Indent(depth));
			_ = markdown.Append("- **");
			_ = markdown.Append(label);
			_ = markdown.Append("**");
			if (variant.DiscriminatorLabel is { Length: > 0 } discriminatorLabel)
				_ = markdown.Append($" ({ApiCommonMark.CodeSpan(discriminatorLabel)})");
			_ = markdown.AppendLine();
			WriteNestedLine(markdown, depth, ApiMarkdown.Prepare(variant.DescriptionMarkdown, apiBaseUrl));
			if (variant.Properties is not null)
				WriteList(markdown, variant.Properties, apiBaseUrl, depth + 1);
			WriteVariants(markdown, variant.Variants, apiBaseUrl, depth + 1);
		}
	}

	public static void WriteType(StringBuilder markdown, TypeAnnotation? type)
	{
		if (type is null || string.IsNullOrEmpty(type.Text))
			return;

		_ = markdown.AppendLine($"Type: {ApiCommonMark.CodeSpan(type.Text)}");
		_ = markdown.AppendLine();
	}

	private static void WriteProperty(StringBuilder markdown, ApiProperty property, string apiBaseUrl, int depth)
	{
		_ = markdown.Append(Indent(depth));
		// Empty backticks are not a code span, so an empty name (Arrow allows one) reads as an empty string.
		_ = markdown.Append($"- {(property.Name.Length == 0 ? "`\"\"`" : ApiCommonMark.CodeSpan(property.Name))}");
		var summary = FormatTypeSummary(property);
		if (!string.IsNullOrEmpty(summary))
		{
			_ = markdown.Append(" (");
			// A backtick in a type (an unfamiliar Arrow type keeps its parameters) would open a code span that swallows the lines after it.
			_ = markdown.Append(summary.Replace("`", "\\`", StringComparison.Ordinal));
			_ = markdown.Append(')');
		}

		if (property.OptionalRoute is { } routeWithout)
			_ = markdown.Append($" — optional, leave it out to use {ApiCommonMark.CodeSpan(routeWithout)}");
		else if (property.IsRequest)
			_ = markdown.Append(property.IsRequired ? " — required" : " — optional");
		if (property.IsNullable)
			_ = markdown.Append(" — nullable");
		if (property.ShowDeprecatedBadge)
			_ = markdown.Append(" — deprecated");
		if (property.IsRecursive)
			_ = markdown.Append(" — recursive");
		_ = markdown.AppendLine();

		WriteNestedLine(markdown, depth, ApiMarkdown.Prepare(property.DescriptionMarkdown, apiBaseUrl));
		WriteArrayItemType(markdown, property, depth);
		WriteEnumOrUnion(markdown, property, depth);
		if (property.Repeats is { } repeated)
			WriteNestedLine(
				markdown,
				depth,
				$"{repeated.Label} {ApiCommonMark.CodeSpan(repeated.Name)}" +
					(repeated.Owner is { Length: > 0 } owner ? $" in {ApiCommonMark.CodeSpan(owner)}" : "")
			);
		if (property.TypeLink is { Url: { Length: > 0 } url })
			WriteNestedLine(markdown, depth, $"See {ApiCommonMark.TextLink(property.TypeLink.TypeName, url)}");

		WriteAlsoIncludes(markdown, property, depth);

		if (property.Requires is { } requires)
			WriteNestedLine(markdown, depth, Format(requires));

		if (property.SingleOrArray is { } shapes)
			WriteNestedLine(markdown, depth, $"{ApiCommonMark.CodeSpan(shapes.One)} or {ApiCommonMark.CodeSpan(shapes.Many)}");

		WriteChildren(markdown, property, apiBaseUrl, depth);
	}

	private static void WriteAlsoIncludes(StringBuilder markdown, ApiProperty property, int depth)
	{
		if (property.AlsoIncludes.Count == 0)
			return;

		var names = property.AlsoIncludes.Select(
			t => t.Url is { Length: > 0 } url ? ApiCommonMark.TextLink(t.TypeName, url) : ApiCommonMark.CodeSpan(t.TypeName)
		);
		WriteNestedLine(markdown, depth, "Also includes: " + string.Join(", ", names));
	}

	private static void WriteArrayItemType(StringBuilder markdown, ApiProperty property, int depth)
	{
		if (property.ArrayItemTypeName is { Length: > 0 })
			WriteNestedLine(markdown, depth, $"Array of: {ApiCommonMark.CodeSpan(property.ArrayItemTypeName)}");
	}

	private static void WriteEnumOrUnion(StringBuilder markdown, ApiProperty property, int depth)
	{
		WriteValues(markdown, property.EnumValues, depth);
		if (property.Example is { } example)
			WriteNestedLine(markdown, depth, $"Example: {ApiCommonMark.CodeSpan(example)}");
		if (property.DefaultValue is { } defaultValue)
			WriteNestedLine(markdown, depth, $"Default: {ApiCommonMark.CodeSpan(defaultValue)}");

		if (property.Union is null || property.Repeats is not null)
			return;

		switch (property.Union.Kind)
		{
			case UnionDisplayKind.Badges when property.Union.Badges.Count > 0:
				WriteNestedLine(
					markdown,
					depth,
					$"{property.Union.Label} " + string.Join(
						" or ",
						property.Union.Badges.Select(b => ApiCommonMark.Link(ApiCommonMark.CodeSpan(b.Text), b.Url))
					) + (property.Union.MoreOptions is { } more ? $" {more}" : "")
				);
				break;
		}
	}

	private static void WriteChildren(StringBuilder markdown, ApiProperty property, string apiBaseUrl, int depth)
	{
		switch (property.Children.Kind)
		{
			case ChildKind.PropertyList:
			case ChildKind.UnionVariants:
				WriteList(markdown, property.Children.Properties, apiBaseUrl, depth + 1);
				WriteVariants(markdown, property.Children.Variants, apiBaseUrl, depth + 1);
				break;
			case ChildKind.Dictionary when property.Children.Dictionary is { } dictionary:
				WriteNestedLine(markdown, depth, $"Map values ({dictionary.ValueType.Text})");
				WriteValues(markdown, dictionary.EnumValues, depth + 1);
				WriteList(markdown, dictionary.Properties, apiBaseUrl, depth + 1);
				WriteVariants(markdown, dictionary.Variants, apiBaseUrl, depth + 1);
				break;
		}
	}

	private static void WriteValues(StringBuilder markdown, IReadOnlyList<string> values, int depth)
	{
		if (values.Count > 0)
			WriteNestedLine(markdown, depth, "Values: " + string.Join(", ", values.Select(ApiCommonMark.CodeSpan)));
	}

	/// <summary>A "Requires at least one of: `a` or `b`" line, for a property row or the root of a body.</summary>
	public static string Format(RequiredAlternatives requires) =>
		$"{requires.Label} " + string.Join(" or ", requires.Options.Select(ApiCommonMark.CodeSpan));

	private static string FormatTypeSummary(ApiProperty property)
	{
		var type = property.Type.Text.Trim();
		if (property.Metadata.Count == 0)
			return type;

		var metadata = string.Join(
			" · ",
			property.Metadata.Select(entry => $"{entry.Key}: {(entry.Value.Length == 0 ? "\"\"" : entry.Value)}")
		);
		return string.IsNullOrEmpty(type) ? metadata : $"{type} · {metadata}";
	}

	private static void WriteNestedLine(StringBuilder markdown, int depth, string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return;

		_ = markdown.Append(Indent(depth + 1));
		_ = markdown.AppendLine(text.TrimEnd());
	}

	private static string Indent(int depth) => new(' ', depth * 2);
}
