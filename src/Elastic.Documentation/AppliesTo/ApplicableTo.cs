// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections;
using System.Text;
using System.Text.Json.Serialization;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Search.Contract;
using Elastic.Documentation.Versions;
using SharpYaml.Serialization;

namespace Elastic.Documentation.AppliesTo;

/// Use to collect diagnostics during YAML parsing where we do not have access to the current diagnostics collector
public class ApplicabilityDiagnosticsCollection : IEquatable<ApplicabilityDiagnosticsCollection>, IReadOnlyCollection<(Severity, string)>
{
	private readonly List<(Severity, string)> _list = [];

	public ApplicabilityDiagnosticsCollection(IEnumerable<(Severity, string)> warnings) => _list.AddRange(warnings);

	public bool Equals(ApplicabilityDiagnosticsCollection? other) => other != null && _list.SequenceEqual(other._list);

	public IEnumerator<(Severity, string)> GetEnumerator() => _list.GetEnumerator();

	public override bool Equals(object? obj) => Equals(obj as ApplicabilityDiagnosticsCollection);

	public override int GetHashCode() => _list.GetHashCode();
	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	public int Count => _list.Count;
}

public interface IApplicableToElement
{
	ApplicableTo? AppliesTo { get; }
}

/// <summary>The <c>applies_to</c> block of a page, section or toc entry: which stack, serverless, deployment and product versions a piece of documentation applies to, and in which lifecycle.</summary>
/// <remarks>
/// Constructed with <c>ApplicableToYamlConverter</c> or <c>ApplicableToJsonConverter</c>.
/// Optional members are <c>internal init</c>: only tests (<c>InternalsVisibleTo</c>) can set them.
/// </remarks>
[JsonConverter(typeof(ApplicableToJsonConverter))]
public record ApplicableTo : Nullean.Entities.IHaveConstraints<ApplicableTo>
{
	[YamlIgnore]
	public static Nullean.Entities.ConstraintSet<ApplicableTo> Constraints => ApplicableToConstraints.All;

	public AppliesCollection? Stack { get; internal init; }

	public DeploymentApplicability? Deployment { get; internal init; }

	public ServerlessProjectApplicability? Serverless { get; internal init; }

	public AppliesCollection? Product { get; internal init; }

	public AppliesCollection? Cloud { get; internal init; }

	public ProductApplicability? ProductApplicability { get; internal init; }

	/// <summary>
	/// Every key this block holds, in the order every output writes them. The one enumeration of the keys: the Elasticsearch document, the JSON writer, <c>ToString</c>
	/// and the model rules read it, and the table behind it is <see cref="ApplicabilityKeys.All"/>.
	/// </summary>
	[JsonIgnore]
	[YamlIgnore]
	public IEnumerable<ApplicabilityEntry> Entries
	{
		get
		{
			foreach (var key in ApplicabilityKeys.All)
			{
				if (key.Get(this) is { } items)
					yield return new ApplicabilityEntry(key.Group, key.Key, key.WireName, items, key.Versionless);
			}
		}
	}

	[JsonIgnore]
	public ApplicabilityDiagnosticsCollection? Diagnostics { get; internal init; }

	// Static singletons, not YAML members — the source generator doesn't filter static properties
	// on its own, so these must be explicitly ignored to avoid CS0176 in the generated (de)serializer.
	[YamlIgnore]
	public static ApplicableTo All { get; } = new()
	{
		Stack = AppliesCollection.GenerallyAvailable,
		Serverless = ServerlessProjectApplicability.All,
		Deployment = DeploymentApplicability.All,
		Product = AppliesCollection.GenerallyAvailable
	};

	/// <summary>Only the stack applicability: the block <c>stack: &lt;lifecycle&gt; &lt;version&gt;</c> declares.</summary>
	public static ApplicableTo ForStack(AppliesCollection stack) => new() { Stack = stack };

	/// <summary>Only the stack applicability, of one lifecycle (<paramref name="version"/> null means every version).</summary>
	public static ApplicableTo ForStack(ProductLifecycle lifecycle, VersionSpec? version) =>
		ForStack(AppliesCollection.Of([new Applicability { Lifecycle = lifecycle, Version = version }]));

	/// <summary>
	/// The same applicability once its parse diagnostics were reported: a reader collects them where it has no collector, the renderer reports them
	/// and drops them so they are not reported again.
	/// </summary>
	public ApplicableTo WithoutDiagnostics() => this with { Diagnostics = null };

	private static readonly VersionSpec DefaultVersion = VersionSpec.TryParse("9.0", out var v) ? v : AllVersionsSpec.Instance;

	[YamlIgnore]
	public static ApplicableTo Default { get; } = new()
	{
		Stack = new AppliesCollection([new Applicability { Version = DefaultVersion, Lifecycle = ProductLifecycle.GenerallyAvailable }]),
		Serverless = ServerlessProjectApplicability.All
	};

