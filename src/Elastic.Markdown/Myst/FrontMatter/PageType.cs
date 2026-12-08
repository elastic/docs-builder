// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Suggestions;
using SharpYaml;
using SharpYaml.Serialization;

namespace Elastic.Markdown.Myst.FrontMatter;

/// <summary>
/// The content type of a page, set with the <c>type</c> frontmatter key.
/// </summary>
public enum PageType
{
	Overview,
	HowTo,
	Tutorial,
	Troubleshooting,
	Reference,
	Mixed
}

public static class PageTypes
{
	private static readonly (string Name, PageType Type)[] Known =
	[
		("overview", PageType.Overview),
		("how-to", PageType.HowTo),
		("tutorial", PageType.Tutorial),
		("troubleshooting", PageType.Troubleshooting),
		("reference", PageType.Reference),
		("mixed", PageType.Mixed)
	];

	public static IReadOnlyList<string> Names { get; } = Known.Select(k => k.Name).ToArray();

	public static bool TryParse(string? value, out PageType type)
	{
		foreach (var (name, known) in Known)
		{
			if (name != value)
				continue;
			type = known;
			return true;
		}
		type = default;
		return false;
	}

	public static string ToName(PageType type) =>
		Known.FirstOrDefault(k => k.Type == type).Name ?? throw new ArgumentOutOfRangeException(nameof(type), type, null);
}

/// <summary>
/// Converts <see cref="PageType"/> using its hyphenated names. Any other value is an error, so a typo
/// fails the build like an unknown <c>products</c> id does.
/// </summary>
public class PageTypeConverter : YamlConverter<PageType>
{
	public override PageType Read(YamlReader reader)
	{
		var value = reader.GetScalarValue();
		var start = reader.Start;
		var end = reader.End;
		_ = reader.Read();

		if (PageTypes.TryParse(value, out var type))
			return type;

		var suggestion = new Suggestion(new HashSet<string>(PageTypes.Names), value ?? string.Empty).GetSuggestionQuestion();
		var message = $"Invalid type '{value}'. Expected one of: {string.Join(", ", PageTypes.Names)}.";
		throw new YamlException(reader.SourceName, start, end, string.IsNullOrEmpty(suggestion) ? message : $"{message} {suggestion}");
	}

	public override void Write(YamlWriter writer, PageType value) => writer.WriteScalar(PageTypes.ToName(value));
}
