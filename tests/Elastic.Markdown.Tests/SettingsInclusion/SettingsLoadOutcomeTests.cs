// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Markdown.Myst.Directives.Settings;
using Elastic.Markdown.Tests.Directives;

namespace Elastic.Markdown.Tests.SettingsInclusion;

[InheritsTests]
public class SettingsLoadedExposesItsAnchorsAndToc() : DirectiveTest<SettingsBlock>("""
:::{settings} _settings/loaded.yml
:::
""")
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) =>
		fileSystem.AddFile(
			"docs/_settings/loaded.yml",
			"""
			groups:
			  - group: General settings
			    settings:
			      - setting: xpack.example.enabled
			        description: Turns the example on.
			        datatype: bool
			"""
		);

	[Test]
	public void ExposesTheSettingIds() => Block!.GeneratedAnchors.Should().Contain("xpack-example-enabled");

	[Test]
	public void ExposesTheGroupInTheToc() => Block!.GeneratedTableOfContent.Should().NotBeEmpty();
}

[InheritsTests]
public class SettingsUnreadableExposesNothing() : DirectiveTest<SettingsBlock>("""
:::{settings} _settings/broken.yml
:::
""")
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) => fileSystem.AddFile("docs/_settings/broken.yml", "*Hello world*");

	[Test]
	public void ExposesNoAnchorsAndNoToc()
	{
		Block!.GeneratedAnchors.Should().BeEmpty();
		Block.GeneratedTableOfContent.Should().BeEmpty();
	}
}

[InheritsTests]
public class SettingsMissingExposesNothing() : DirectiveTest<SettingsBlock>("""
:::{settings} _settings/missing.yml
:::
""")
{
	[Test]
	public void ExposesNoAnchorsAndNoToc()
	{
		Block!.GeneratedAnchors.Should().BeEmpty();
		Block.GeneratedTableOfContent.Should().BeEmpty();
	}
}
