// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using CsCheck;

namespace Elastic.Documentation.Testing.Worlds;

/// <summary>Generates <c>codex.yml</c> text: a title, a site prefix, an optional environment and canonical URL, and groups with distinct ids.</summary>
public static class CodexGen
{
	private static readonly string[] Titles =
	[
		"Elastic Internal Docs",
		"Security Docs",
		"café handbook",
		"A \"quoted\" title",
		"Title: with a colon"
	];
	private static readonly string[] Prefixes = ["/", "/internal", "/security/", "/a/b"];
	private static readonly string[] Environments = ["internal", "security", "staging"];
	private static readonly string[] GroupNames = ["Platform", "Search", "Observability", "Security", "café"];

	private static string Quote(string value) =>
		"\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

	/// <summary>A codex configuration that reads without findings.</summary>
	public static Gen<string> Configurations { get; } = Gen.Select(Gen.OneOf(Titles), Gen.OneOf(Prefixes), Gen.OneOf(
		Environments
	).Null(), Gen.Bool, Gen.Int[0, GroupNames.Length], (title, prefix, environment, canonical, groups) =>
	{
		var yaml = new StringBuilder();
		_ = yaml.Append("title: ").Append(Quote(title)).Append('\n');
		_ = yaml.Append("site_prefix: ").Append(Quote(prefix)).Append('\n');
		if (environment is not null)
			_ = yaml.Append("environment: ").Append(environment).Append('\n');
		if (canonical)
			_ = yaml.Append("canonical_base_url: https://codex.example.test\n");
		if (groups > 0)
		{
			_ = yaml.Append("groups:\n");
			for (var i = 0; i < groups; i++)
				_ = yaml.Append("  - id: group-").Append(i).Append("\n    name: ").Append(Quote(GroupNames[i])).Append('\n');
		}
		return yaml.ToString();
	});
}
