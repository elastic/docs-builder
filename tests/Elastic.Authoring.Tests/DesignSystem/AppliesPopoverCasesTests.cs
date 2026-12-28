// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Site.ApplicabilityBadges;
using Elastic.Documentation.Site.Components.Primitives.AppliesPopover;
using Elastic.Documentation.Versions;
using RazorSlices;

namespace Elastic.Authoring.Tests.DesignSystem;

/// <summary>
/// The style guide draws the applies-to badge from <see cref="AppliesPopoverCases"/>. Each case also says which <c>applies_to</c> value it
/// stands for, so this renders that value through the same pipeline a page uses and compares the HTML: an example cannot show a state the
/// build does not produce.
/// </summary>
public class AppliesPopoverCasesTests
{
	private static VersioningSystem System(VersioningSystemId id, SemVersion current) =>
		new() { Id = id, Base = current, Current = current };

	private static readonly VersioningSystemCatalog Catalog = new()
	{
		VersioningSystems = new Dictionary<VersioningSystemId, VersioningSystem>
		{
			[VersioningSystemId.Stack] = System(VersioningSystemId.Stack, new SemVersion(9, 2, 0)),
			[VersioningSystemId.Self] = System(VersioningSystemId.Self, new SemVersion(9, 2, 0)),
			[VersioningSystemId.Ece] = System(VersioningSystemId.Ece, new SemVersion(4, 1, 0)),
			[VersioningSystemId.Eck] = System(VersioningSystemId.Eck, new SemVersion(3, 1, 0)),
			[VersioningSystemId.ApmAgentJava] = System(VersioningSystemId.ApmAgentJava, new SemVersion(1, 50, 0)),
			[VersioningSystemId.Ess] = System(VersioningSystemId.Ess, AllVersions.Instance),
			[VersioningSystemId.Serverless] = System(VersioningSystemId.Serverless, AllVersions.Instance)
		}
	};

	public static IEnumerable<(string Product, string Spec)> Cases() => AppliesPopoverCases.All.Select(c => (c.Product, c.Spec));

	/// <summary>The cast to <see cref="AppliesCollection"/> refuses a hint, and the lifecycles planned, development and discontinued report one.</summary>
	private static AppliesCollection Parse(string spec)
	{
		var diagnostics = new List<(Severity, string)>();
		AppliesCollection.TryParse(spec, diagnostics, out var applies).Should().BeTrue($"{spec} parses");
		diagnostics.Where(d => d.Item1 != Severity.Hint).Should().BeEmpty($"{spec} has no errors or warnings");
		return applies!;
	}

	private static ApplicableTo AppliesTo(string product, string spec)
	{
		var applies = Parse(spec);
		return product switch
		{
			"Stack" => new ApplicableTo { Stack = applies },
			"Serverless" =>
				new ApplicableTo
				{
					Serverless = new ServerlessProjectApplicability
					{
						Elasticsearch = applies,
						Observability = applies,
						Security = applies,
						VectorDatabase = applies
					}
				},
			"ECH" => new ApplicableTo { Deployment = new DeploymentApplicability { Ess = applies } },
			"ECE" => new ApplicableTo { Deployment = new DeploymentApplicability { Ece = applies } },
			"ECK" => new ApplicableTo { Deployment = new DeploymentApplicability { Eck = applies } },
			"Self-managed" => new ApplicableTo { Deployment = new DeploymentApplicability { Self = applies } },
			"APM Agent Java" => new ApplicableTo { ProductApplicability = new ProductApplicability { ApmAgentJava = applies } },
			_ => throw new ArgumentException($"No applies_to key for {product}")
		};
	}

	private static async Task<string> RenderAsync(RazorSlice slice)
	{
		await using var writer = new StringWriter();
		await slice.RenderAsync(writer);
		return writer.ToString();
	}

	private static Task<string> PageAsync(string product, string spec, bool inline) =>
		RenderAsync(ApplicableToComponent.Create(new ApplicableToViewModel
		{
			AppliesTo = AppliesTo(product, spec),
			Inline = inline,
			VersionsConfig = Catalog,
			DesignSystem = true
		}));

	[Test]
	[MethodDataSource(nameof(Cases))]
	public async Task Case_RendersLikeAPageWithThatAppliesTo((string Product, string Spec) c)
	{
		var expected = await RenderAsync(_AppliesPopover.Create(AppliesPopoverCases.Model(c.Product, c.Spec)));

		var actual = await PageAsync(c.Product, c.Spec, inline: true);

		actual.Trim().Should().Be(expected.Trim());
	}

	[Test]
	[MethodDataSource(nameof(Cases))]
	public async Task Case_PageLevel_IsTheSameBadgeInItsLargerForm((string Product, string Spec) c)
	{
		var expected = await RenderAsync(_AppliesPopover.Create(AppliesPopoverCases.Model(c.Product, c.Spec, block: true)));

		var actual = await PageAsync(c.Product, c.Spec, inline: false);

		actual.Should().Contain(expected.Trim());
	}

	[Test]
	public void LifecycleWords_CoverEveryLifecycle() =>
		AppliesPopoverCases.LifecycleWords.Count.Should().Be(Enum.GetValues<ProductLifecycle>().Length);
}
