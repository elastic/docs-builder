// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Site.ApplicabilityBadges;
using Microsoft.AspNetCore.Html;

namespace Elastic.Documentation.Site.Components.Primitives.AppliesPopover;

/// <summary>One state of the applies-to badge: the <c>applies_to</c> value that produces it and the model the design system draws.</summary>
/// <param name="Product">The badge key, such as <c>Stack</c>.</param>
/// <param name="Spec">The <c>applies_to</c> value, such as <c>ga 9.1, beta 9.0</c>.</param>
public sealed record AppliesCase(string Product, string Spec, AppliesPopoverModel Model);

/// <summary>
/// Every state of the applies-to badge the syntax page describes, as models. The style guide draws them and a test renders the same
/// <c>applies_to</c> value through the real pipeline and compares, so an example cannot drift from what pages show. The versions
/// assume the Elastic Stack is at 9.2 (so 9.3 and 9.4 are unreleased), Elastic Cloud Enterprise at 4.1, and Serverless and Elastic Cloud
/// Hosted have no versions.
/// </summary>
public static class AppliesPopoverCases
{
	private sealed record Product(ApplicabilityMappings.ApplicabilityDefinition Definition, bool Versioned);

	private sealed record Lifecycle(string Word, ProductLifecycle Value)
	{
		public string Class => ProductLifecycleInfo.GetShortName(Value).ToLowerInvariant();
		public string Name => ProductLifecycleInfo.GetShortName(Value);
		public string Display => ProductLifecycleInfo.GetDisplayText(Value);
	}

	private sealed record Item(string Text, ProductLifecycle Lifecycle, bool Released = true);

	private static readonly Product Stack = new(ApplicabilityMappings.Stack, Versioned: true);
	private static readonly Product Serverless = new(ApplicabilityMappings.Serverless, Versioned: false);
	private static readonly Product Ech = new(ApplicabilityMappings.Ech, Versioned: false);
	private static readonly Product Ece = new(ApplicabilityMappings.Ece, Versioned: true);
	private static readonly Product Eck = new(ApplicabilityMappings.Eck, Versioned: true);
	private static readonly Product Self = new(ApplicabilityMappings.Self, Versioned: true);
	private static readonly Product ApmJava = new(ApplicabilityMappings.ApmAgentJava, Versioned: true);

	private static readonly Lifecycle[] Lifecycles =
	[
		new("ga", ProductLifecycle.GenerallyAvailable),
		new("preview", ProductLifecycle.TechnicalPreview),
		new("beta", ProductLifecycle.Beta),
		new("experimental", ProductLifecycle.Experimental),
		new("planned", ProductLifecycle.Planned),
		new("development", ProductLifecycle.Development),
		new("deprecated", ProductLifecycle.Deprecated),
		new("removed", ProductLifecycle.Removed),
		new("discontinued", ProductLifecycle.Discontinued),
		new("unavailable", ProductLifecycle.Unavailable)
	];

	/// <summary>Every lifecycle word, in the order the style guide shows them.</summary>
	public static IReadOnlyList<string> LifecycleWords { get; } = [.. Lifecycles.Select(l => l.Word)];

	public static IReadOnlyList<AppliesCase> All { get; } = Build();

	private static readonly Dictionary<(string Product, string Spec), AppliesCase> Index = All.ToDictionary(c => (c.Product, c.Spec));

	/// <summary>The model for an <c>applies_to</c> value of a product, in its inline form or the larger page-level form.</summary>
	public static AppliesPopoverModel Model(string product, string spec, bool block = false) =>
		Index.TryGetValue((product, spec), out var found)
			? found.Model with { Block = block }
			: throw new ArgumentException($"No example for {product}: {spec}");

	private static List<AppliesCase> Build()
	{
		var cases = new List<AppliesCase>();
		foreach (var lifecycle in Lifecycles)
		{
			cases.Add(Unversioned(lifecycle));
			cases.AddRange(Versions(lifecycle));
		}
		cases.AddRange(Planned());
		cases.AddRange(SeveralLifecycles());
		cases.AddRange(OtherProducts());
		return cases;
	}

	/// <summary>A lifecycle with no version: the badge is the product and the lifecycle, and the panel lists the lifecycle by name.</summary>
	private static AppliesCase Unversioned(Lifecycle lifecycle) =>
		Make(Stack, lifecycle.Word, [lifecycle.Value], Badge(lifecycle, version: null), new Item(lifecycle.Display, lifecycle.Value));

