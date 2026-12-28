// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Build.Tests;

// Every flag here reads a MockEnvironmentVariables, never the process environment
public class FeatureFlagsTests
{
	[Test]
	public void AssemblerApiExplorerEnabled_ReadsYamlKey()
	{
		var flags = new FeatureFlags([], new MockEnvironmentVariables());
		flags = flags.With("ASSEMBLER_API_EXPLORER", true);

		flags.AssemblerApiExplorerEnabled.Should().BeTrue();
	}

	[Test]
	public void EmptyEnvironment_LeavesTheYamlValueAlone_WhateverTheProcessSets()
	{
		// PATH is set in every process: the empty environment must not see it.
		EmptyEnvironmentVariables.Instance.GetEnvironmentVariable("PATH").Should().BeNull();

		var flags = new FeatureFlags(new Dictionary<string, bool> { ["guide-nav"] = true }, EmptyEnvironmentVariables.Instance);

		flags.GuideNavEnabled.Should().BeTrue();
		flags.EnabledKeys().Should().Equal("guide-nav");
	}

	[Test]
	public void AssemblerApiExplorerEnabled_DefaultsToFalse()
	{
		var flags = new FeatureFlags([], new MockEnvironmentVariables());

		flags.AssemblerApiExplorerEnabled.Should().BeFalse();
	}

	[Test]
	public void AssemblerApiExplorerEnabled_EnvironmentVariableOverridesYaml()
	{
		var environment = new MockEnvironmentVariables();
		environment.Set("FEATURE_ASSEMBLER_API_EXPLORER", "false");
		var flags = new FeatureFlags(new Dictionary<string, bool> { ["assembler-api-explorer"] = true }, environment);

		flags.AssemblerApiExplorerEnabled.Should().BeFalse();
	}

	[Test]
	public void StagingEnvironment_EnablesAssemblerApiExplorer() => AssertEnvironmentEnablesAssemblerApiExplorer("staging");

	[Test]
	public void PreviewEnvironment_EnablesAssemblerApiExplorer() => AssertEnvironmentEnablesAssemblerApiExplorer("preview");

	[Test]
	public void EdgeEnvironment_EnablesAssemblerApiExplorer() => AssertEnvironmentEnablesAssemblerApiExplorer("edge");

	[Test]
	public void DemoEnvironment_EnablesAssemblerApiExplorer() => AssertEnvironmentEnablesAssemblerApiExplorer("demo");

	[Test]
	public void AirGappedEnvironment_EnablesAssemblerApiExplorer() => AssertEnvironmentEnablesAssemblerApiExplorer("air-gapped");

	[Test]
	public void EdgeEnvironment_DoesNotAllowIndexing()
	{
		var config = AssemblyLoader.Create(new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem()));

