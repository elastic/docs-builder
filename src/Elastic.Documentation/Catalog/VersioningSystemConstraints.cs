// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Nullean.Entities;

namespace Elastic.Documentation.Catalog;

/// <summary>
/// Every rule a <see cref="VersioningSystemCatalog"/> must satisfy, in the order they are reported. <c>versions.yml</c> is docs-builder's own
/// embedded configuration, so these are warnings and hints for this repository's tests and for the assembler build, not for a consumer's build.
/// </summary>
[Constraints<VersioningSystemCatalog>]
public static partial class VersioningSystemConstraints
{
	public static readonly Constraint<VersioningSystemCatalog> BaseNotAfterCurrent = Constraints<VersioningSystemCatalog>
		.Each(
			SystemsOf,
			v => !(v.Base > v.Current),
			v => $"Versioning system '{v.Id}' has base {v.Base}, which is after its current version {v.Current}."
		)
		.WithSeverity(Severity.Warning)
		.Describe("A versioning system's base version is not after its current version.");

	/// <remarks>The <see cref="VersioningSystemId.None"/> sentinel is not a key of versions.yml and is exempt.</remarks>
	public static readonly Constraint<VersioningSystemCatalog> VersioningSystemsComplete = Constraints<VersioningSystemCatalog>
		.References(
			_ => VersioningSystemId.GetWellKnown().Where(id => id != VersioningSystemId.None),
			id => Enumerable.Repeat(id, 1),
			m => m.VersioningSystems?.Keys ?? [],
			describe: (_, id) => $"Versioning system '{id}' is not defined in versions.yml, so looking it up throws."
		)
		.WithSeverity(Severity.Warning)
		.Describe("G90: Every well-known versioning system id has an entry in versions.yml; a missing one fails only when it is looked up.");

	public static readonly Constraint<VersioningSystemCatalog> VersionlessBaseMatchesCurrent = Constraints<VersioningSystemCatalog>
		.Each(
			SystemsOf,
			v => !(v.IsVersionless && v.Base.Major < VersioningSystem.VersionlessSentinel),
			v =>
				$"Versioning system '{v.Id}' is versionless (current {v.Current}) but has a real base {v.Base}; a versionless system uses the {VersioningSystem.VersionlessSentinel} sentinel for both."
		)
		.WithSeverity(Severity.Hint)
		.Describe("G91: A versionless system (current major at or above the sentinel) also has the sentinel as its base.");

	public static readonly Constraint<VersioningSystemCatalog> VersioningSystemKeyMatchesId = Constraints<VersioningSystemCatalog>
		.KeysMatch(
			m => m.VersioningSystems?.Where(kv => kv.Value is not null) ?? [],
			v => v.Id,
			message: "a versioning system is stored under another system's id, so looking up one id returns the other's versions."
		)
		.WithSeverity(Severity.Warning)
		.Describe("G92: Each versioning system is stored under its own id: the key and the system's Id are the same value stored twice.");

	// A catalog built by hand may hold a null where the types forbid one; a loaded catalog never does, so this changes no finding.
	private static IEnumerable<VersioningSystem> SystemsOf(VersioningSystemCatalog catalog) =>
		catalog.VersioningSystems?.Values.Where(v => v is not null) ?? [];
}
