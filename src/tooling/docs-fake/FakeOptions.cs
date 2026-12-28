// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using Elastic.Documentation.Fakes;

namespace Documentation.Fake;

/// <summary>How the links between products run.</summary>
public enum LinksChoice
{
	Mesh,
	Chain,
	Hub,
	Clusters,
	Islands
}

/// <summary>How pages sit in the table of contents.</summary>
public enum NavigationChoice
{
	Nested,
	Flat,
	Wide,
	Foldered,
	Deep,
	Realistic
}

/// <summary>A mistake to put into the assembled world, to see it reported.</summary>
public enum BrokenChoice
{
	None,
	DanglingCrossLink,
	MissingAnchor,
	BadRedirect
}

/// <summary>What a person chose about the world: the same for the landing page, the query string and the command line.</summary>
public sealed record FakeOptions(
	WorldSize Size,
	int Seed,
	LinksChoice Links,
	NavigationChoice Navigation,
	bool Versioned,
	BrokenChoice Broken,
	bool NavigationPreview = false,
	SyntaxMode Syntax = SyntaxMode.Some,
	bool Api = true,
	bool RandomVersions = true,
	bool Layouts = true
)
{
	public static FakeOptions Default { get; } = new(
		WorldSize.Medium,
		1,
		LinksChoice.Mesh,
		NavigationChoice.Nested,
		false,
		BrokenChoice.None
	);

	public static WorldSize SizeOf(bool small, bool large, bool extraLarge) => (small, large, extraLarge) switch
	{
		(true, _, _) => WorldSize.Small,
		(_, _, true) => WorldSize.ExtraLarge,
		(_, true, _) => WorldSize.Large,
		_ => WorldSize.Medium
	};

	/// <summary>Reads the options a form sent, taking <paramref name="fallback"/> for what is missing or unknown.</summary>
	public static FakeOptions FromQuery(Func<string, string?> query, FakeOptions fallback) =>
		new(
			Enum.TryParse<WorldSize>(query("size"), true, out var size) ? size : fallback.Size,
			int.TryParse(query("seed"), CultureInfo.InvariantCulture, out var seed) ? seed : fallback.Seed,
			Enum.TryParse<LinksChoice>(query("links"), true, out var links) ? links : fallback.Links,
			Enum.TryParse<NavigationChoice>(query("navigation"), true, out var navigation) ? navigation : fallback.Navigation,
			query("versioned") is "on" or "true",
			Enum.TryParse<BrokenChoice>(query("broken"), true, out var broken) ? broken : fallback.Broken,
			query("preview") is "on" or "true",
			Enum.TryParse<SyntaxMode>(query("syntax"), true, out var syntax) ? syntax : fallback.Syntax,
			query("api") is "on" or "true",
			query("randomVersions") is "on" or "true",
			query("layouts") is "on" or "true"
		);

	/// <summary>The world these options describe. A build that cannot resolve links between products takes <paramref name="crossLinks"/> false.</summary>
	public FakeWorld Build(bool crossLinks)
	{
		var builder = FakeWorldBuilder
			.Create()
			.Size(Size)
			.Seed(Seed)
			.Links(crossLinks ? LinksOf(Links) : LinkTopology.Islands)
			.Navigation(NavigationOf(Navigation, Size));
		if (Versioned)
			_ = builder.Versioned();
		_ = builder.Syntax(Syntax);
		if (Layouts)
			_ = builder.Layouts();
		if (RandomVersions)
			_ = builder.RandomVersions();
		if (NavigationPreview)
			_ = builder.NavigationPreview();
		if (crossLinks && Api)
			_ = builder.Api();
		if (crossLinks && Broken != BrokenChoice.None)
			_ = builder.Broken(FaultOf(Broken));
		return builder.Build();
	}

	private static LinkTopology LinksOf(LinksChoice links) => links switch
	{
		LinksChoice.Chain => LinkTopology.Chain,
		LinksChoice.Hub => LinkTopology.HubAndSpoke(),
		LinksChoice.Clusters => LinkTopology.Clusters(3),
		LinksChoice.Islands => LinkTopology.Islands,
		_ => LinkTopology.Mesh
	};

	private static NavigationShape NavigationOf(NavigationChoice navigation, WorldSize size) => navigation switch
	{
		NavigationChoice.Nested =>
			NavigationShape.Nested(size switch
			{
				WorldSize.Small => 3,
				WorldSize.Medium => 4,
				_ => 6
			}),
		NavigationChoice.Wide => NavigationShape.Wide(40),
		NavigationChoice.Foldered => NavigationShape.Foldered(3),
		NavigationChoice.Deep => NavigationShape.Deep(3),
		NavigationChoice.Realistic => NavigationShape.Realistic,
		_ => NavigationShape.Flat
	};

	private static Fault FaultOf(BrokenChoice broken) => broken switch
	{
		BrokenChoice.DanglingCrossLink => Fault.DanglingCrossLink,
		BrokenChoice.MissingAnchor => Fault.MissingAnchor,
		_ => Fault.BadRedirect
	};
}
