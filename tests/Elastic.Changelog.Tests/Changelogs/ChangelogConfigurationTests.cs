// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Testing;
using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Changelog;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Tests.Changelogs;

public class ChangelogConfigurationTests() : ChangelogTestBase()
{
	[Test]
	public async Task LoadChangelogConfiguration_WithoutPivot_UsesDefaults()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config without pivot - should use defaults
		// language=yaml
		var configContent = """
			lifecycles:
			  - ga
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			// Should have default types
			config.Types.Should().Contain("feature");
			config.Types.Should().Contain("bug-fix");
			config.Types.Should().Contain("docs");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPivotTypes_UsesConfiguredTypes()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config with pivot.types - should derive available types from keys
		// Must include required types: feature, bug-fix, breaking-change
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature: ">feature"
			    bug-fix: ">bug"
			    breaking-change: ">breaking"
			lifecycles:
			  - ga
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			// Should have default subtypes (no pivot.subtypes defined)
			config.SubTypes.Should().Contain("api");
			config.SubTypes.Should().Contain("behavioral");
			// Should have types from pivot.types keys
			config.Types.Should().Contain("feature");
			config.Types.Should().Contain("bug-fix");
			config.Types.Should().Contain("breaking-change");
			config.Types.Should().HaveCount(3);
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithoutAvailableLifecycles_UsesDefaults()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config without lifecycles - should use defaults
		// Must include required types: feature, bug-fix, breaking-change
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			// Should have default lifecycles (now strongly typed as Lifecycle enum)
			config.Lifecycles.Should().Contain(Lifecycle.Preview);
			config.Lifecycles.Should().Contain(Lifecycle.Beta);
			config.Lifecycles.Should().Contain(Lifecycle.Ga);
			config.Lifecycles.Should().Contain(Lifecycle.Experimental);
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPivotAreas_ComputesLabelToAreasMapping()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config with pivot.areas
		// Must include required types: feature, bug-fix, breaking-change
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  areas:
			    Search: ":Search/Search"
			    Security: ":Security/Security"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			// Should have areas from pivot.areas keys
			config.Areas.Should().NotBeNull();
			config.Areas.Should().Contain("Search");
			config.Areas.Should().Contain("Security");
			// Should have inverted label mappings
			config.LabelToAreas.Should().NotBeNull();
			config.LabelToAreas.Should().ContainKey(":Search/Search");
			config.LabelToAreas[":Search/Search"].Should().ContainSingle().Which.Should().Be("Search");
			config.LabelToAreas.Should().ContainKey(":Security/Security");
			config.LabelToAreas[":Security/Security"].Should().ContainSingle().Which.Should().Be("Security");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPivotTypesLabels_ComputesLabelToTypeMapping()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config with pivot.types having labels
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    breaking-change: ">breaking, >bc"
			    bug-fix: ">bug"
			    feature:
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			// Should have inverted label mappings
			config.LabelToType.Should().NotBeNull();
			config.LabelToType.Should().ContainKey(">breaking");
			config.LabelToType[">breaking"].Should().Be("breaking-change");
			config.LabelToType.Should().ContainKey(">bc");
			config.LabelToType[">bc"].Should().Be("breaking-change");
			config.LabelToType.Should().ContainKey(">bug");
			config.LabelToType[">bug"].Should().Be("bug-fix");
			// feature has no labels, so no mapping
			config.LabelToType.Should().NotContainKey("feature");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithInvalidPivotType_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config with invalid type in pivot.types
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			    invalid-type: ">invalid"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().BeNull();
			Collector.Errors.Should().BeGreaterThan(0);
			Collector
				.Diagnostics
				.Should()
				.Contain(
					d => d.Severity == Severity.Error && d.Message.Contains("Type 'invalid-type' in pivot.types") && d.Message.Contains(
						"is not a valid type"
					)
				);
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithMissingRequiredTypes_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config missing required type 'breaking-change'
		// language=yaml
		var configContent = """
			pivot:
			  types:
			    feature:
			    bug-fix:
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().BeNull();
			Collector.Errors.Should().BeGreaterThan(0);
			Collector
				.Diagnostics
				.Should()
				.Contain(d => d.Severity == Severity.Error && d.Message.Contains("Required type 'breaking-change' is missing"));
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithSubtypesOnNonBreakingChange_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config with subtypes on a non-breaking-change type (feature)
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			      labels: ">feature"
			      subtypes:
			        api: ">api"
			    bug-fix:
			    breaking-change:
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().BeNull();
			Collector.Errors.Should().BeGreaterThan(0);
			Collector
				.Diagnostics
				.Should()
				.Contain(
					d => d.Severity == Severity.Error && d.Message.Contains("Type 'feature' has subtypes defined") && d.Message.Contains(
						"subtypes are only allowed for 'breaking-change' type"
					)
				);
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithSubtypesOnBreakingChange_Succeeds()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config with subtypes on breaking-change type (valid)
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			      labels: ">breaking"
			      subtypes:
			        api: ">api"
			        behavioral: ">behavioral"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.Types.Should().Contain("breaking-change");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithInvalidSubtype_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// Config with invalid subtype value
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			      labels: ">breaking"
			      subtypes:
			        invalid-subtype: ">invalid"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().BeNull();
			Collector.Errors.Should().BeGreaterThan(0);
			Collector
				.Diagnostics
				.Should()
				.Contain(
					d => d.Severity == Severity.Error && d.Message.Contains("Subtype 'invalid-subtype'") && d.Message.Contains(
						"is not a valid subtype"
					)
				);
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_RulesCreateExclude_AsString_ParsesCorrectly()
	{
		// Arrange - rules.create.exclude as comma-separated string
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			rules:
			  create:
			    exclude: ">non-issue, >test, >skip"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Rules.Should().NotBeNull();
		config.Rules.Create.Should().NotBeNull();
		config.Rules.Create.Labels.Should().BeEquivalentTo([">non-issue", ">test", ">skip"]);
		config.Rules.Create.Mode.Should().Be(FieldMode.Exclude);
	}

