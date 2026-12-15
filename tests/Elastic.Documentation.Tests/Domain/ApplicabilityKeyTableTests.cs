// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Reflection;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;

namespace Elastic.Documentation.Tests.Domain;

/// <summary>
/// The keys of <see cref="ApplicableTo"/> are listed once, in <see cref="ApplicabilityKeys.All"/>; every output and rule reads them through
/// <see cref="ApplicableTo.Entries"/>. These tests hold that table to the members of the records, so a key added to a record and not to the table fails here
/// with the member's name instead of being skipped by an output.
/// </summary>
public class ApplicabilityKeyTableTests
{
	private static readonly AppliesCollection Marker = AppliesCollection.GenerallyAvailable;

	/// <summary>One member of the model that holds an applicability collection: its path (<c>Deployment.Self</c>) and a block with only that member set.</summary>
	public sealed record Member(string Path, Func<ApplicableTo> BlockWithOnlyThis);

	/// <summary>Every <see cref="AppliesCollection"/> member reachable from <see cref="ApplicableTo"/>, found by reflection (tests may; the product code does not).</summary>
	public static IReadOnlyList<Member> Members { get; } = [.. FindMembers()];

	public static IEnumerable<Func<Member>> MemberCases() => Members.Select(m => (Func<Member>)(() => m));

	private static IEnumerable<Member> FindMembers()
	{
		foreach (var top in typeof(ApplicableTo).GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (top.PropertyType == typeof(AppliesCollection))
				yield return new Member($"ApplicableTo.{top.Name}", () => Set(new ApplicableTo(), top, Marker));
			else if (IsGroup(top.PropertyType))
			{
				foreach (var nested in top
					.PropertyType
					.GetProperties(BindingFlags.Public | BindingFlags.Instance)
					.Where(p => p.PropertyType == typeof(AppliesCollection) && p.SetMethod is not null))
				{
					var (outer, inner) = (top, nested);
					yield return new Member(
						$"ApplicableTo.{outer.Name}.{inner.Name}",
						() => Set(new ApplicableTo(), outer, Set(Activator.CreateInstance(outer.PropertyType)!, inner, Marker))
					);
				}
			}
		}
	}

	private static bool IsGroup(Type type) =>
		type == typeof(DeploymentApplicability) || type == typeof(ServerlessProjectApplicability) || type == typeof(ProductApplicability);

	// Records with init-only members: reflection sets them on the instance it just created.
	private static T Set<T>(T target, PropertyInfo property, object value) where T : notnull
	{
		property.SetValue(target, value);
		return target;
	}

	/// <summary>The members of the model that no key of <paramref name="table"/> produces, and the group members no group names.</summary>
	private static List<string> Unlisted(IReadOnlyList<ApplicabilityKey> table, IReadOnlyList<ApplicabilityGroup> groups)
	{
		var missing = new List<string>();
		foreach (var member in Members)
		{
			var block = member.BlockWithOnlyThis();
			var produced = table.Select(k => k.Get(block)).Where(c => c is not null).ToList();
			if (produced.Count != 1 || !ReferenceEquals(produced[0], Marker))
				missing.Add($"{member.Path} is not produced by exactly one key of ApplicabilityKeys.All (found {produced.Count})");
		}
		foreach (var top in typeof(ApplicableTo).GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (top.PropertyType != typeof(AppliesCollection) && !IsGroup(top.PropertyType))
				continue;
			var named = groups.Any(g => g.Get(WithOnly(top)) is not null);
			if (!named)
				missing.Add($"ApplicableTo.{top.Name} is not a group of ApplicabilityKeys.Groups");
		}
		return missing;
	}

	private static ApplicableTo WithOnly(PropertyInfo top) =>
		top.PropertyType == typeof(AppliesCollection)
			? Set(new ApplicableTo(), top, Marker)
			: Set(new ApplicableTo(), top, Activator.CreateInstance(top.PropertyType)!);

	[Test]
	public void EveryMemberOfTheModel_IsInTheKeyTable() => Unlisted(ApplicabilityKeys.All, ApplicabilityKeys.Groups).Should().BeEmpty();

	[Test]
	[MethodDataSource(nameof(MemberCases))]
	public void Entries_OfABlockWithOneMember_ProduceThatMemberOnce(Member member)
	{
		var entries = member.BlockWithOnlyThis().Entries.ToList();

		entries.Should().ContainSingle($"{member.Path} must be produced by Entries");
		entries[0].Items.Should().BeSameAs(Marker);
	}

	/// <summary>Simulates adding a member to a record without a descriptor by dropping the descriptor: the guard must fail and name the member.</summary>
	[Test]
	[MethodDataSource(nameof(MemberCases))]
	public void Guard_WithOneDescriptorMissing_NamesTheMember(Member member)
	{
		var block = member.BlockWithOnlyThis();
		var key = ApplicabilityKeys.All.Single(k => k.Get(block) is not null);
		var without = ApplicabilityKeys.All.Where(k => k != key).ToList();

		var findings = Unlisted(without, ApplicabilityKeys.Groups);

		findings.Should().ContainSingle().Which.Should().StartWith(member.Path);
	}

	[Test]
	public void Guard_WithAGroupMissing_NamesTheMember() =>
		Unlisted(ApplicabilityKeys.All, [.. ApplicabilityKeys.Groups.Where(g => g.Id != ApplicabilityKeys.Cloud)])
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.StartWith("ApplicableTo.Cloud");

	[Test]
	public void KeyTable_HasUniqueNames()
	{
		ApplicabilityKeys.All.Select(k => (k.Group, k.Key)).Should().OnlyHaveUniqueItems();
		ApplicabilityKeys.All.Select(k => (ApplicabilityKeys.WireType(k.Group), k.WireName)).Should().OnlyHaveUniqueItems();
		ApplicabilityKeys.All.Select(k => k.Group).Distinct().Should().BeSubsetOf(ApplicabilityKeys.Groups.Select(g => g.Id));
	}

	[Test]
	public void ProductKeys_AreNamedByTheirJsonPropertyAndUnderscoreForm()
	{
		var byJsonName = typeof(ProductApplicability)
			.GetProperties()
			.Where(p => p.PropertyType == typeof(AppliesCollection))
			.ToDictionary(p => p.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()!.Name, p => p.Name);

		var products = ApplicabilityKeys.All.Where(k => k.Group == ApplicabilityKeys.Products).ToList();

		products.Select(k => k.WireName).Should().BeEquivalentTo(byJsonName.Keys);
		products.Should().OnlyContain(k => k.Key == k.WireName.Replace('-', '_'));
	}

	[Test]
	public void Entries_FollowTheTableOrder()
	{
		var block = ApplicabilityKeys.All.Aggregate(new ApplicableTo(), (a, k) => k.Set(a, Marker));

		block.Entries.Select(e => e.Key).Should().Equal(ApplicabilityKeys.All.Select(k => k.Key));
		block.Entries.Select(e => e.Group).Distinct().Should().Equal(ApplicabilityKeys.Groups.Select(g => g.Id));
	}
}
