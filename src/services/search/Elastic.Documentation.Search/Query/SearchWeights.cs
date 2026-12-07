// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;

#pragma warning disable IDE0130 // 'Query' subfolder would shadow the ES client's Query type
namespace Elastic.Documentation.Search;

/// <summary>
/// The numbers of the hybrid docs-wide search that can be tuned: the weight of each fused child, the tie breaker and the boost of the
/// title among the lexical fields. The defaults are the constants of <see cref="DocsSearchWeights"/>, so a search built with
/// <see cref="Default"/> is the search the product sends. A tool such as judy sets them per request to try other values; the product
/// never does.
/// </summary>
public sealed record SearchWeights
{
	public static SearchWeights Default { get; } = new();

	public float Lexical { get; init; } = DocsSearchWeights.Lexical;
	public float TitleSemantic { get; init; } = DocsSearchWeights.TitleSemantic;
	public float SummarySemantic { get; init; } = DocsSearchWeights.SummarySemantic;
	public float ExactTitle { get; init; } = DocsSearchWeights.ExactTitle;
	public float TitlePrefix { get; init; } = DocsSearchWeights.TitlePrefix;
	public float TitleTypo { get; init; } = DocsSearchWeights.TitleTypo;
	public double TieBreaker { get; init; } = DocsSearchWeights.TieBreaker;

	/// <summary>The boost of the title among the lexical fields. The other fields keep theirs.</summary>
	public double TitleBoost { get; init; } = DocsSearchWeights.TitleBoost;

	/// <summary>The names a tool may set, as the parameter names a judy target passes.</summary>
	public static IReadOnlyList<string> Names { get; } =
	[
		"lexical",
		"title_semantic",
		"summary_semantic",
		"exact_title",
		"title_prefix",
		"title_typo",
		"tie_breaker",
		"title_boost"
	];

	/// <summary>The lexical fields with their boosts. At the default title boost this is <see cref="DocsSearchWeights.LexicalFields"/>.</summary>
	public string[] LexicalFields =>
		[
			QueryFieldNames.Title + "^" + TitleBoost.ToString("0.###", CultureInfo.InvariantCulture),
			.. DocsSearchWeights.LexicalFields.Skip(1)
		];

	/// <summary>Applies named values to the defaults. An unknown name or a value that is not a non-negative number throws, so a typo shows.</summary>
	/// <exception cref="ArgumentException">A name is not one of <see cref="Names"/>, or a value is not a number of at least zero.</exception>
	public static SearchWeights From(IEnumerable<KeyValuePair<string, string>> values)
	{
		var weights = Default;
		foreach (var (name, text) in values)
		{
			if (
				!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
				|| value < 0
				|| double.IsInfinity(value)
			)
				throw new ArgumentException($"'{text}' is not a number of at least zero, for {name}.", nameof(values));
			weights = name switch
			{
				"lexical" => weights with { Lexical = (float)value },
				"title_semantic" => weights with { TitleSemantic = (float)value },
				"summary_semantic" => weights with { SummarySemantic = (float)value },
				"exact_title" => weights with { ExactTitle = (float)value },
				"title_prefix" => weights with { TitlePrefix = (float)value },
				"title_typo" => weights with { TitleTypo = (float)value },
				"tie_breaker" => weights with { TieBreaker = value },
				"title_boost" => weights with { TitleBoost = value },
				_ => throw new ArgumentException($"'{name}' is not a search weight. They are: {string.Join(", ", Names)}.", nameof(values))
			};
		}

		return weights;
	}
}
