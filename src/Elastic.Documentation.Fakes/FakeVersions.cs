// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Catalog;
using Elastic.Documentation.Versions;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// Versions that come from the seed: where each versioning system is now, and which system each product follows. The same seed gives
/// the same catalog, so the badges of <c>applies_to</c> say released or planned for the same pages in every run.
/// </summary>
public static class FakeVersions
{
	private static readonly VersioningSystemId[] ProductSystems =
	[
		VersioningSystemId.Stack,
		VersioningSystemId.Stack,
		VersioningSystemId.Stack,
		VersioningSystemId.Ece,
		VersioningSystemId.Self,
		VersioningSystemId.Ecs
	];

	/// <summary>Every well-known system at version 9.0.0 (serverless at 1.0.0), as a world without chosen versions builds with.</summary>
	public static VersioningSystemCatalog Fixed { get; } = Build(_ => (9, 0));

	/// <summary>Every well-known system with a current version between 9.0 and 9.4, chosen from the seed. Serverless stays at 1.0.0.</summary>
	public static VersioningSystemCatalog For(int seed) => Build(id => (9, FakeText.RandomFor(seed, id.Value, 0, -7).Next(5)));

	/// <summary>The system a product follows: mostly the stack.</summary>
	public static VersioningSystemId SystemOf(int seed, string product) =>
		ProductSystems[FakeText.RandomFor(seed, product, 0, -8).Next(ProductSystems.Length)];

	private static VersioningSystemCatalog Build(Func<VersioningSystemId, (int Major, int Minor)> current) =>
		new()
		{
			VersioningSystems = VersioningSystemId
				.GetWellKnown()
				.Where(id => id != VersioningSystemId.None)
				.ToDictionary(id => id, id =>
				{
					var (major, minor) = id == VersioningSystemId.Serverless ? (1, 0) : current(id);
					return new VersioningSystem
					{
						Id = id,
						Current = new SemVersion(major, minor, 0),
						Base = id == VersioningSystemId.Serverless ? new SemVersion(1, 0, 0) : new SemVersion(9, 0, 0)
					};
				})
		};
}