	/// <summary>The four version forms of one lifecycle: <c>x+</c>, a range with a released end, a range with an unreleased end, and <c>=x</c>.</summary>
	private static IEnumerable<AppliesCase> Versions(Lifecycle lifecycle)
	{
		var removed = lifecycle.Value == ProductLifecycle.Removed;
		var unavailable = lifecycle.Value == ProductLifecycle.Unavailable;

		string Since(string v) => removed ? $"Removed in {v}" : unavailable ? $"Unavailable since {v}" : $"{lifecycle.Display} since {v}";

		// A removal has no "or later" in its badge: `removed 9.1` shows 9.1, not 9.1+.
		yield return Make(
			Stack,
			$"{lifecycle.Word} 9.1",
			[lifecycle.Value],
			Badge(lifecycle, removed ? "9.1" : "9.1+"),
			new Item(Since("9.1"), lifecycle.Value)
		);
		yield return Make(
			Stack,
			$"{lifecycle.Word} 9.0-9.1",
			[lifecycle.Value],
			Badge(lifecycle, "9.0-9.1"),
			new Item(
				removed ? "Removed in 9.0" : unavailable ? "Unavailable from 9.0 to 9.1" : $"{lifecycle.Display} from 9.0 to 9.1",
				lifecycle.Value
			)
		);
		// The end of the range is not released, so the badge reads as "since".
		yield return Make(
			Stack,
			$"{lifecycle.Word} 9.1-9.3",
			[lifecycle.Value],
			Badge(lifecycle, "9.1+"),
			new Item(Since("9.1"), lifecycle.Value)
		);
		yield return Make(
			Stack,
			$"{lifecycle.Word} =9.1",
			[lifecycle.Value],
			Badge(lifecycle, "9.1"),
			new Item(removed ? "Removed in 9.1" : unavailable ? "Unavailable in 9.1" : $"{lifecycle.Display} in 9.1", lifecycle.Value)
		);
	}

	/// <summary>A version that is not released yet reads as planned.</summary>
	private static IEnumerable<AppliesCase> Planned()
	{
		yield return Planned("ga 9.4", ProductLifecycle.GenerallyAvailable, "Planned", "Planned");
		yield return Planned("preview 9.4", ProductLifecycle.TechnicalPreview, "Planned", "Planned");
		yield return Planned("deprecated 9.4", ProductLifecycle.Deprecated, "Deprecation planned", "Planned for deprecation");
		yield return Planned("removed 9.4", ProductLifecycle.Removed, "Removal planned", "Planned for removal");
	}

	private static AppliesCase Planned(string spec, ProductLifecycle value, string badgeText, string item)
	{
		var lifecycle = Lifecycles.First(l => l.Value == value);
		return Make(
			Stack,
			spec,
			[value],
			new BadgeFields(lifecycle.Class, lifecycle.Name, Version: null, badgeText, ShowLifecycleName: false, Multiple: false),
			new Item(item, value, Released: false)
		);
	}

	private static IEnumerable<AppliesCase> SeveralLifecycles()
	{
		var ga = Lifecycles[0];
		var beta = Lifecycles.First(l => l.Value == ProductLifecycle.Beta);
		var deprecated = Lifecycles.First(l => l.Value == ProductLifecycle.Deprecated);
		var removed = Lifecycles.First(l => l.Value == ProductLifecycle.Removed);
		ProductLifecycle[] gaBeta = [ProductLifecycle.GenerallyAvailable, ProductLifecycle.Beta];

		// The highest released lifecycle is the badge; the others are in the panel and the ellipsis says there are more.
		yield return Make(
			Stack,
			"ga 9.2, beta 9.0-9.1",
			gaBeta,
			Several(ga, "9.2+", showName: true),
			new Item("Generally available since 9.2", ProductLifecycle.GenerallyAvailable),
			new Item("Beta from 9.0 to 9.1", ProductLifecycle.Beta)
		);
		// GA is not released yet, so the badge falls back to the lifecycle before it, and GA stays out of the panel.
		yield return Make(
			Stack,
			"ga 9.4, beta 9.1",
			gaBeta,
			Several(beta, "9.1+", showName: true),
			new Item("Beta since 9.1", ProductLifecycle.Beta)
		);
		yield return Make(
			Stack,
			"deprecated 9.1, ga 8.0-9.0",
			[ProductLifecycle.Deprecated, ProductLifecycle.GenerallyAvailable],
			Several(deprecated, "9.1+", showName: true),
			new Item("Deprecated since 9.1", ProductLifecycle.Deprecated),
			new Item("Generally available from 8.0 to 9.0", ProductLifecycle.GenerallyAvailable)
		);
		yield return Make(
			Stack,
			"removed 9.1, deprecated 8.4-9.0",
			[ProductLifecycle.Removed, ProductLifecycle.Deprecated],
			Several(removed, "9.1", showName: true),
			new Item("Removed in 9.1", ProductLifecycle.Removed),
			new Item("Deprecated from 8.4 to 9.0", ProductLifecycle.Deprecated)
		);
		yield return Make(
			Stack,
			"removed 9.4, deprecated 9.1-9.3",
			[ProductLifecycle.Removed, ProductLifecycle.Deprecated],
			Several(deprecated, "9.1+", showName: true),
			new Item("Planned for removal", ProductLifecycle.Removed, Released: false),
			new Item("Deprecated since 9.1", ProductLifecycle.Deprecated)
		);
		// Nothing is released: the badge says Planned and the panel has no availability to list.
		yield return Make(
			Stack,
			"ga 9.4, beta 9.3",
			gaBeta,
			new BadgeFields(ga.Class, ga.Name, Version: null, "Planned", ShowLifecycleName: false, Multiple: true)
		);
	}

