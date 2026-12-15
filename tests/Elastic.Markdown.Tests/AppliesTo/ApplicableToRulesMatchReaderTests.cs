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

	/// <summary>Every authored shape the rules cover: one item, and every pair of items, under each way of writing a key, shorthands included.</summary>
	private static IEnumerable<string> AuthoredBlocks()
	{
		var values = Items.Concat(from a in Items
								  from b in Items
								  select $"{a}, {b}").ToList();
		string[] shapes =
		[
			"stack: {0}",
			"cloud: {0}",
			"stack: ga 9.0\ncloud: {0}",
			"serverless: {0}",
			"deployment: {0}",
			"deployment:\n  ece: {0}\n  eck: {0}",
			"deployment:\n  self: {0}\n  ess: {0}",
			"serverless:\n  security: {0}\n  elasticsearch: {0}",
			"product:\n  ecctl: {0}\n  apm_agent_java: {0}"
		];
		foreach (var shape in shapes)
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

	public static IEnumerable<string> ProductKeys() =>
		typeof(ProductApplicability).GetProperties().Where(p => p.PropertyType == typeof(AppliesCollection)).Select(p => p.Name);

	// Every member of ProductApplicability, so a product added to the model but not to the rules cannot go unnoticed.
	[Test]
	[MethodDataSource(nameof(ProductKeys))]
	public void Read_ARepeatedVersionUnderAProductKey_IsReportedByTheRulesAtTheSameSeverityAndWording(string member)
	{
		var jsonName = typeof(ProductApplicability).GetProperty(member)!
			.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute), false)
			.Cast<System.Text.Json.Serialization.JsonPropertyNameAttribute>()
			.Single()
			.Name;
		var yamlKey = jsonName.Replace('-', '_');

		var read = YamlSerialization.Deserialize<ApplicableTo>($"product:\n  {yamlKey}: beta =9.0, beta =9.1", Products);

		var reported = read.Diagnostics!.Select(d => (d.Item1, d.Item2)).ToList();
		var byRules = ApplicableTo.Constraints.Validate(read).Select(v => (v.Severity, v.Message)).ToList();

		reported.Should().ContainSingle().Which.Item2.Should().Contain($"Key '{yamlKey}':");
		byRules.Should().BeEquivalentTo(reported);
	}
}