		config.Environments["edge"].AllowIndexing.Should().BeFalse();
	}

	[Test]
	public void EdgeEnvironment_DisablesNavigationPreview()
	{
		var config = AssemblyLoader.Create(new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem()));

		config.Environments["edge"].FeatureFlags.Should().ContainKey("NAVIGATION_PREVIEW").WhoseValue.Should().BeFalse();
	}

	[Test]
	public void DemoEnvironment_DoesNotAllowIndexing()
	{
		var config = AssemblyLoader.Create(new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem()));

		config.Environments["demo"].AllowIndexing.Should().BeFalse();
	}

	[Test]
	public void DemoEnvironment_EnablesNavigationPreview()
	{
		var config = AssemblyLoader.Create(new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem()));

		config.Environments["demo"].FeatureFlags.Should().ContainKey("NAVIGATION_PREVIEW").WhoseValue.Should().BeTrue();
	}

	[Test]
	[Arguments("prod")]
	[Arguments("staging")]
	[Arguments("dev")]
	[Arguments("local")]
	public void OtherEnvironments_DoNotEnableNavigationPreview(string environmentName)
	{
		var config = AssemblyLoader.Create(new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem()));

		config.Environments[environmentName].FeatureFlags.GetValueOrDefault("NAVIGATION_PREVIEW").Should().BeFalse();
	}

	private static void AssertEnvironmentEnablesAssemblerApiExplorer(string environmentName)
	{
		var config = AssemblyLoader.Create(new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem()));
		var environment = config.Environments[environmentName];

		environment.FeatureFlags.Should().ContainKey("ASSEMBLER_API_EXPLORER").WhoseValue.Should().BeTrue();

		var features = new FeatureFlags([], new MockEnvironmentVariables()).With(environment.FeatureFlags);
		features.AssemblerApiExplorerEnabled.Should().BeTrue();
	}

	[Test]
	public void EnabledKeys_CoversEveryTypedFlag()
	{
		var flagProperties = typeof(FeatureFlags).GetProperties().Where(p => p.PropertyType == typeof(bool)).ToList();
		flagProperties.Should().NotBeEmpty();
		FeatureFlags.KnownKeys.Should().HaveCount(flagProperties.Count, "a typed flag missing from KnownKeys would never reach the page");

		var seen = new List<string>();
		foreach (var key in FeatureFlags.KnownKeys)
		{
			var flags = new FeatureFlags([], new MockEnvironmentVariables()).With(key, true);

			var enabled = flags.EnabledKeys();
			enabled.Should().ContainSingle($"{key} is one flag and enables one key").Which.Should().Be(key);
			flagProperties.Count(p => (bool)p.GetValue(flags)!).Should().Be(1, $"{key} sets exactly one typed flag");
			seen.AddRange(enabled);
		}

		seen.Should().BeEquivalentTo(FeatureFlags.KnownKeys);
		FeatureFlags.KnownKeys.Should().BeInAscendingOrder(StringComparer.Ordinal);
	}

	[Test]
	public void EnabledKeys_DefaultsToNone() => new FeatureFlags([], new MockEnvironmentVariables()).EnabledKeys().Should().BeEmpty();

	[Test]
	public void EnabledKeys_EnvironmentVariableOverridesYaml()
	{
		var environment = new MockEnvironmentVariables();
		environment.Set("FEATURE_PAGE_FEEDBACK", "false");
		var flags = new FeatureFlags(new Dictionary<string, bool> { ["page-feedback"] = true, ["guide-nav"] = true }, environment);

		flags.EnabledKeys().Should().Equal("guide-nav");
	}

	[Test]
	public void ProdEnvironment_EnablesAssemblerApiExplorer()
	{
		var config = AssemblyLoader.Create(new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem()));
		var prod = config.Environments["prod"];

		// The checked-in value, not the effective flag: CI sets FEATURE_ASSEMBLER_API_EXPLORER, which would mask a removed key.
		prod.FeatureFlags.Should().Contain("ASSEMBLER_API_EXPLORER", true);
	}

	[Test]
	public void With_LeavesTheOriginalUnchanged()
	{
		var original = new FeatureFlags([], new MockEnvironmentVariables());
		var changed = original.With("PRIMARY_NAV", true);

		changed.PrimaryNavEnabled.Should().BeTrue();
		original.PrimaryNavEnabled.Should().BeFalse();
	}

	[Test]
	public void With_KeepsSiblingFlagsAndTheUrls()
	{
		var flags = new FeatureFlags(new Dictionary<string, bool> { ["guide-nav"] = true }, new MockEnvironmentVariables())
			.WithWebsiteSearchScriptUrl("https://example.test/search.js")
			.WithWafIntegrationUrl("https://example.test/waf.js")
			.With("page-feedback", true);

		flags.GuideNavEnabled.Should().BeTrue();
		flags.PageFeedbackEnabled.Should().BeTrue();
		flags.PrimaryNavEnabled.Should().BeFalse();
		flags.WebsiteSearchScriptUrl.Should().Be("https://example.test/search.js");
		flags.WafIntegrationUrl.Should().Be("https://example.test/waf.js");
	}

	[Test]
	public void With_EnvironmentVariableStillOverrides()
	{
		var environment = new MockEnvironmentVariables();
		environment.Set("FEATURE_PRIMARY_NAV", "false");

		new FeatureFlags([], environment).With("primary-nav", true).PrimaryNavEnabled.Should().BeFalse();
	}
}
