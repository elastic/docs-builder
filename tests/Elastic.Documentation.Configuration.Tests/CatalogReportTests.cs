// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using AwesomeAssertions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Testing;
using Elastic.Documentation.Versions;
using Microsoft.Extensions.Logging.Abstractions;
using Nullean.Snapshots;

namespace Elastic.Documentation.Configuration.Tests;

/// <summary>What the rules of <c>versions.yml</c> and <c>products.yml</c> find, on hand-built catalogs, and that the real files find nothing.</summary>
public class CatalogReportTests
{
	private static VersioningSystem System(VersioningSystemId id, SemVersion baseVersion, SemVersion current) =>
		new() { Id = id, Base = baseVersion, Current = current };

	private static readonly VersioningSystem Stack = System(VersioningSystemId.Stack, new SemVersion(1, 0, 0), new SemVersion(2, 0, 0));

	private static Dictionary<VersioningSystemId, VersioningSystem> Complete() =>
		VersioningSystemId
			.GetWellKnown()
			.Where(id => id != VersioningSystemId.None)
			.ToDictionary(id => id, id => System(id, new SemVersion(1, 0, 0), new SemVersion(2, 0, 0)));

	private static string Findings(Dictionary<VersioningSystemId, VersioningSystem> systems) =>
		new VersioningSystemCatalog { VersioningSystems = systems }.Check("versions.yml").Findings.ToSnapshotText();

	private static ProductCatalog Products(params Product[] products) =>
		new() { Products = products.ToFrozenDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase) };

	[Test]
	public void VersioningSystems_Complete_ReportNothing() => Findings(Complete()).Should().MatchInlineSnapshot("");

	[Test]
	public void BaseAfterCurrent_IsAWarning()
	{
		var systems = Complete();
		systems[VersioningSystemId.Stack] = System(VersioningSystemId.Stack, new SemVersion(9, 0, 0), new SemVersion(8, 0, 0));

		Findings(systems)
			.Should()
			.MatchInlineSnapshot("warning versions.yml Versioning system 'stack' has base 9.0.0, which is after its current version 8.0.0.");
	}

	[Test]
	public void MissingWellKnownId_IsAWarning()
	{
		var systems = Complete();
		_ = systems.Remove(VersioningSystemId.Stack);

		Findings(systems)
			.Should()
			.MatchInlineSnapshot("warning versions.yml Versioning system 'stack' is not defined in versions.yml, so looking it up throws.");
	}

	[Test]
	public void NoneId_IsNotRequiredInVersionsYml() => Complete().ContainsKey(VersioningSystemId.None).Should().BeFalse();

	[Test]
	public void VersionlessSystemWithARealBase_IsAHint()
	{
		var systems = Complete();
		systems[VersioningSystemId.Cloud] = System(
			VersioningSystemId.Cloud,
			new SemVersion(1, 0, 0),
			new SemVersion(VersioningSystem.VersionlessSentinel, 0, 0)
		);

		Findings(systems)
			.Should()
			.MatchInlineSnapshot(
				"hint versions.yml Versioning system 'cloud' is versionless (current 99999.0.0) but has a real base 1.0.0; a versionless system uses the 99999 sentinel for both."
			);
	}

	[Test]
	public void SystemStoredUnderAnotherId_IsAWarning()
	{
		var systems = Complete();
		systems[VersioningSystemId.Stack] = System(VersioningSystemId.Ece, new SemVersion(1, 0, 0), new SemVersion(2, 0, 0));

		Findings(systems)
			.Should()
			.MatchInlineSnapshot(
				"warning versions.yml a versioning system is stored under another system's id, so looking up one id returns the other's versions."
			);
	}

	[Test]
	public void ProductKeyedByAnotherId_IsAWarning()
	{
		var catalog = new ProductCatalog
		{
			Products = new Dictionary<string, Product>
			{
				["kibana"] = new() { Id = "Kibana", DisplayName = "Kibana", VersioningSystem = Stack }
			}.ToFrozenDictionary()
		};

		catalog
			.Check("products.yml")
			.Findings
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("warning products.yml a product is keyed by an id other than its own.");
	}

	[Test]
	public void ProductWithoutDisplayName_IsAWarning() =>
		Products(new Product { Id = "kibana", DisplayName = " ", VersioningSystem = Stack })
			.Check("products.yml")
			.Findings
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot("warning products.yml Product 'kibana' has no 'display' name; it defaults to an empty string.");

	// Known gaps in the real versions.yml, tolerated until their own change declares them. This list only shrinks: the test fails once
	// versions.yml declares one of them, so the entry has to go.
	private static readonly string[] KnownUndeclaredIds = ["apm-agent-android", "apm-agent-ios"];

	// this repository's smoke test builds its docs with --strict, and a warning in the assembler build would fail it
	[Test]
	public void ReportFindings_RealConfigFiles_ReportsNothingBeyondTheKnownGaps()
	{
		var provider = new ConfigurationFileProvider(new NullLoggerFactory(), new ConfigurationFileSystem());
		var catalog = CatalogLoader.Load(provider).OrThrow();
		var collector = new CapturingDiagnosticsCollector();

		CatalogLoader.ReportFindings(catalog, provider, collector);

		var tolerated = KnownUndeclaredIds.Select(
			id => $"Versioning system '{id}' is not defined in versions.yml, so looking it up throws."
		).ToList();
		var others = collector.Captured.Where(d => !tolerated.Contains(d.Message)).ToList();
		var gaps = collector.Captured.Count - others.Count;
		gaps.Should().Be(KnownUndeclaredIds.Length, "versions.yml declares one of the known gaps now: remove it from KnownUndeclaredIds");
		others.Where(d => d.Severity is Severity.Warning or Severity.Error).Should().BeEmpty();
		others.ToSnapshotText().Should().MatchInlineSnapshot("");
	}
}