	/// <summary>Products without versions, and the other versioned ones.</summary>
	private static IEnumerable<AppliesCase> OtherProducts()
	{
		var ga = Lifecycles[0];
		var preview = Lifecycles[1];
		var unavailable = Lifecycles[^1];
		yield return Make(
			Serverless,
			"ga",
			[ProductLifecycle.GenerallyAvailable],
			Badge(ga, null),
			new Item("Generally available", ProductLifecycle.GenerallyAvailable)
		);
		yield return Make(
			Serverless,
			"preview",
			[ProductLifecycle.TechnicalPreview],
			Badge(preview, null),
			new Item("Preview", ProductLifecycle.TechnicalPreview)
		);
		yield return Make(
			Ech,
			"ga",
			[ProductLifecycle.GenerallyAvailable],
			Badge(ga, null),
			new Item("Generally available", ProductLifecycle.GenerallyAvailable)
		);
		yield return Make(
			Ech,
			"preview",
			[ProductLifecycle.TechnicalPreview],
			Badge(preview, null),
			new Item("Preview", ProductLifecycle.TechnicalPreview)
		);
		yield return Make(
			Ece,
			"ga 4.0",
			[ProductLifecycle.GenerallyAvailable],
			Badge(ga, "4.0+"),
			new Item("Generally available since 4.0", ProductLifecycle.GenerallyAvailable)
		);
		yield return Make(
			Self,
			"ga 9.1",
			[ProductLifecycle.GenerallyAvailable],
			Badge(ga, "9.1+"),
			new Item("Generally available since 9.1", ProductLifecycle.GenerallyAvailable)
		);
		yield return Make(
			Eck,
			"unavailable",
			[ProductLifecycle.Unavailable],
			Badge(unavailable, null),
			new Item("Unavailable", ProductLifecycle.Unavailable)
		);
		yield return Make(
			ApmJava,
			"ga 1.2, beta 1.0-1.1",
			[ProductLifecycle.GenerallyAvailable, ProductLifecycle.Beta],
			Several(ga, "1.2+", showName: true),
			new Item("Generally available since 1.2", ProductLifecycle.GenerallyAvailable),
			new Item("Beta from 1.0 to 1.1", ProductLifecycle.Beta)
		);
	}

	private sealed record BadgeFields(string Class, string Name, string? Version, string? Text, bool ShowLifecycleName, bool Multiple);

	/// <summary>A released lifecycle: GA shows its version only, any other lifecycle shows its name too.</summary>
	private static BadgeFields Badge(Lifecycle lifecycle, string? version) =>
		new(
			lifecycle.Class,
			lifecycle.Name,
			version,
			Text: null,
			ShowLifecycleName: lifecycle.Value != ProductLifecycle.GenerallyAvailable,
			Multiple: false
		);

	/// <summary>With several lifecycles the name is always shown, so the version is not read as belonging to every one.</summary>
	private static BadgeFields Several(Lifecycle lifecycle, string version, bool showName) =>
		new(lifecycle.Class, lifecycle.Name, version, Text: null, ShowLifecycleName: showName, Multiple: true);

	private static AppliesCase Make(Product product, string spec, ProductLifecycle[] all, BadgeFields badge, params Item[] items)
	{
		var info = ProductDescriptions.GetProductInfo(product.Definition.VersioningSystemId);
		var name = product.Definition.DisplayName.Replace("&nbsp;", " ");
		var allNegative = all.All(
			l =>
				l is ProductLifecycle.Unavailable or ProductLifecycle.Removed or ProductLifecycle.Deprecated or ProductLifecycle.Discontinued
		);
		var showNote = info is { IncludeVersionNote: true } && product.Versioned;
		var model = new AppliesPopoverModel
		{
			Product = product.Definition.Key,
			LifecycleClass = badge.Class,
			LifecycleName = badge.Name,
			Version = badge.Version,
			LifecycleText = badge.Text,
			ShowLifecycleName = badge.ShowLifecycleName,
			ShowVersion = !string.IsNullOrEmpty(badge.Version),
			HasMultipleLifecycles = badge.Multiple,
			Popover = new AppliesPopoverContent
			{
				ProductDescription = info is null ? null : new HtmlString(info.Description),
				Availability =
				[
					.. items.Select(
						i => new AvailabilityItem(
							i.Text,
							LifecycleDescriptions.GetDescriptionWithProduct(i.Lifecycle, i.Released, name),
							ProductLifecycleInfo.GetShortName(i.Lifecycle).ToLowerInvariant()
						)
					)
				],
				AdditionalInfo = allNegative ? null : info?.AdditionalAvailabilityInfo,
				VersionNote = showNote ? new HtmlString(ProductDescriptions.VersionNote) : null
			}
		};
		return new AppliesCase(product.Definition.Key, spec, model);
	}
}