	[Test]
	public async Task LoadChangelogConfiguration_RulesCreateExclude_AsList_ParsesCorrectly()
	{
		// Arrange - rules.create.exclude as YAML list
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			rules:
			  create:
			    exclude:
			      - ">non-issue"
			      - ">test"
			      - ">skip"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Rules.Should().NotBeNull();
		config.Rules.Create.Should().NotBeNull();
		config.Rules.Create.Labels.Should().BeEquivalentTo([">non-issue", ">test", ">skip"]);
		config.Rules.Create.Mode.Should().Be(FieldMode.Exclude);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PublishExcludeTypes_AsString_IgnoredAndWarningEmitted()
	{
		// Arrange - rules.publish is deprecated and no longer used; verify warning is emitted and Publish is null
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			rules:
			  publish:
			    exclude_types: "deprecation, known-issue"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		config.Rules.Should().NotBeNull();
		config.Rules.Publish.Should().BeNull(); // rules.publish is retired
		Collector.Warnings.Should().BeGreaterThan(0);
		Collector.Diagnostics.Should().Contain(d => d.Message.Contains("rules.publish is deprecated and no longer used."));
	}

	[Test]
	public async Task LoadChangelogConfiguration_PublishExcludeTypes_AsList_IgnoredAndWarningEmitted()
	{
		// Arrange - rules.publish as YAML list is deprecated
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			rules:
			  publish:
			    exclude_types:
			      - deprecation
			      - known-issue
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Rules.Should().NotBeNull();
		config.Rules.Publish.Should().BeNull(); // rules.publish is retired
		Collector.Warnings.Should().BeGreaterThan(0);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PublishExcludeAreas_AsString_IgnoredAndWarningEmitted()
	{
		// Arrange - rules.publish with areas is deprecated
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			rules:
			  publish:
			    exclude_areas: "Internal, Experimental"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Rules.Should().NotBeNull();
		config.Rules.Publish.Should().BeNull(); // rules.publish is retired
		Collector.Warnings.Should().BeGreaterThan(0);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PublishExcludeAreas_AsList_IgnoredAndWarningEmitted()
	{
		// Arrange - rules.publish as YAML list is deprecated
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			rules:
			  publish:
			    exclude_areas:
			      - Internal
			      - Experimental
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Rules.Should().NotBeNull();
		config.Rules.Publish.Should().BeNull(); // rules.publish is retired
		Collector.Warnings.Should().BeGreaterThan(0);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotHighlight_AsString_ParsesCorrectly()
	{
		// Arrange - pivot.highlight as comma-separated string
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  highlight: ">highlight, >release-highlight"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.HighlightLabels.Should().BeEquivalentTo([">highlight", ">release-highlight"]);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotHighlight_AsList_ParsesCorrectly()
	{
		// Arrange - pivot.highlight as YAML list
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  highlight:
			    - ">highlight"
			    - ">release-highlight"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.HighlightLabels.Should().BeEquivalentTo([">highlight", ">release-highlight"]);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotAreas_AsListValues_ComputesMapping()
	{
		// Arrange - pivot.areas with list values instead of comma-separated strings
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  areas:
			    Search:
			      - ":Search/Search"
			      - ":Search/Ranking"
			    Security: ":Security/Security"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Areas.Should().NotBeNull();
		config.Areas.Should().Contain("Search");
		config.Areas.Should().Contain("Security");
		// Both labels from the list should map to "Search"
		config.LabelToAreas.Should().NotBeNull();
		config.LabelToAreas.Should().ContainKey(":Search/Search");
		config.LabelToAreas[":Search/Search"].Should().ContainSingle().Which.Should().Be("Search");
		config.LabelToAreas.Should().ContainKey(":Search/Ranking");
		config.LabelToAreas[":Search/Ranking"].Should().ContainSingle().Which.Should().Be("Search");
		// String form should still work
		config.LabelToAreas.Should().ContainKey(":Security/Security");
		config.LabelToAreas[":Security/Security"].Should().ContainSingle().Which.Should().Be("Security");
	}

	[Test]
	public async Task LoadChangelogConfiguration_TypeLabels_AsList_ComputesMapping()
	{
		// Arrange - pivot.types labels as YAML list instead of comma-separated string
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			      labels:
			        - ">bug"
			        - ">fix"
			    breaking-change:
			      labels:
			        - ">breaking"
			        - ">bc"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.LabelToType.Should().NotBeNull();
		// bug-fix labels (list form)
		config.LabelToType.Should().ContainKey(">bug");
		config.LabelToType[">bug"].Should().Be("bug-fix");
		config.LabelToType.Should().ContainKey(">fix");
		config.LabelToType[">fix"].Should().Be("bug-fix");
		// breaking-change labels (list form)
		config.LabelToType.Should().ContainKey(">breaking");
		config.LabelToType[">breaking"].Should().Be("breaking-change");
		config.LabelToType.Should().ContainKey(">bc");
		config.LabelToType[">bc"].Should().Be("breaking-change");
	}

	[Test]
	public async Task LoadChangelogConfiguration_SubtypeLabels_AsList_ParsesCorrectly()
	{
		// Arrange - breaking-change subtype labels as YAML list
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			      labels: ">breaking"
			      subtypes:
			        api:
			          - ">api-breaking"
			          - ">api-change"
			        behavioral: ">behavioral-breaking"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Pivot.Should().NotBeNull();
		config.Pivot.Types.Should().ContainKey("breaking-change");
		var breakingChange = config.Pivot.Types["breaking-change"];
		breakingChange.Should().NotBeNull();
		breakingChange.Subtypes.Should().NotBeNull();
		// List form subtype labels should be joined as comma-separated
		breakingChange.Subtypes["api"].Should().Be(">api-breaking, >api-change");
		// String form should still work
		breakingChange.Subtypes["behavioral"].Should().Be(">behavioral-breaking");
	}

	[Test]
	public async Task LoadChangelogConfiguration_ProductCreateExclude_AsList_ParsesCorrectly()
	{
		// Arrange - product-specific rules.create.products.*.exclude as YAML list
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			rules:
			  create:
			    products:
			      elasticsearch:
			        exclude:
			          - ">test"
			          - ">skip"
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Rules.Should().NotBeNull();
		config.Rules.Create.Should().NotBeNull();
		config.Rules.Create.ByProduct.Should().NotBeNull();
		config.Rules.Create.ByProduct.Should().ContainKey("elasticsearch");
		config.Rules.Create.ByProduct["elasticsearch"].Labels.Should().BeEquivalentTo([">test", ">skip"]);
		config.Rules.Create.ByProduct["elasticsearch"].Mode.Should().Be(FieldMode.Exclude);
	}

	[Test]
	public async Task LoadChangelogConfiguration_MixedStringAndListForms_ParsesCorrectly()
	{
		// Arrange - mix of string and list forms in the same config
		var config = await LoadConfig(
			"""
			pivot:
			  types:
			    feature:
			    bug-fix: ">bug"
			    breaking-change:
			      labels:
			        - ">breaking"
			        - ">bc"
			      subtypes:
			        api: ">api-breaking"
			        behavioral:
			          - ">behavioral-breaking"
			  areas:
			    Search: ":Search/Search, :Search/Ranking"
			    Security:
			      - ":Security/Security"
			      - ":Security/Auth"
			  highlight:
			    - ">highlight"
			rules:
			  create:
			    exclude: ">non-issue, >test"
			  publish:
			    exclude_types: "deprecation, known-issue"
			    exclude_areas:
			      - Internal
			"""
		);

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);

		// rules.create.exclude as string
		config.Rules.Should().NotBeNull();
		config.Rules.Create.Should().NotBeNull();
		config.Rules.Create.Labels.Should().BeEquivalentTo([">non-issue", ">test"]);
		config.Rules.Create.Mode.Should().Be(FieldMode.Exclude);

		// publish.exclude_types as string, publish.exclude_areas as list are deprecated
		config.Rules.Publish.Should().BeNull(); // rules.publish is retired

		// highlight as list
		config.HighlightLabels.Should().BeEquivalentTo([">highlight"]);

		// Type labels: string for bug-fix, list for breaking-change
		config.LabelToType.Should().ContainKey(">bug");
		config.LabelToType[">bug"].Should().Be("bug-fix");
		config.LabelToType.Should().ContainKey(">breaking");
		config.LabelToType[">breaking"].Should().Be("breaking-change");

		// Areas: string for Search, list for Security
		config.LabelToAreas.Should().ContainKey(":Search/Search");
		config.LabelToAreas[":Search/Search"].Should().ContainSingle().Which.Should().Be("Search");
		config.LabelToAreas.Should().ContainKey(":Security/Security");
		config.LabelToAreas[":Security/Security"].Should().ContainSingle().Which.Should().Be("Security");
		config.LabelToAreas.Should().ContainKey(":Security/Auth");
		config.LabelToAreas[":Security/Auth"].Should().ContainSingle().Which.Should().Be("Security");
	}

	/// <summary>
	/// Helper to reduce boilerplate in lenient list tests.
	/// Creates a temporary config file and loads the configuration.
	/// </summary>
	[Test]
	public async Task LoadChangelogConfiguration_InitTemplate_LoadsWithoutErrors()
	{
		// The template is the file `changelog init` writes. A value the loader rejects would break every new config.
		var template = await ReadInitTemplate();

		var config = await LoadConfig(template);

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Filename.Should().Be(FilenameStrategy.Pr);
	}

	[Test]
	public async Task LoadChangelogConfiguration_SeededInitTemplate_LoadsWithoutErrors()
	{
		var template = await ReadInitTemplate();
		var seeded = ChangelogTemplateSeeder.ApplyBundleRepoSeed(
			template,
			ownerCli: "elastic",
			repoCli: "docs-builder",
			gitOwner: null,
			gitRepo: null
		);
		seeded.Should().NotBe(template);

		var config = await LoadConfig(seeded);

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Bundle.Should().NotBeNull();
#pragma warning disable CS0618
		config.Bundle!.Repo.Should().Be("docs-builder");
		config.Bundle.Owner.Should().Be("elastic");
#pragma warning restore CS0618
	}

	private static async Task<string> ReadInitTemplate()
	{
		await using var stream = typeof(ChangelogConfigurationTests).Assembly.GetManifestResourceStream(
			"Elastic.Changelog.Tests.changelog.example.yml"
		);
		stream.Should().NotBeNull();
		using var reader = new StreamReader(stream!);
		return await reader.ReadToEndAsync(TestContext.Current!.Execution.CancellationToken);
	}

	private async Task<ChangelogConfiguration?> LoadConfig(string yamlContent)
	{
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		await FileSystem.File.WriteAllTextAsync(configPath, yamlContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);
			return (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	// -----------------------------------------------------------------------
	// bundle section: repo, owner, directory
	// (consumed by release adhoc for config fallbacks)
	// -----------------------------------------------------------------------

	[Test]
	public async Task LoadChangelogConfiguration_BundleSection_ParsesRepoOwnerDirectory()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  repo: apm-agent-dotnet
			  owner: elastic
			  directory: docs/changelog
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);
			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.Bundle.Should().NotBeNull();
#pragma warning disable CS0618
			config.Bundle.Repo.Should().Be("apm-agent-dotnet");
			config.Bundle.Owner.Should().Be("elastic");
#pragma warning restore CS0618
			config.Bundle.Directory.Should().Be("docs/changelog");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_BundleSectionAbsent_BundleIsNull()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			lifecycles:
			  - ga
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);
			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.Bundle.Should().BeNull("no bundle section in config means Bundle is null, so fallbacks return null");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_NoConfigFile_ReturnsDefaultWithNullBundle()
	{
		// Arrange – no changelog.yml on disk; simulates running from a directory without a config
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		FileSystem.Directory.CreateDirectory(configDir);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);
			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert – ChangelogConfiguration.Default is returned; Bundle is null so CLI fallbacks apply
			config.Should().NotBeNull("LoadChangelogConfiguration returns Default when no file is found");
			Collector.Errors.Should().Be(0);
			config.Bundle.Should().BeNull("Default config has no bundle section");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_BundleSection_ParsesReleaseDates()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  release_dates: false
			  profiles:
			    test-profile:
			      output: "test-{version}.yaml"
			      release_dates: true
			    inherit-profile:
			      output: "inherit-{version}.yaml"
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);
			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.Bundle.Should().NotBeNull();
			config.Bundle.ReleaseDates.Should().BeFalse("bundle.release_dates was explicitly set to false");

			// Test profile override
			config.Bundle.Profiles.Should().ContainKey("test-profile");
			config.Bundle.Profiles["test-profile"].ReleaseDates.Should().BeTrue("profile overrides bundle setting");

			// Test profile inheritance (profile omits release_dates, should be null for inheritance)
			config.Bundle.Profiles.Should().ContainKey("inherit-profile");
			config.Bundle.Profiles["inherit-profile"].ReleaseDates.Should().BeNull("profile omits release_dates for inheritance");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_BundleSection_ReleaseDatesDefaultsToNull()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		await FileSystem.File.WriteAllTextAsync(
			configPath,
			"""
			bundle:
			  repo: test-repo
			  profiles:
			    test-profile:
			      output: "test-{version}.yaml"
			""",
			TestContext.Current!.Execution.CancellationToken
		);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);
			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.Bundle.Should().NotBeNull();
			config.Bundle.ReleaseDates.Should().BeNull("bundle.release_dates was omitted, should default to null");
			config.Bundle.Profiles.Should().ContainKey("test-profile");
			config.Bundle.Profiles["test-profile"].ReleaseDates.Should().BeNull("profile.release_dates was omitted, should be null");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPivotProducts_ComputesLabelToProductsMapping()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  products:
			    'elasticsearch':
			      - ":stack/elasticsearch"
			    'kibana':
			      - ":stack/kibana"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.LabelToProducts.Should().NotBeNull();
			config.LabelToProducts.Should().ContainKey(":stack/elasticsearch");
			config.LabelToProducts[":stack/elasticsearch"].Should().Be("elasticsearch");
			config.LabelToProducts.Should().ContainKey(":stack/kibana");
			config.LabelToProducts[":stack/kibana"].Should().Be("kibana");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPivotFeatures_ComputesLabelToFeaturesMapping()
	{
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  features:
			    'feature:new-search-api':
			      - "feature-flag:new-search-api"
			      - ":Feature/NewSearchApi"
			    'feature:legacy': "legacy-flag"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.LabelToFeatures.Should().NotBeNull();
			config.LabelToFeatures.Should().ContainKey("feature-flag:new-search-api");
			config.LabelToFeatures!["feature-flag:new-search-api"].Should().Be("feature:new-search-api");
			config.LabelToFeatures.Should().ContainKey(":Feature/NewSearchApi");
			config.LabelToFeatures[":Feature/NewSearchApi"].Should().Be("feature:new-search-api");
			config.LabelToFeatures.Should().ContainKey("legacy-flag");
			config.LabelToFeatures["legacy-flag"].Should().Be("feature:legacy");
			config.Pivot?.Features.Should().NotBeNull();
			config.Pivot!.Features.Should().ContainKey("feature:new-search-api");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPivotProducts_ProductSpecWithTarget_PreservesSpec()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  products:
			    'elasticsearch 9.2.0':
			      - ":feature/new-in-9.2"
			    'kibana 9.2.0 ga':
			      - ":kibana/new-in-9.2"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().NotBeNull();
			Collector.Errors.Should().Be(0);
			config.LabelToProducts.Should().NotBeNull();
			config.LabelToProducts[":feature/new-in-9.2"].Should().Be("elasticsearch 9.2.0");
			config.LabelToProducts[":kibana/new-in-9.2"].Should().Be("kibana 9.2.0 ga");
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPivotProducts_InvalidProductId_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configDir = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString());
		var docsDir = FileSystem.Path.Join(configDir, "docs");
		FileSystem.Directory.CreateDirectory(docsDir);
		var configPath = FileSystem.Path.Join(docsDir, "changelog.yml");
		// language=yaml
		var configContent =
			"""
			pivot:
			  types:
			    feature:
			    bug-fix:
			    breaking-change:
			  products:
			    'not-a-valid-product':
			      - ":some/label"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var originalDir = FileSystem.Directory.GetCurrentDirectory();
		try
		{
			FileSystem.Directory.SetCurrentDirectory(configDir);

			// Act
			var config = (await configLoader.LoadChangelogConfiguration(
				Collector,
				null,
				TestContext.Current!.Execution.CancellationToken
			)).ValueOrNull();

			// Assert
			config.Should().BeNull();
			Collector.Errors.Should().BeGreaterThan(0);
		}
		finally
		{
			FileSystem.Directory.SetCurrentDirectory(originalDir);
		}
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithRulesBundle_LoadsCorrectly()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		// language=yaml
		var configContent =
			"""
			rules:
			  match: any
			  bundle:
			    exclude_products:
			      - elasticsearch
			      - kibana
			    match_products: all
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config!.Rules.Should().NotBeNull();
		config.Rules!.Bundle.Should().NotBeNull();
		config.Rules.Bundle!.ExcludeProducts.Should().BeEquivalentTo(["elasticsearch", "kibana"]);
		config.Rules.Bundle.MatchProducts.Should().Be(MatchMode.All);
		config.Rules.Bundle.IncludeProducts.Should().BeNull();
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithRulesBundle_MatchProductsConjunction_LoadsCorrectly()
	{
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		var configContent =
			"""
			rules:
			  bundle:
			    exclude_products:
			      - elasticsearch
			      - kibana
			    match_products: conjunction
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config!.Rules!.Bundle!.MatchProducts.Should().Be(MatchMode.Conjunction);
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithRulesBundle_BothExcludeAndInclude_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    exclude_products: elasticsearch
			    include_products: kibana
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
		Collector.Diagnostics.Should().Contain(d => d.Message.Contains("cannot have both 'exclude_products' and 'include_products'"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_Filename_Pr_ParsesStrategy()
	{
		var config = await LoadConfig("filename: pr");

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Filename.Should().Be(FilenameStrategy.Pr);
	}

	[Test]
	public async Task LoadChangelogConfiguration_Filename_Issue_ReturnsError()
	{
		var config = await LoadConfig("filename: issue");

		config.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
	}

	[Test]
	public async Task LoadChangelogConfiguration_Filename_Timestamp_ReturnsError()
	{
		var config = await LoadConfig("filename: timestamp");

		config.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
	}

	[Test]
	public async Task LoadChangelogConfiguration_Filename_Missing_DefaultsToPr()
	{
		var config = await LoadConfig("""
			lifecycles:
			  - ga
			""");

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Filename.Should().Be(FilenameStrategy.Pr);
	}

	[Test]
	public async Task LoadChangelogConfiguration_Filename_Invalid_ReturnsError()
	{
		var config = await LoadConfig("""
			filename: random-value
			""");

		config.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
		Collector
			.Diagnostics
			.Should()
			.Contain(d => d.Severity == Severity.Error && d.Message.Contains("filename: 'random-value' is not valid"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithProductsImplies_ParsesAndNormalizes()
	{
		var config = await LoadConfig(
			"""
			products:
			  implies:
			    security: [kibana, cloud_serverless, kibana, security]
			    Cloud-Hosted: cloud-serverless
			"""
		);

		Collector.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Should().BeEmpty();
		config.Should().NotBeNull();
		var implies = config!.ProductsConfiguration!.Implies!;
		implies["security"].Should().Equal("kibana", "cloud-serverless");
		implies["cloud-hosted"].Should().Equal("cloud-serverless");
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithProductsImplies_WarnsWhenNoLabelMapsToTheKey()
	{
		var config = await LoadConfig(
			"""
			products:
			  implies:
			    security: [kibana]
			    cloud-hosted: [cloud-serverless]
			pivot:
			  products:
			    security: "Team:SecuritySolution"
			"""
		);

		Collector.Errors.Should().Be(0);
		config.Should().NotBeNull();
		Collector
			.Diagnostics
			.Where(d => d.Severity == Severity.Warning)
			.Select(d => d.Message)
			.Should()
			.ContainSingle(m => m.Contains("'cloud-hosted' in products_config.implies has no label in pivot.products"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithProductsImplies_UnknownProduct_ReturnsError()
	{
		_ = await LoadConfig("""
			products:
			  implies:
			    not-a-real-product: [kibana]
			""");

		Collector.Errors.Should().BeGreaterThan(0);
		Collector
			.Diagnostics
			.Should()
			.Contain(
				d => d.Severity == Severity.Error && d.Message.Contains(
					"'not-a-real-product' in products_config.implies is not in the list of available products"
				)
			);
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithProductsImplies_UnknownImpliedProduct_ReturnsError()
	{
		_ = await LoadConfig("""
			products:
			  implies:
			    kibana: [not-a-real-product]
			""");

		Collector.Errors.Should().BeGreaterThan(0);
		Collector
			.Diagnostics
			.Should()
			.Contain(
				d => d.Severity == Severity.Error && d.Message.Contains(
					"'not-a-real-product' implied by 'kibana' in products_config.implies"
				)
			);
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithRulesBundle_UnknownProductId_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		// language=yaml
		var configContent = """
			rules:
			  bundle:
			    exclude_products: not-a-real-product
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
		Collector
			.Diagnostics
			.Should()
			.Contain(d => d.Message.Contains("'not-a-real-product'") && d.Message.Contains("not in the list of available products"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithRulesPublish_EmitsDeprecationWarning()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		// language=yaml
		var configContent = """
			rules:
			  publish:
			    exclude_types: docs
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert — config loads (backward compat) but warns
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		Collector.Diagnostics.Should().Contain(d => d.Message.Contains("rules.publish is deprecated"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithRulesBundle_TypeAreaAndProducts_LoadsCorrectly()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		// language=yaml
		var configContent =
			"""
			rules:
			  bundle:
			    exclude_types:
			      - deprecation
			      - docs
			    exclude_areas:
			      - Internal
			    match_areas: any
			    products:
			      cloud-serverless:
			        include_areas:
			          - Search
			          - Monitoring
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		var bundle = config!.Rules!.Bundle!;
		bundle.Blocker.Should().NotBeNull();
		bundle.Blocker!.Types.Should().BeEquivalentTo(["deprecation", "docs"]);
		bundle.Blocker.TypesMode.Should().Be(FieldMode.Exclude);
		bundle.Blocker.Areas.Should().BeEquivalentTo(["Internal"]);
		bundle.Blocker.MatchAreas.Should().Be(MatchMode.Any);
		bundle.ByProduct.Should().ContainKey("cloud-serverless");
		bundle.ByProduct!["cloud-serverless"].Blocker.Should().NotBeNull();
		bundle.ByProduct["cloud-serverless"].Blocker!.Areas.Should().BeEquivalentTo(["Search", "Monitoring"]);
		bundle.ByProduct["cloud-serverless"].Blocker!.AreasMode.Should().Be(FieldMode.Include);
	}

	// -----------------------------------------------------------------------
	// extract section: strip_title_prefix
	// -----------------------------------------------------------------------

	[Test]
	public async Task LoadChangelogConfiguration_ExtractStripTitlePrefix_True_LoadsCorrectly()
	{
		// Arrange
		var config = await LoadConfig("""
			extract:
			  strip_title_prefix: true
			""");

		// Act & Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Extract.Should().NotBeNull();
		config.Extract.StripTitlePrefix.Should().BeTrue();
	}

	[Test]
	public async Task LoadChangelogConfiguration_ExtractStripTitlePrefix_False_LoadsCorrectly()
	{
		// Arrange
		var config = await LoadConfig("""
			extract:
			  strip_title_prefix: false
			""");

		// Act & Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Extract.Should().NotBeNull();
		config.Extract.StripTitlePrefix.Should().BeFalse();
	}

	[Test]
	public async Task LoadChangelogConfiguration_ExtractStripTitlePrefix_Missing_DefaultsFalse()
	{
		// Arrange
		var config = await LoadConfig("""
			lifecycles:
			  - ga
			""");

		// Act & Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Extract.Should().NotBeNull();
		config.Extract.StripTitlePrefix.Should().BeFalse("default is false");
	}

	[Test]
	public async Task LoadChangelogConfiguration_ExtractStripTitlePrefix_WithOtherExtractSettings_LoadsCorrectly()
	{
		// Arrange
		var config = await LoadConfig(
			"""
			extract:
			  release_notes: false
			  issues: true
			  strip_title_prefix: true
			"""
		);

		// Act & Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Extract.Should().NotBeNull();
		config.Extract.ReleaseNotes.Should().BeFalse();
		config.Extract.Issues.Should().BeTrue();
		config.Extract.StripTitlePrefix.Should().BeTrue();
	}

	// -----------------------------------------------------------------------
	// Per-product product filtering tests
	// -----------------------------------------------------------------------

	[Test]
	public async Task LoadChangelogConfiguration_WithPerProductProductFiltering_LoadsCorrectly()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		var configContent =
			"""
			rules:
			  bundle:
			    include_products: elasticsearch
			    products:
			      security:
			        include_products:
			          - security
			          - kibana
			        match_products: any
			      cloud-hosted:
			        exclude_products:
			          - kibana
			        match_products: all
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().NotBeNull();
		var bundle = config!.Rules!.Bundle;
		bundle.Should().NotBeNull();
		bundle!.IncludeProducts.Should().BeEquivalentTo(["elasticsearch"]);

		bundle.ByProduct.Should().ContainKey("security");
		var securityRule = bundle.ByProduct!["security"];
		securityRule.IncludeProducts.Should().BeEquivalentTo(["security", "kibana"]);
		securityRule.MatchProducts.Should().Be(MatchMode.Any);
		securityRule.ExcludeProducts.Should().BeNull();

		bundle.ByProduct.Should().ContainKey("cloud-hosted");
		var cloudHostedRule = bundle.ByProduct["cloud-hosted"];
		cloudHostedRule.ExcludeProducts.Should().BeEquivalentTo(["kibana"]);
		cloudHostedRule.MatchProducts.Should().Be(MatchMode.All);
		cloudHostedRule.IncludeProducts.Should().BeNull();
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPerProductProductFiltering_MutualExclusivity_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      security:
			        include_products:
			          - security
			        exclude_products:
			          - kibana
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
		Collector.Diagnostics.Should().Contain(d => d.Message.Contains("cannot have both 'exclude_products' and 'include_products'"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPerProductProductFiltering_Mode3_DoesNotEmitGlobalSubsetWarningAsync()
	{
		// Arrange — Mode 3 ignores global rules.bundle product lists; per-product lists need not align with globals.
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		var configContent =
			"""
			rules:
			  bundle:
			    include_products:
			      - elasticsearch
			      - kibana
			    products:
			      security:
			        include_products:
			          - security
			          - elasticsearch
			          - kibana
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().NotBeNull();
		config!.Rules!.Bundle!.ByProduct.Should().ContainKey("security");
		Collector.Diagnostics.Should().NotContain(d => d.Message.Contains("not in global include_products", StringComparison.Ordinal));
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPerProductProductFiltering_ProductOnlyBlock_LoadsCorrectly()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      security:
			        include_products:
			          - security
			          - kibana
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().NotBeNull();
		var bundle = config!.Rules!.Bundle;
		bundle.Should().NotBeNull();
		bundle!.ByProduct.Should().ContainKey("security");
		var securityRule = bundle.ByProduct!["security"];
		securityRule.IncludeProducts.Should().BeEquivalentTo(["security", "kibana"]);
		securityRule.Blocker.Should().BeNull(); // No type/area rules
	}

	[Test]
	public async Task LoadChangelogConfiguration_WithPerProductProductFiltering_InvalidProductId_ReturnsError()
	{
		// Arrange
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		var configContent =
			"""
			rules:
			  bundle:
			    products:
			      security:
			        include_products:
			          - invalid-product
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().BeNull();
		Collector.Errors.Should().BeGreaterThan(0);
		Collector.Diagnostics.Should().Contain(d => d.Message.Contains("'invalid-product' is not in the list of available products"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_UseLocalChangelogs_DefaultsToFalse()
	{
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		// language=yaml
		var configContent = """
			bundle:
			  directory: docs/changelog
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Bundle!.UseLocalChangelogs.Should().BeFalse();
	}

	[Test]
	public async Task LoadChangelogConfiguration_BundleResolve_Deprecated_IgnoredAndWarningEmitted()
	{
		// Arrange — bundle.resolve was removed; a config still carrying it must load (no hard parse error) but warn.
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		// language=yaml
		var configContent = """
			bundle:
			  directory: docs/changelog
			  resolve: true
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		// Act
		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		// Assert
		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Bundle.Should().NotBeNull();
		Collector.Warnings.Should().BeGreaterThan(0);
		Collector
			.Diagnostics
			.Should()
			.Contain(d => d.Severity == Severity.Warning && d.Message.Contains("bundle.resolve is deprecated and ignored"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_ProfileOutput_Deprecated_IgnoredAndWarningEmitted()
	{
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		// language=yaml
		var configContent =
			"""
			bundle:
			  directory: docs/changelog
			  profiles:
			    es-release:
			      products: "elasticsearch {version} *"
			      output: "elasticsearch-{version}.yaml"
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Bundle!.Profiles.Should().ContainKey("es-release");
		Collector
			.Diagnostics
			.Should()
			.Contain(
				d => d.Severity == Severity.Warning && d.Message.Contains(
					"bundle.profiles.es-release.output is deprecated"
				) && d.Message.Contains("{repo}-{product}-{version}.yaml")
			);
	}

	[Test]
	public async Task LoadChangelogConfiguration_UseLocalChangelogs_True_Parses()
	{
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);

		// language=yaml
		var configContent =
			"""
			bundle:
			  directory: docs/changelog
			  use_local_changelogs: true
			""";
		await FileSystem.File.WriteAllTextAsync(configPath, configContent, TestContext.Current!.Execution.CancellationToken);

		var config = (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Bundle!.UseLocalChangelogs.Should().BeTrue();
	}

	private async Task<ChangelogConfiguration?> LoadBundleConfig(string bundleYaml)
	{
		var configLoader = new ChangelogConfigurationLoader(LoggerFactory, ConfigurationContext, FileSystem);
		var configPath = FileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, Guid.NewGuid().ToString(), "changelog.yml");
		FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(configPath)!);
		await FileSystem.File.WriteAllTextAsync(configPath, bundleYaml, TestContext.Current!.Execution.CancellationToken);
		return (await configLoader.LoadChangelogConfiguration(
			Collector,
			configPath,
			TestContext.Current!.Execution.CancellationToken
		)).ValueOrNull();
	}

	[Test]
	public async Task LoadChangelogConfiguration_BackportLabels_ParsesTheList()
	{
		var config = await LoadBundleConfig(
			"""
			bundle:
			  backports:
			    labels: [backport, auto-backport]
			"""
		);

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.Bundle!.Backports!.Labels.Should().Equal("backport", "auto-backport");
	}

	[Test]
	public async Task LoadChangelogConfiguration_BackportLabels_AcceptsASingleLabel()
	{
		var config = await LoadBundleConfig(
			"""
			bundle:
			  backports:
			    labels: backport
			"""
		);

		Collector.Errors.Should().Be(0);
		config!.Bundle!.Backports!.Labels.Should().Equal("backport");
	}

	[Test]
	public async Task LoadChangelogConfiguration_BackportLabels_TrimsAndDropsDuplicatesIgnoringCase()
	{
		var config = await LoadBundleConfig(
			"""
			bundle:
			  backports:
			    labels: ['backport ', Backport, auto-backport]
			"""
		);

		Collector.Errors.Should().Be(0);
		config!.Bundle!.Backports!.Labels.Should().Equal("backport", "auto-backport");
	}

	[Test]
	public async Task LoadChangelogConfiguration_NoBackports_LeavesTracingOff()
	{
		var config = await LoadBundleConfig("""
			bundle:
			  directory: docs/changelog
			""");

		Collector.Errors.Should().Be(0);
		config!.Bundle!.Backports.Should().BeNull();
	}

	[Test]
	public async Task LoadChangelogConfiguration_EmptyBackportLabels_LeavesTracingOff()
	{
		var config = await LoadBundleConfig("""
			bundle:
			  backports:
			    labels: []
			""");

		Collector.Errors.Should().Be(0);
		config!.Bundle!.Backports.Should().BeNull();
	}

	[Test]
	[Arguments("backport*")]
	[Arguments("backport-?")]
	public async Task LoadChangelogConfiguration_BackportLabelWithAGlob_IsAnError(string label)
	{
		var config = await LoadBundleConfig(
			$$"""
			bundle:
			  backports:
			    labels: ['{{label}}']
			"""
		);

		config.Should().BeNull();
		Collector
			.Diagnostics
			.Should()
			.Contain(
				d => d.Severity == Severity.Error && d.Message.Contains("bundle.backports.labels") && d.Message.Contains("exact label name")
			);
	}

	private const string RequiredPivotTypes =
		"""
		  types:
		    feature:
		    bug-fix:
		    breaking-change:
		""";

	[Test]
	public async Task LoadChangelogConfiguration_PivotRequiredAreasAndProducts_SetsRequiredPivots()
	{
		// language=yaml
		var config = await LoadConfig(
			$"""
			pivot:
			  required: [areas, products]
			{RequiredPivotTypes}
			  areas:
			    Search: ":Search"
			  products:
			    'elasticsearch': ":stack/es"
			    'kibana': ":stack/kibana"
			"""
		);

		config.Should().NotBeNull();
		Collector.Errors.Should().Be(0);
		config.RequiredPivots.Should().Be(RequiredPivot.Areas | RequiredPivot.Products);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotRequiredTypesOnly_RequiresNoOtherPivot()
	{
		// language=yaml
		var config = await LoadConfig(
			$"""
			pivot:
			  required: types
			{RequiredPivotTypes}
			"""
		);

		config.Should().NotBeNull();
		config.RequiredPivots.Should().Be(RequiredPivot.None);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotRequiredAbsent_RequiresNoOtherPivot()
	{
		// language=yaml
		var config = await LoadConfig(
			$"""
			pivot:
			{RequiredPivotTypes}
			  areas:
			    Search: ":Search"
			"""
		);

		config.Should().NotBeNull();
		config.RequiredPivots.Should().Be(RequiredPivot.None);
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotRequiredUnknownValue_ReturnsError()
	{
		// language=yaml
		var config = await LoadConfig(
			$"""
			pivot:
			  required: [features]
			{RequiredPivotTypes}
			"""
		);

		config.Should().BeNull();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("'features' in pivot.required"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotRequiredAreasWithoutPivotAreas_ReturnsError()
	{
		// language=yaml
		var config = await LoadConfig(
			$"""
			pivot:
			  required: [areas]
			{RequiredPivotTypes}
			"""
		);

		config.Should().BeNull();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("pivot.areas maps no labels"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotRequiredProductsWithoutLabels_ReturnsError()
	{
		// language=yaml
		var config = await LoadConfig(
			$"""
			pivot:
			  required: [products]
			{RequiredPivotTypes}
			  products:
			    'elasticsearch':
			"""
		);

		config.Should().BeNull();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("pivot.products maps no labels"));
	}

	[Test]
	public async Task LoadChangelogConfiguration_PivotRequiredAreasWithoutLabels_ReturnsError()
	{
		// language=yaml
		var config = await LoadConfig(
			$"""
			pivot:
			  required: [areas]
			{RequiredPivotTypes}
			  areas:
			    Search:
			"""
		);

		config.Should().BeNull();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("pivot.areas maps no labels"));
	}
}