	/// <summary>
	/// Convert this rich applicability description into the flat wire-format entries indexed in Elasticsearch
	/// under <c>applies_to</c>. Produces the same JSON shape as <c>ApplicableToJsonConverter</c>.
	/// </summary>
	public IReadOnlyCollection<AppliesToEntry> ToAppliesTo()
	{
		var entries = new List<AppliesToEntry>();
		foreach (var entry in Entries)
			AddEntries(entries, entry.WireType, entry.WireName, entry.Items);
		return entries;
	}

	private static void AddEntries(List<AppliesToEntry> sink, string type, string subType, AppliesCollection coll)
	{
		foreach (var a in coll)
			sink.Add(new AppliesToEntry
			{
				Type = type,
				SubType = subType,
				Lifecycle = LifecycleName(a.Lifecycle),
				Version = a.Version?.ToString()
			});
	}

	private static string LifecycleName(ProductLifecycle lc) => lc switch
	{
		ProductLifecycle.TechnicalPreview => "preview",
		ProductLifecycle.Experimental => "experimental",
		ProductLifecycle.Beta => "beta",
		ProductLifecycle.GenerallyAvailable => "ga",
		ProductLifecycle.Deprecated => "deprecated",
		ProductLifecycle.Removed => "removed",
		ProductLifecycle.Unavailable => "unavailable",
		ProductLifecycle.Development => "development",
		ProductLifecycle.Planned => "planned",
		ProductLifecycle.Discontinued => "discontinued",
		_ => "ga"
	};

	/// <inheritdoc />
	public override string ToString() =>
		string.Join(
			", ",
			ApplicabilityKeys
				.Groups
				.Select(g => (g.Id, Value: g.Get(this)))
				.Where(g => g.Value is not null)
				.Select(g => $"{g.Id}: {g.Value}")
		);

	/// <summary>The keys of one group of this block as <c>name=items</c>, the text of the group's record.</summary>
	internal string DescribeGroup(string group, string separator, Func<ApplicabilityEntry, string> name) =>
		string.Join(separator, Entries.Where(e => e.Group == group).Select(e => $"{name(e)}={e.Items}"));
}

/// <summary>The <c>deployment</c> part of an <c>applies_to</c> block: self-managed, ECE, ECK and Elastic Cloud Hosted.</summary>
/// <remarks>
/// Constructed through <c>ApplicableTo</c>.
/// Optional members are <c>internal init</c>: only tests (<c>InternalsVisibleTo</c>) can set them.
/// </remarks>
public record DeploymentApplicability
{
	public AppliesCollection? Self { get; internal init; }

	public AppliesCollection? Ece { get; internal init; }

	public AppliesCollection? Eck { get; internal init; }

	public AppliesCollection? Ess { get; internal init; }

	[YamlIgnore]
	public static DeploymentApplicability All { get; } = new()
	{
		Ece = AppliesCollection.GenerallyAvailable,
		Eck = AppliesCollection.GenerallyAvailable,
		Ess = AppliesCollection.GenerallyAvailable,
		Self = AppliesCollection.GenerallyAvailable
	};

	/// <inheritdoc />
	public override string ToString() =>
		new ApplicableTo { Deployment = this }.DescribeGroup(ApplicabilityKeys.Deployment, ", ", e => e.Key);
}

/// <summary>The <c>serverless</c> part of an <c>applies_to</c> block, one entry per project type.</summary>
/// <remarks>
/// Constructed through <c>ApplicableTo</c>.
/// Optional members are <c>internal init</c>: only tests (<c>InternalsVisibleTo</c>) can set them.
/// </remarks>
public record ServerlessProjectApplicability
{
	public AppliesCollection? Elasticsearch { get; internal init; }

	public AppliesCollection? Observability { get; internal init; }

	public AppliesCollection? Security { get; internal init; }

	public AppliesCollection? VectorDatabase { get; internal init; }

	/// <summary>
	/// Returns if all serverless project types share the same applicability.
	/// <c>serverless: ga</c> expands to Elasticsearch, Observability, Security, and Vector Database.
	/// </summary>
	public AppliesCollection? AllProjects =>
		Elasticsearch == Observability && Observability == Security && Security == VectorDatabase ? Elasticsearch : null;

	[YamlIgnore]
	public static ServerlessProjectApplicability All { get; } = new()
	{
		Elasticsearch = AppliesCollection.GenerallyAvailable,
		Observability = AppliesCollection.GenerallyAvailable,
		Security = AppliesCollection.GenerallyAvailable,
		VectorDatabase = AppliesCollection.GenerallyAvailable
	};

	/// <inheritdoc />
	public override string ToString() =>
		new ApplicableTo { Serverless = this }.DescribeGroup(ApplicabilityKeys.Serverless, ", ", e => e.Key);
}
