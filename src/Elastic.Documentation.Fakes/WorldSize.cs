// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Fakes;

/// <summary>How much a generated world holds; every size is deterministic for a seed.</summary>
public enum WorldSize
{
	Small,
	Medium,
	Large,
	ExtraLarge
}

/// <summary>The numbers behind a <see cref="WorldSize"/>: <see cref="Products"/> includes the products a caller declares.</summary>
public sealed record WorldShape(
	int Products,
	int PagesPerRepository,
	int SectionsPerPage,
	int CrossLinksPerPage,
	int NarrativeDepth,
	int GuideSections
)
{
	public static WorldShape For(WorldSize size) => size switch
	{
		WorldSize.Small => new WorldShape(3, 4, 2, 1, 3, 2),
		WorldSize.Medium => new WorldShape(10, 12, 3, 2, 5, 3),
		WorldSize.Large => new WorldShape(40, 40, 4, 3, 8, 4),
		WorldSize.ExtraLarge => new WorldShape(150, 120, 5, 3, 8, 5),
		_ => throw new ArgumentOutOfRangeException(nameof(size), size, "Unknown world size.")
	};
}
