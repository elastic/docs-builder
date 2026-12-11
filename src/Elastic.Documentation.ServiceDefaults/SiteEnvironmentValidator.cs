// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.ServiceDefaults;

/// <summary>
/// Resolves the environment of the main documentation site. The environment names the search index and the query
/// ruleset, so it has to match the environment that the assembler indexed (<c>assembler index --environment</c>).
/// The environments are a fixed set. A site that needs its own index is an instance of one of them
/// (<see cref="DocsInstance.Variable"/>), not a new environment. Any other value falls back to <c>dev</c>.
/// </summary>
internal sealed class SiteEnvironmentValidator : IEnvironmentValidator
{
	// demo stays for the previews that already run with it
	private static readonly string[] Allowed = ["dev", "edge", "staging", "prod", "preview", "demo"];

	public string Resolve(string? rawEnvironment)
	{
		var env = rawEnvironment?.Trim().ToLowerInvariant();
		return env is not null && Allowed.Contains(env) ? env : "dev";
	}
}
