// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Serialization;
using Elastic.Markdown.Myst;

namespace Elastic.Markdown.Tests.AppliesTo;

/// <summary>
/// The readers keep their own dispatch (the YAML reader reports findings in the order it reads, under the shorthands authors write), so they are held to
/// <see cref="ApplicabilityKeys.All"/> here: a key in the table that a reader does not read fails with the key's name.
/// </summary>
public class ApplicabilityKeyReadersTests
{
	private static readonly ProductCatalog Products = TestHelpers.CreateConfigurationContext(new MockFileSystem()).Catalog.Products;

	public static IEnumerable<Func<ApplicabilityKey>> Keys() => ApplicabilityKeys.All.Select(k => (Func<ApplicabilityKey>)(() => k));

	/// <summary>The YAML an author writes for one key: the key of its group's mapping, or the top-level key.</summary>
	public static string Yaml(ApplicabilityKey key, string value) => key.Group switch
	{
		ApplicabilityKeys.Deployment => $"deployment:\n  {key.Key}: {value}",
		ApplicabilityKeys.Serverless => $"serverless:\n  {key.Key}: {value}",
		ApplicabilityKeys.Products => $"product:\n  {key.Key}: {value}",
		_ => $"{key.Key}: {value}"
	};

	[Test]
	[MethodDataSource(nameof(Keys))]
	public void YamlReader_ReadsEveryKeyOfTheTable(ApplicabilityKey key)
	{
		var read = YamlSerialization.Deserialize<ApplicableTo>(Yaml(key, "ga"), Products);

		read
			.Entries
			.Should()
			.ContainSingle($"the YAML reader must read '{key.Key}' (a key of ApplicabilityKeys.All)")
			.Which
			.Key
			.Should()
			.Be(key.Key);
		key.Get(read).Should().NotBeNull();
		if (key.Group != ApplicabilityKeys.Products)
			read.Diagnostics.Should().BeNull($"'{key.Key}' is a known key");
	}

	[Test]
	[MethodDataSource(nameof(Keys))]
	public void JsonConverter_RoundTripsEveryKeyOfTheTable(ApplicabilityKey key)
	{
		var original = key.Set(new ApplicableTo(), AppliesCollection.GenerallyAvailable);

		var json = JsonSerializer.Serialize(original, SourceGenerationContext.Default.ApplicableTo);
		var back = JsonSerializer.Deserialize(json, SourceGenerationContext.Default.ApplicableTo)!;

		System.Text.Json.Nodes.JsonNode.Parse(json)!
			.AsArray()
			.Select(n => n!["sub_type"]!.GetValue<string>())
			.Should()
			.Equal([key.WireName], $"the writer must write '{key.Key}'");
		back.Should().Be(original, $"the JSON reader must read '{key.Key}' back");
		original.ToAppliesTo().Should().ContainSingle().Which.SubType.Should().Be(key.WireName);
	}

	[Test]
	[MethodDataSource(nameof(Keys))]
	public void Rules_SeeEveryKeyOfTheTable(ApplicabilityKey key)
	{
		var block = key.Set(new ApplicableTo(), AppliesCollection.GenerallyAvailable);

		ApplicableToConstraints
			.Collections(block)
			.Should()
			.ContainSingle($"the rules must enumerate '{key.Key}'")
			.Which
			.Key
			.Should()
			.Be(key.Key);
	}

	[Test]
	[MethodDataSource(nameof(Keys))]
	public void YamlReader_AndTheTable_AgreeWhichKeysTakeNoVersion(ApplicabilityKey key)
	{
		var read = YamlSerialization.Deserialize<ApplicableTo>(Yaml(key, "ga 9.0"), Products);
		var rejectsAVersion = read.Diagnostics?.Any(d => d.Item2.Contains($"Can't specify a version for '{key.Key}'")) ?? false;

		rejectsAVersion.Should().Be(key.Versionless, $"the reader and the table must agree on '{key.Key}'");
		ApplicableToConstraints.Collections(read).Should().ContainSingle().Which.Versionless.Should().Be(key.Versionless);
	}
}
