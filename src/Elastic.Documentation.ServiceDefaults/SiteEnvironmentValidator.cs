// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.ServiceDefaults;

/// <summary>
/// Resolves the environment of the main documentation site. The environment names the search index and the query
/// ruleset, so it has to match the environment that the assembler indexed (<c>assembler index --environment</c>).
/// Accepts any name made of lowercase letters, digits and hyphens (for example <c>prod</c> or <c>demo</c>), so a new
/// environment needs no code change. An empty or malformed value falls back to <c>dev</c>.
/// </summary>
internal sealed class SiteEnvironmentValidator : IEnvironmentValidator
{
	public string Resolve(string? rawEnvironment)
	{
		var env = rawEnvironment?.Trim().ToLowerInvariant();
		return !string.IsNullOrEmpty(env) && env.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? env : "dev";
	}
}
