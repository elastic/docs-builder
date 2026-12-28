// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Testing;
using Elastic.Markdown.Myst.Directives.Hub;
using Nullean.Snapshots;

namespace Elastic.Markdown.Tests.Directives;

[InheritsTests]
public class WhatsNewCentralConfigLoadedTests() : DirectiveTest<WhatsNewBlock>("""
:::{whats-new}
:product: kibana
:::
""")
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) =>
		fileSystem.AddFile(
			"docs/hub-whats-new.yml",
			"""
			products:
			  kibana:
			    title: What's new in Kibana
			    id: whats-new-kibana
			"""
		);

	[Test]
	public void ReadsTheProductEntry() => Block!.Data.Title.Should().Be("What's new in Kibana");

	[Test]
	public void HasNoDiagnostics() => Collector.Diagnostics.ToSnapshotText().Should().MatchInlineSnapshot("");
}

[InheritsTests]
public class WhatsNewCentralConfigMissingFileTests() : DirectiveTest<WhatsNewBlock>("""
:::{whats-new}
:product: kibana
:::
""")
{
	[Test]
	public void EmitsNotFound() =>
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/docs/index.md:3 {whats-new} :product: 'kibana' was not found in hub-whats-new.yml at the root of this documentation set."
			);
}

[InheritsTests]
public class WhatsNewCentralConfigMissingProductTests() : DirectiveTest<WhatsNewBlock>("""
:::{whats-new}
:product: kibana
:::
""")
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) =>
		fileSystem.AddFile("docs/hub-whats-new.yml", "products:\n  elasticsearch:\n    title: What's new in Elasticsearch\n");

	[Test]
	public void EmitsNotFound() =>
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/docs/index.md:3 {whats-new} :product: 'kibana' was not found in hub-whats-new.yml at the root of this documentation set."
			);
}

[InheritsTests]
public class WhatsNewCentralConfigUnreadableTests() : DirectiveTest<WhatsNewBlock>("""
:::{whats-new}
:product: kibana
:::
""")
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) =>
		fileSystem.AddFile("docs/hub-whats-new.yml", "products: [unclosed");

	[Test]
	public void EmitsOnlyTheParseError() =>
		Collector
			.Diagnostics
			.ToSnapshotText(firstLineOnly: true)
			.Should()
			.MatchInlineSnapshot(
				"""
		error {repo}/docs/hub-whats-new.yml Unable to parse hub-whats-new.yml: {repo}/docs/hub-whats-new.yml: (Lin: 0, Col: 10, Chr: 10) - (Lin: 0, Col: 11, Chr: 11): Expected a StartMapping token but found 'StartSequence'.
		error {repo}/docs/hub-whats-new.yml Unable to parse hub-whats-new.yml: {repo}/docs/hub-whats-new.yml: (Lin: 0, Col: 10, Chr: 10) - (Lin: 0, Col: 11, Chr: 11): Expected a StartMapping token but found 'StartSequence'.
		"""
			);
}

[InheritsTests]
public class WhatsNewCentralConfigNullProductsTests() : DirectiveTest<WhatsNewBlock>("""
:::{whats-new}
:product: kibana
:::
""")
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) => fileSystem.AddFile("docs/hub-whats-new.yml", "products:\n");

	[Test]
	public void ExplainsThatTheFileDefinesNoProducts() =>
		Collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"error {repo}/docs/index.md:3 {whats-new} :product: 'kibana' cannot be resolved: hub-whats-new.yml at the root of this documentation set defines no `products`."
			);
}
