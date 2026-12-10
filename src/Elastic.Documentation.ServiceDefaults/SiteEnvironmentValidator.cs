// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.ServiceDefaults;

/// <summary>
/// Validates the deployment environment for the main documentation site.
/// Accepts <c>dev</c>, <c>edge</c>, <c>staging</c>, <c>prod</c>, and <c>demo</c>; falls back to <c>dev</c>.
/// The environment names the search index and the query ruleset, so it has to match the environment the assembler indexed.
/// </summary>
internal sealed class SiteEnvironmentValidator : IEnvironmentValidator
{
	private static readonly string[] Allowed = ["dev", "edge", "staging", "prod", "demo"];

	public string Resolve(string? rawEnvironment)
	{
		var env = rawEnvironment?.Trim().ToLowerInvariant();
		return env is not null && Allowed.Contains(env) ? env : "dev";
	}
}
