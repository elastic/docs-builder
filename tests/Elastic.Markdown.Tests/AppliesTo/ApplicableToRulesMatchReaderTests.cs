// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Catalog;
using Elastic.Markdown.Myst;

namespace Elastic.Markdown.Tests.AppliesTo;

/// <summary>The YAML reader reports a few checks while it reads; the model's rules say the same sentences, the same number of times, about a block that was built.</summary>
public class ApplicableToRulesMatchReaderTests
{
	private static readonly ProductCatalog Products = TestHelpers.CreateConfigurationContext(new MockFileSystem()).Catalog.Products;

	[Test]
	[Arguments("stack: beta =9.0, beta =9.1")]
	[Arguments("stack: ga 9.5-9.1")]
	[Arguments("stack: beta 9.0-9.3, ga 9.2-9.5")]
	[Arguments("stack: beta 9.0.1+, ga 9.1.1+")]
	[Arguments("deployment:\n  ess: ga 9.0")]
	[Arguments("serverless:\n  security: ga 9.0")]
	[Arguments("serverless: ga 9.0")]
	[Arguments("cloud: ga 9.0")]
	[Arguments("deployment: beta =9.0, beta =9.1")]
	[Arguments("stack: beta 9.0, beta =100001.0")]
	public void Read_ProblemsTheRulesCover_AreWordedAsTheRulesWordThem(string yaml)
	{
		var read = YamlSerialization.Deserialize<ApplicableTo>(yaml, Products);

		var reported = read.Diagnostics!.Select(d => d.Item2).ToList();
		var byRules = ApplicableTo.Constraints.Validate(read).Select(v => v.Message).ToList();

		reported.Should().NotBeEmpty();
		byRules.Should().BeEquivalentTo(reported);
	}

	private static readonly string[] Lifecycles = ["beta", "ga", "deprecated"];

	private static readonly string[] Versions =
	[
		"",
		"9.0",
		"9.0+",
		"=9.1",
		"9.0-9.3",
		"9.5-9.1",
		"9.2+",
		"9.3-9.5",
		"100000.0",
		"=100001.0",
		"100000.0-100002.0",
		"99999.0",
		"=99999.5"
	];

	private static readonly string[] Items = [.. Lifecycles.SelectMany(l => Versions.Select(v => v.Length == 0 ? l : $"{l} {v}"))];

	/// <summary>
	/// The shapes of a block: one per key of <see cref="ApplicabilityKeys.All"/> (so a key added to the table is covered at once), the shorthands, every pair of
	/// neighbouring keys of a group, and stack with cloud.
	/// </summary>
	private static IEnumerable<string> Shapes()
	{
		foreach (var key in ApplicabilityKeys.All)
			yield return ApplicabilityKeyReadersTests.Yaml(key, "{0}");
		yield return "serverless: {0}";
		yield return "deployment: {0}";
		yield return "stack: ga 9.0\ncloud: {0}";
		foreach (var group in ApplicabilityKeys
			.All
			.GroupBy(k => k.Group)
			.Where(g => g.Key is ApplicabilityKeys.Deployment or ApplicabilityKeys.Serverless))
		{
			foreach (var (a, b) in group.Zip(group.Skip(1)))
				yield return $"{group.Key}:\n  {a.Key}: {{0}}\n  {b.Key}: {{0}}";
		}
		yield return "product:\n  ecctl: {0}\n  apm_agent_java: {0}";
	}

	/// <summary>Every authored shape the rules cover: one item, and every pair of items, under each way of writing a key, shorthands included.</summary>
	private static IEnumerable<string> AuthoredBlocks()
	{
		var values = Items.Concat(from a in Items
								  from b in Items
								  select $"{a}, {b}").ToList();
		foreach (var shape in Shapes())
		{
			foreach (var value in values)
				yield return string.Format(System.Globalization.CultureInfo.InvariantCulture, shape, value);
		}
	}

	/// <summary>
	/// The model's rules and the reader give the same verdict, the same findings and the same count on every block of <see cref="AuthoredBlocks"/>: a
	/// shorthand (<c>deployment: ...</c>, <c>serverless: ...</c>) is one authored key, and an open range ends where the reader ends it.
	/// </summary>
	[Test]
	public void Read_EveryAuthoredBlock_IsJudgedByTheRulesAsTheReaderJudgedIt()
	{
		var disagreements = new List<string>();
		var checkedBlocks = 0;
		foreach (var yaml in AuthoredBlocks())
		{
			var read = YamlSerialization.Deserialize<ApplicableTo>(yaml, Products);
			if (read is null)
				continue;
			checkedBlocks++;
			var reported = Findings((read.Diagnostics ?? new ApplicabilityDiagnosticsCollection([])).Select(d => ($"{d.Item1}", d.Item2)));
			var byRules = Findings(ApplicableTo.Constraints.Validate(read).Select(v => ($"{v.Severity}", v.Message)));
			if (!reported.SequenceEqual(byRules, StringComparer.Ordinal))
				disagreements.Add(
					$"{yaml.Replace("\n", " / ")}\n    reader: [{string.Join(" | ", reported)}]\n    rules:  [{string.Join(" | ", byRules)}]"
				);
		}

		checkedBlocks.Should().BeGreaterThan(1000);
		disagreements.Take(20).Should().BeEmpty($"{disagreements.Count} of {checkedBlocks} blocks disagree");
	}

	private static List<string> Findings(IEnumerable<(string Severity, string Message)> findings) =>
		[.. findings.Select(f => $"{f.Severity}: {f.Message}").Order(StringComparer.Ordinal)];

	public static IEnumerable<Func<ApplicabilityKey>> VersionedKeys() =>
		ApplicabilityKeys.All.Where(k => !k.Versionless).Select(k => (Func<ApplicabilityKey>)(() => k));

	// Every key of the table that takes a version, so a key added to the model but not to the rules cannot go unnoticed.
	[Test]
	[MethodDataSource(nameof(VersionedKeys))]
	public void Read_ARepeatedVersionUnderAKey_IsReportedByTheRulesAtTheSameSeverityAndWording(ApplicabilityKey key)
	{
		var read = YamlSerialization.Deserialize<ApplicableTo>(ApplicabilityKeyReadersTests.Yaml(key, "beta =9.0, beta =9.1"), Products);

		var reported = read.Diagnostics!.Select(d => (d.Item1, d.Item2)).ToList();
		var byRules = ApplicableTo.Constraints.Validate(read).Select(v => (v.Severity, v.Message)).ToList();

		reported.Should().ContainSingle().Which.Item2.Should().Contain($"Key '{key.Key}':");
		byRules.Should().BeEquivalentTo(reported);
	}
}
