// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;

namespace Elastic.Documentation.Search.Queries;

/// <summary>
/// The boosts of the lexical query that the typeahead sends, and the docs-wide search when its results are not ordered by relevance.
/// The defaults are the constants of <see cref="LexicalWeights"/>, so a query built with <see cref="Default"/> is the one the product
/// sends. A tool such as judy sets them per request to try other values; the product never does.
/// </summary>
public sealed record NavigationWeights
{
	public static NavigationWeights Default { get; } = new();

	public float TitlePrefix { get; init; } = LexicalWeights.TitlePrefix;
	public float BodyBestFields { get; init; } = LexicalWeights.BodyBestFields;
	public float UrlMatch { get; init; } = LexicalWeights.UrlMatch;
	public float PhraseInBody { get; init; } = LexicalWeights.PhraseInBody;
	public float Endpoint { get; init; } = LexicalWeights.Endpoint;
	public float NavigationDepth { get; init; } = LexicalWeights.NavigationDepth;
	public float NavigationTableOfContents { get; init; } = LexicalWeights.NavigationTableOfContents;
	public float SectionReference { get; init; } = LexicalWeights.SectionReference;
	public float SectionGettingStarted { get; init; } = LexicalWeights.SectionGettingStarted;

	/// <summary>The names a tool may set, as the parameter names a judy target passes.</summary>
	public static IReadOnlyList<string> Names { get; } =
	[
		"title_prefix",
		"body_best_fields",
		"url_match",
		"phrase_in_body",
		"endpoint",
		"navigation_depth",
		"navigation_toc",
		"section_reference",
		"section_getting_started"
	];

	/// <summary>Applies named values to the defaults. An unknown name or a value that is not a non-negative number throws, so a typo shows.</summary>
	/// <exception cref="ArgumentException">A name is not one of <see cref="Names"/>, or a value is not a number of at least zero.</exception>
	public static NavigationWeights From(IEnumerable<KeyValuePair<string, string>> values)
	{
		var weights = Default;
		foreach (var (name, text) in values)
		{
			if (
				!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
				|| value < 0
				|| float.IsInfinity(value)
			)
				throw new ArgumentException($"'{text}' is not a number of at least zero, for {name}.", nameof(values));
			weights = name switch
			{
				"title_prefix" => weights with { TitlePrefix = value },
				"body_best_fields" => weights with { BodyBestFields = value },
				"url_match" => weights with { UrlMatch = value },
				"phrase_in_body" => weights with { PhraseInBody = value },
				"endpoint" => weights with { Endpoint = value },
				"navigation_depth" => weights with { NavigationDepth = value },
				"navigation_toc" => weights with { NavigationTableOfContents = value },
				"section_reference" => weights with { SectionReference = value },
				"section_getting_started" => weights with { SectionGettingStarted = value },
				_ =>
					throw new ArgumentException(
						$"'{name}' is not a navigation weight. They are: {string.Join(", ", Names)}.",
						nameof(values)
					)
			};
		}

		return weights;
	}
}
