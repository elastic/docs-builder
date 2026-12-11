// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Reflection;
using System.Text;
using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.ReleaseNotes;
using Nullean.Snapshots;

namespace Elastic.Changelog.Tests.Bundling;

public class PullRequestReferenceCharacterizationTests
{
	private static readonly string?[] Inputs =
	[
		"123",
		"#123",
		" 123 ",
		"0",
		"-5",
		"+7",
		"007",
		"99999999999",
		"",
		"elastic/kibana#123",
		"elastic/kibana #123",
		" elastic/kibana#123 ",
		"Elastic/Kibana#123",
		"elastic/kibana#",
		"#",
		"a#b",
		"foo#12",
		"a/b/c#12",
		"/b#12",
		"a/#12",
		"a/ #12",
		"x#1#2",
		"https://github.com/elastic/kibana/pull/123",
		"http://github.com/elastic/kibana/pull/123",
		"HTTPS://GITHUB.COM/Elastic/Kibana/pull/123",
		"https://github.com/elastic/kibana/pull/123/",
		"https://github.com/elastic/kibana/pull/123/files",
		"https://github.com/elastic/kibana/pull/123#issuecomment-1",
		"https://github.com/elastic/kibana/pull/123?x=1",
		"https://github.com/elastic/kibana/pulls/123",
		"https://github.com/elastic/kibana/issues/123",
		"https://github.com/elastic/kibana",
		"https://github.com/",
		"https://github.com/elastic/kibana/pull/abc",
		"https://github.com/elastic/kibana/pull/",
		"  https://github.com/elastic/kibana/pull/123  ",
		"https://www.github.com/elastic/kibana/pull/123",
		"https://github.com/a b/kibana/pull/123",
		"https://github.com/%20/kibana/pull/123",
		"FOO#12",
		"Https://Github.com/Elastic/Kibana/Pulls/1",
		"ABC"
	];

	private static readonly (string? Owner, string? Repo)[] Defaults =
	[
		(null, null),
		("elastic", "kibana"),
		("Elastic", "Kibana"),
		(" ", "kibana"),
		("elastic", "")
	];

	private static string Safe(Func<string> f)
	{
		try
		{
			return f();
		}
		catch (Exception ex)
		{
			return "THROWS " + ex.GetType().Name;
		}
	}

	[Test]
	public void ParsersAgreeAndDifferExactlyAsBefore()
	{
		var parsePrUrl = typeof(GitHubPrService).GetMethod("ParsePrUrl", BindingFlags.NonPublic | BindingFlags.Static)!;
		var sb = new StringBuilder();
		foreach (var (owner, repo) in Defaults)
		{
			_ = sb.AppendLine(CultureInfo.InvariantCulture, $"## defaults owner={owner ?? "null"} repo={repo ?? "null"}");
			foreach (var input in Inputs)
			{
				var i = input!;
				var extract = Safe(
					() => ChangelogTextUtilities.ExtractPrNumber(i, owner, repo)?.ToString(CultureInfo.InvariantCulture) ?? "null"
				);
				var parse = Safe(() =>
				{
					try
					{
						var t = parsePrUrl.Invoke(null, [i, owner, repo])!;
						var f = t.GetType().GetFields();
						return $"({f[0].GetValue(t) ?? "null"}, {f[1].GetValue(t) ?? "null"}, {f[2].GetValue(t) ?? "null"})";
					}
					catch (TargetInvocationException tie)
					{
						return "THROWS " + tie.InnerException!.GetType().Name;
					}
				});
				var normalize = Safe(() => PullRequestReference.Parse(i, owner, repo).ComparisonKey);
				_ = sb.AppendLine(
					CultureInfo.InvariantCulture,
					$"{i.Replace("\"", "\\\"")}|extract={extract}|parse={parse}|normalize={normalize}"
				);
			}
		}

		_ = sb.ToString().Should().MatchSnapshot();
	}
}
