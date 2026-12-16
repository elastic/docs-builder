// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Testing;
using Elastic.Markdown.Myst.Directives.Settings;
using Elastic.Markdown.Tests.Directives;
using Nullean.Snapshots;

namespace Elastic.Markdown.Tests.SettingsInclusion;

[InheritsTests]
public class UnparsableSettingsFileTests() : DirectiveTest<SettingsBlock>("""
:::{settings} _settings/broken.yml
:::
""")
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) =>
		fileSystem.AddFile("docs/_settings/broken.yml", "groups: [unclosed");

	// The anchors and the table of contents read the file on the minimal parse, which suppresses diagnostics; the renderer reports the error once.
	[Test]
	public void ReportsOneErrorFromTheRenderer() =>
		Collector
			.Diagnostics
			.ToSnapshotText(firstLineOnly: true)
			.Should()
			.MatchInlineSnapshot("error {repo}/docs/index.md:3 Can not be parsed as a valid settings file");
}

[InheritsTests]
public class MissingSettingsFileTests() : DirectiveTest<SettingsBlock>("""
:::{settings} _settings/absent.yml
:::
""")
{
	[Test]
	public void ReportsOnlyThatTheFileDoesNotExist() =>
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("error {repo}/docs/index.md:3 `{repo}/docs/_settings/absent.yml` does not exist.");
}
