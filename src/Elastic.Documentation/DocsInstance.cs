// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;

namespace Elastic.Documentation;

/// <summary>
/// An instance of an environment: one of several sites that build from the same <c>assembler.yml</c> environment and each
/// keep their own search index. The indexer, the API and the MCP server read the name from <see cref="Variable"/>.
/// </summary>
public static partial class DocsInstance
{
	public const string Variable = "DOCS_INSTANCE";

	public const string NameRule = "Use 1 to 40 lowercase letters, digits and hyphens, starting and ending with a letter or digit.";

	// The name is part of Elasticsearch index, alias, synonym set and ruleset names, which are lowercase. 40 characters keeps
	// the longest name far below the 255 byte limit of Elasticsearch.
	[GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,38}[a-z0-9])?$", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex Name();

	/// <summary>
	/// What the search resources of an instance are named after. The underscore keeps an instance out of the wildcard of its
	/// environment: the index template of <c>demo</c> matches <c>…-demo-*</c>, which <c>…-demo_pr-a-…</c> is not part of.
	/// </summary>
	public static string ResourceEnvironment(string environment, string? instance) =>
		instance is null ? environment : $"{environment}_{instance}";

	public static bool IsValidName(string name) => Name().IsMatch(name);

	/// <summary>The instance name in <paramref name="value"/>, or <c>null</c> when it names none. An invalid name throws: falling back would use the shared index of the environment.</summary>
	public static string? Parse(string? value)
	{
		var name = Normalize(value);
		return name is null || IsValidName(name) ? name : throw new ArgumentException(InvalidName(name));
	}

	/// <summary>The trimmed name, or <c>null</c> when <paramref name="value"/> names no instance.</summary>
	public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

	public static string InvalidName(string name) => $"{Variable} '{name}' is not a valid instance name. {NameRule}";
}
