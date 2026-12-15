// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;

namespace Elastic.Documentation.Search.Queries;

/// <summary>
/// The weight of each role a word of an API lookup can play, and of the API field and lift queries of the typeahead. The defaults are the
/// constants of <see cref="ApiLookupWeights"/>, so a lookup built with <see cref="Default"/> is the one the product sends. A tool such as
/// judy sets them per request to try other values; the product never does.
/// <para>
/// The order between the weights matters more than the values. <see cref="Validate"/> checks every order that the comments of
/// <see cref="ApiLookupWeights"/> state, and <see cref="From"/> refuses a set that breaks one.
/// </para>
/// </summary>
public sealed record ApiWeights
{
	public static ApiWeights Default { get; } = new();

	public float EndpointKey { get; init; } = ApiLookupWeights.EndpointKey;
	public float NamespaceKey { get; init; } = ApiLookupWeights.NamespaceKey;
	public float EndpointCompletion { get; init; } = ApiLookupWeights.EndpointCompletion;
	public float NamespaceCompletion { get; init; } = ApiLookupWeights.NamespaceCompletion;
	public float OperationWord { get; init; } = ApiLookupWeights.OperationWord;
	public float OperationWordPrefix { get; init; } = ApiLookupWeights.OperationWordPrefix;
	public float OperationWordTypo { get; init; } = ApiLookupWeights.OperationWordTypo;
	public float GroupWord { get; init; } = ApiLookupWeights.GroupWord;
	public float TitleWord { get; init; } = ApiLookupWeights.TitleWord;
	public float FieldName { get; init; } = ApiLookupWeights.FieldName;
	public float FieldNamePrefix { get; init; } = ApiLookupWeights.FieldNamePrefix;
	public float FieldWord { get; init; } = ApiLookupWeights.FieldWord;
	public float ChildOption { get; init; } = ApiLookupWeights.ChildOption;
	public float Method { get; init; } = ApiLookupWeights.Method;
	public float BodyWord { get; init; } = ApiLookupWeights.BodyWord;
	public float WholeTitle { get; init; } = ApiLookupWeights.WholeTitle;
	public float TitleNamed { get; init; } = ApiLookupWeights.TitleNamed;
	public float TitleNamedTypo { get; init; } = ApiLookupWeights.TitleNamedTypo;
	public float ListsChildren { get; init; } = ApiLookupWeights.ListsChildren;
	public float Specificity { get; init; } = ApiLookupWeights.Specificity;
	public float NotDeprecated { get; init; } = ApiLookupWeights.NotDeprecated;
	public float LandingName { get; init; } = ApiLookupWeights.LandingName;
	public float SameApi { get; init; } = ApiLookupWeights.SameApi;

	/// <summary>The rest of a field name once <see cref="FieldWord"/> is counted, so the words of an identifier add up to <see cref="FieldName"/>.</summary>
	public float FieldSeveralWords => FieldName - FieldWord;

	/// <summary>The names a tool may set, as the parameter names a judy target passes.</summary>
	public static IReadOnlyList<string> Names { get; } =
	[
		"endpoint_key",
		"namespace_key",
		"endpoint_completion",
		"namespace_completion",
		"operation_word",
		"operation_word_prefix",
		"operation_word_typo",
		"group_word",
		"title_word",
		"field_name",
		"field_name_prefix",
		"field_word",
		"child_option",
		"method",
		"body_word",
		"whole_title",
		"title_named",
		"title_named_typo",
		"lists_children",
		"specificity",
		"not_deprecated",
		"landing_name",
		"same_api"
	];

