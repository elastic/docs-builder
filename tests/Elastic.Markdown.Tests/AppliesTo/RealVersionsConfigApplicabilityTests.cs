// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Reflection;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Products;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Site.ApplicabilityBadges;
using Elastic.Markdown.Myst;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Markdown.Tests.AppliesTo;

/// <summary>
/// The applicability badges against the real <c>config/versions.yml</c>. Unit tests that build the catalog from fixtures
/// cannot see a versioning system that code refers to but that the file does not declare.
/// </summary>
public class RealVersionsConfigApplicabilityTests
{
	/// <summary>
	/// Ids that code refers to and that <c>versions.yml</c> does not declare. Each needs a reason. This list only
	/// shrinks: declare a new system in <c>versions.yml</c> instead of adding it here.
	/// </summary>
	private static readonly Dictionary<string, string> UndeclaredIds = new()
	{
		// the sentinel for products without a versioning system, deliberately not a key of versions.yml
		["none"] = "VersioningSystem.None sentinel, not a configurable system"
	};

	private static readonly VersioningSystemCatalog Catalog = new ConfigurationFileProvider(
		new NullLoggerFactory(),
		new ConfigurationFileSystem()
	).CreateVersionConfiguration();

	[Test]
	public void CloudAppliesTo_RendersABadgeAgainstTheRealVersionsConfig()
	{
		var products = new ConfigurationFileProvider(new NullLoggerFactory(), new ConfigurationFileSystem()).CreateProducts(Catalog);
		var appliesTo = YamlSerialization.Deserialize<ApplicableTo>("cloud: ga", products)!;
		var viewModel = new ApplicableToViewModel { AppliesTo = appliesTo, Inline = true, VersionsConfig = Catalog };

		var items = viewModel.GetApplicabilityItems();

		items.Should().ContainSingle().Which.Key.Should().Be("Cloud");
		Catalog.GetVersioningSystem(ApplicabilityMappings.Cloud.VersioningSystemId).IsVersionless.Should().BeTrue();
	}

	[Test]
	[Arguments("apm_agent_android", "Android")]
	[Arguments("apm_agent_ios", "iOS")]
	public void ApmMobileAgentAppliesTo_RendersABadgeAgainstTheRealVersionsConfig(string key, string product)
	{
		var products = new ConfigurationFileProvider(new NullLoggerFactory(), new ConfigurationFileSystem()).CreateProducts(Catalog);
		var appliesTo = YamlSerialization.Deserialize<ApplicableTo>($"product:\n  {key}: ga 1.0+", products)!;
		var viewModel = new ApplicableToViewModel { AppliesTo = appliesTo, Inline = true, VersionsConfig = Catalog };

		var items = viewModel.GetApplicabilityItems();

		var item = items.Should().ContainSingle().Which;
		item.Key.Should().Contain(product);
		item.RenderData.Version.Should().Be("1.0+");
	}

	[Test]
	public void EveryApplicabilityDefinition_UsesAVersioningSystemDeclaredInVersionsYml()
	{
		var missing = typeof(ApplicabilityMappings)
			.GetFields(BindingFlags.Public | BindingFlags.Static)
			.Where(f => f.FieldType == typeof(ApplicabilityMappings.ApplicabilityDefinition))
			.Select(f => (f.Name, Definition: (ApplicabilityMappings.ApplicabilityDefinition)f.GetValue(null)!))
			.Where(
				d => !Catalog.VersioningSystems.ContainsKey(d.Definition.VersioningSystemId) &&
					!UndeclaredIds.ContainsKey(d.Definition.VersioningSystemId.Value)
			)
			.Select(d => $"ApplicabilityMappings.{d.Name} uses '{d.Definition.VersioningSystemId.Value}'")
			.Order()
			.ToList();

		missing.Should().BeEmpty("config/versions.yml has to declare these versioning systems: " + string.Join("; ", missing));
	}

	[Test]
	public void UndeclaredIds_HoldsNoStaleEntries()
	{
		var stale = UndeclaredIds.Keys.Where(id => Catalog.VersioningSystems.ContainsKey(new VersioningSystemId(id))).Order().ToList();

		stale.Should().BeEmpty("versions.yml declares these now, remove them from UndeclaredIds: " + string.Join(", ", stale));
	}

	[Test]
	public void EveryWellKnownVersioningSystemId_IsDeclaredInVersionsYml_OrAllowListed()
	{
		var missing = VersioningSystemId
			.GetWellKnown()
			.Where(id => !Catalog.VersioningSystems.ContainsKey(id) && !UndeclaredIds.ContainsKey(id.Value))
			.Select(id => id.Value)
			.Order()
			.ToList();

		missing.Should().BeEmpty("config/versions.yml has to declare these well-known versioning systems: " + string.Join(", ", missing));
	}
}
