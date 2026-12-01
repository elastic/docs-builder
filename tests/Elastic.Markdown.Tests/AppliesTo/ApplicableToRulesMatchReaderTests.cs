// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration.Products;
using Elastic.Markdown.Myst;

namespace Elastic.Markdown.Tests.AppliesTo;

/// <summary>The YAML reader reports a few checks while it reads; the model's rules say the same sentences about a block that was built.</summary>
public class ApplicableToRulesMatchReaderTests
{
	private static readonly ProductsConfiguration Products = TestHelpers.CreateConfigurationContext(
		new MockFileSystem()
	).ProductsConfiguration;

	[Test]
	[Arguments("stack: beta =9.0, beta =9.1")]
	[Arguments("stack: ga 9.5-9.1")]
	[Arguments("stack: beta 9.0-9.3, ga 9.2-9.5")]
	[Arguments("stack: beta 9.0.1+, ga 9.1.1+")]
	[Arguments("deployment:\n  ess: ga 9.0")]
	[Arguments("serverless:\n  security: ga 9.0")]
	public void Read_ProblemsTheRulesCover_AreWordedAsTheRulesWordThem(string yaml)
	{
		var read = YamlSerialization.Deserialize<ApplicableTo>(yaml, Products);

		var reported = read.Diagnostics!.Select(d => d.Item2).ToList();
		var byRules = ApplicableTo.Constraints.Validate(read).Select(v => v.Message).ToList();

		reported.Should().NotBeEmpty();
		byRules.Should().BeEquivalentTo(reported);
	}

	/// <summary>
	/// A known difference, not a parity: the model cannot tell a shorthand from the keys it expands to, so the rules report once per expanded
	/// key where the reader reports the shorthand once. Nothing runs the rules on the load path, so authors see the reader's single finding.
	/// </summary>
	[Test]
	[Arguments("serverless: ga 9.0", "elasticsearch,observability,security,vectordb")]
	[Arguments("deployment: beta =9.0, beta =9.1", "self,ece,eck")]
	public void Read_AShorthandKey_IsReportedOnceByTheReaderAndPerExpandedKeyByTheRules(string yaml, string expandedKeys)
	{
		var read = YamlSerialization.Deserialize<ApplicableTo>(yaml, Products);

		read.Diagnostics!.Should().ContainSingle();
		var keys = ApplicableTo
			.Constraints
			.Validate(read)
			.Select(
				v => System
					.Text
					.RegularExpressions
					.Regex
					.Match(v.Message, "'([a-z_]+)'", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1))
					.Groups[1]
					.Value
			);
		keys.Where(k => expandedKeys.Split(',').Contains(k)).Should().BeEquivalentTo(expandedKeys.Split(','));
	}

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