	/// <summary>
	/// The orders that must hold, each as the comments of <see cref="ApiLookupWeights"/> state it, with the reason in short. Lists the ones
	/// this set of weights breaks; empty when it keeps them all.
	/// </summary>
	public IReadOnlyList<string> Validate()
	{
		var broken = new List<string>();

		void Above(bool holds, string rule)
		{
			if (!holds)
				broken.Add(rule);
		}

		Above(
			EndpointKey + FieldName > WholeTitle + OperationWord + TitleWord,
			"endpoint_key + field_name must beat whole_title + operation_word + title_word, so `search knn` keeps `search` above `knn-eval`"
		);
		Above(OperationWord > GroupWord, "operation_word must beat group_word, so `cluster-get-settings` precedes `nodes-info`");
		Above(OperationWord > FieldName, "operation_word must beat field_name, so `cluster health` is `cluster-health`, not `cat-health`");
		Above(
			EndpointKey > NamespaceKey,
			"endpoint_key must beat namespace_key, so a bare `search` keeps `_search` above `_search/scroll`"
		);
		Above(
			NamespaceKey + OperationWord > EndpointKey + GroupWord,
			"namespace_key + operation_word must beat endpoint_key + group_word, so `snapshot restore` is `snapshot-restore`"
		);
		Above(NamespaceKey > EndpointCompletion, "namespace_key must beat endpoint_completion, so a complete typed route keeps its list");
		Above(
			EndpointCompletion > NamespaceCompletion,
			"endpoint_completion must beat namespace_completion, so `/_sear` keeps `search` above `scroll`"
		);
		Above(FieldNamePrefix > FieldWord && FieldWord > ChildOption, "field_word must sit between field_name_prefix and child_option");
		Above(ChildOption < FieldNamePrefix && ChildOption < FieldName, "child_option must score below every name match");
		Above(FieldWord < FieldName, "field_word must stay below field_name, so the words of an identifier add up to it");
		Above(
			OperationWordPrefix < OperationWord,
			"operation_word_prefix must sit below operation_word, so a word typed whole beats one that only starts another"
		);
		Above(
			OperationWordTypo < OperationWord && OperationWordTypo > GroupWord && OperationWordTypo > TitleWord && OperationWordTypo >
				FieldName,
			"operation_word_typo must sit between operation_word and the one-point roles (group_word, title_word, field_name)"
		);
		Above(
			TitleNamedTypo < TitleNamed && TitleNamedTypo < EndpointKey && TitleNamedTypo < NamespaceKey && TitleNamedTypo <
				EndpointCompletion && TitleNamedTypo < NamespaceCompletion,
			"title_named_typo must sit below title_named and below every endpoint key, so it only breaks ties"
		);
		Above(
			NotDeprecated > Method && NotDeprecated > Specificity && NotDeprecated > ListsChildren && NotDeprecated >
				SameApi && NotDeprecated > FieldWord && NotDeprecated > ChildOption,
			"not_deprecated must sit above every tie-break (method, specificity, lists_children, same_api), field_word and child_option"
		);
		Above(NotDeprecated == FieldNamePrefix, "not_deprecated must be level with field_name_prefix");
		Above(
			SameApi < WholeTitle && SameApi < EndpointKey,
			"same_api must sit below whole_title and endpoint_key, so a better match from another API still wins"
		);
		Above(
			LandingName > EndpointKey + WholeTitle,
			"landing_name must sit far above the best an operation reaches (endpoint_key + whole_title)"
		);
		return broken;
	}

	/// <summary>The names listed are the ones <see cref="Names"/> has. Applies named values to the defaults.</summary>
	/// <exception cref="ArgumentException">A name is not one of <see cref="Names"/>, a value is not a number of at least zero, or the result breaks an order <see cref="Validate"/> checks.</exception>
	public static ApiWeights From(IEnumerable<KeyValuePair<string, string>> values)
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
				"endpoint_key" => weights with { EndpointKey = value },
				"namespace_key" => weights with { NamespaceKey = value },
				"endpoint_completion" => weights with { EndpointCompletion = value },
				"namespace_completion" => weights with { NamespaceCompletion = value },
				"operation_word" => weights with { OperationWord = value },
				"operation_word_prefix" => weights with { OperationWordPrefix = value },
				"operation_word_typo" => weights with { OperationWordTypo = value },
				"group_word" => weights with { GroupWord = value },
				"title_word" => weights with { TitleWord = value },
				"field_name" => weights with { FieldName = value },
				"field_name_prefix" => weights with { FieldNamePrefix = value },
				"field_word" => weights with { FieldWord = value },
				"child_option" => weights with { ChildOption = value },
				"method" => weights with { Method = value },
				"body_word" => weights with { BodyWord = value },
				"whole_title" => weights with { WholeTitle = value },
				"title_named" => weights with { TitleNamed = value },
				"title_named_typo" => weights with { TitleNamedTypo = value },
				"lists_children" => weights with { ListsChildren = value },
				"specificity" => weights with { Specificity = value },
				"not_deprecated" => weights with { NotDeprecated = value },
				"landing_name" => weights with { LandingName = value },
				"same_api" => weights with { SameApi = value },
				_ => throw new ArgumentException($"'{name}' is not an api weight. They are: {string.Join(", ", Names)}.", nameof(values))
			};
		}

		var broken = weights.Validate();
		if (broken.Count > 0)
			throw new ArgumentException(
				"These weights break the order the api lookup depends on: " + string.Join("; ", broken) + ".",
				nameof(values)
			);
		return weights;
	}
}
