// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;

#pragma warning disable IDE0130 // 'Query' subfolder would shadow the ES client's Query type
namespace Elastic.Documentation.Search;

/// <summary>Tells a question or a sentence apart from the start of a page title, so the search box can pick the query that fits.</summary>
public static partial class QueryShape
{
	/// <summary>
	/// From this many words on, the fused search ranks a query better than the typeahead on the judged sets of the prod index: a
	/// four-word title or keyword query is first for 92%, against 85%. At one and two words the typeahead wins, 58% against 44% and
	/// 76% against 71%. Three words is ahead by less and moves more queries down.
	/// </summary>
	public const int SentenceWords = 4;

	/// <summary>
	/// A query that starts with a question word, ends with a question mark, or has <see cref="SentenceWords"/> words or more.
	/// The question word needs a word after it, so "can" and "Canvas" stay a title being typed.
	/// </summary>
	public static bool ReadsAsASentence(string query)
	{
		var trimmed = query.Trim();
		return trimmed.EndsWith('?')
			|| QuestionStart().IsMatch(trimmed)
			|| trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length >= SentenceWords;
	}

	[GeneratedRegex(@"^(how|why|what|when|where|which|who|whose|can|could|should|would|will|is|are|was|were|do|does|did)\s", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex QuestionStart();
}
