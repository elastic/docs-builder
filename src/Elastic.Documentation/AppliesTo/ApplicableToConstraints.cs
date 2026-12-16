// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Versions;
using Nullean.Entities;

namespace Elastic.Documentation.AppliesTo;

/// <summary>
/// Every rule an <see cref="ApplicableTo"/> (an <c>applies_to</c> block) must satisfy, in the order they are reported. The YAML reader reports the
/// same two checks while it reads, under the key as written (<c>ech</c> and <c>ess</c> are one key in the model); these rules check a block that was built.
/// Nothing runs them on the load path: authors see the reader's findings, and a test holds the two to the same verdict on every block it generates. A scalar shorthand
/// (<c>deployment: ...</c>, <c>serverless: ...</c>) expands to one collection that every key holds, so keys sharing a collection are one key, as the reader checks it.
/// One difference remains: the reader also validates nested <c>deployment</c> values it then replaces with a top-level deployment key, which the built block no longer holds.
/// </summary>
[Constraints<ApplicableTo>]
public static partial class ApplicableToConstraints
{
	public static readonly ConstraintSet<ApplicableTo> Rules = Constraints<ApplicableTo>
		.Define
		.Add(
			Constraints<ApplicableTo>.Each(
				Collections,
				c => !c.Versionless || !c.Items.Any(IsVersioned),
				c =>
					$"Can't specify a version for '{c.Key}' because this product is not versioned. Remove the version, or use 'stack:' for version-specific requirements."
			).Describe(
				"M94: ess, ech and serverless (and its projects) take no version; a version there is rejected by the YAML reader but not by the model."
			),
			"versionless-keys-have-no-version"
		)
		.Add(
			Constraints<ApplicableTo>.EachCheck(
				a => Collections(a).Where(c => !c.Versionless),
				(_, c) => InconsistentVersions(c.Key, c.Items)
			).Describe(
				"M96: Per key, one version per lifecycle, at most one '+' (greater-than-or-equal), range min <= max, and no overlapping ranges."
			),
			"applicability-versions-consistent"
		);

	/// <summary>Every key of the block that is set, with its collection; keys are named as the YAML reader names them in its findings (the underscore form of the product keys, e.g. <c>apm_agent_java</c>, not the hyphenated JSON name).</summary>
	public static IEnumerable<(string Key, AppliesCollection Items, bool Versionless)> Collections(ApplicableTo a)
	{
		foreach (var group in a.Entries.GroupBy(e => e.Group))
		{
			var keys = group.Select(e => (e.Key, e.Items, e.Versionless));
			var shorthand = ApplicabilityKeys.Groups.First(g => g.Id == group.Key).ShorthandKey;
			foreach (var collection in shorthand is null ? keys : Shared(shorthand, keys))
				yield return collection;
		}
	}

	// The reader expands the scalar shorthands (`deployment: ...`, `serverless: ...`) into one collection that every key holds, and checks it once under
	// the name of the shorthand (deployment as the versionless 'ess'). A collection held by several keys is that expansion, so it is one key here too.
	private static IEnumerable<(string Key, AppliesCollection Items, bool Versionless)> Shared(
		string shorthandKey,
		IEnumerable<(string Key, AppliesCollection Items, bool Versionless)> keys
	)
	{
		var set = keys.ToList();
		var shared = set.GroupBy(k => k.Items, ReferenceEqualityComparer.Instance).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
		foreach (var key in set.Where(k => !shared.Contains(k.Items, ReferenceEqualityComparer.Instance)))
			yield return key;
		foreach (var items in shared)
			yield return (shorthandKey, (AppliesCollection)items!, true);
	}

	private static bool IsVersioned(Applicability a) => a.Version is not null && a.Version != AllVersionsSpec.Instance;

	private static IEnumerable<Violation> InconsistentVersions(string key, AppliesCollection collection)
	{
		var items = collection.ToList();

		var repeated = items.GroupBy(i => i.Lifecycle).Where(g => g.Count(IsVersioned) > 1).Select(g => g.Key).ToList();
		if (repeated.Count > 0)
			yield return Violation.Hint(
				$"Key '{key}': Multiple version declarations found for lifecycle(s): {string.Join(", ", repeated)}. Only one version per lifecycle is allowed."
			);

		if (items.Count(i => i.Version is { Kind: VersionSpecKind.GreaterThanOrEqual } && IsVersioned(i)) > 1)
			yield return Violation.Hint(
				$"Key '{key}': Multiple items use greater-than-or-equal syntax. Only one item per key can use this syntax."
			);

		var inverted = items
			.Where(i => i.Version is { Kind: VersionSpecKind.Range, Max: { } max } v && v.Min.CompareTo(max) > 0)
			.Select(i => $"{i.Lifecycle} ({i.Version!.Min.Major}.{i.Version.Min.Minor}-{i.Version.Max!.Major}.{i.Version.Max.Minor})")
			.ToList();
		if (inverted.Count > 0)
			yield return Violation.Hint(
				$"Key '{key}': Invalid range(s) where first version is greater than last version: {string.Join(", ", inverted)}."
			);

		var versioned = items.Where(IsVersioned).Select(i => i.Version!).ToList();
		if (versioned.Where((v, i) => versioned.Skip(i + 1).Any(w => Overlap(v, w))).Any())
			yield return Violation.Hint(
				$"Key '{key}': Overlapping version ranges detected. Ensure version ranges do not overlap within the same key."
			);
	}

	// A range may end where a greater-than-or-equal version starts (a version bump); otherwise two specs overlap when
	// each starts no later than the other ends. An open end is the reader's 99999.0.0 bound (AllVersions), so a version above it overlaps nothing.
	private static bool Overlap(VersionSpec first, VersionSpec second)
	{
		if (BumpedInto(first, second) || BumpedInto(second, first))
			return false;
		return StartsBeforeEnd(first.Min, EndOf(second)) && StartsBeforeEnd(second.Min, EndOf(first));
	}

	private static bool BumpedInto(VersionSpec range, VersionSpec from) =>
		range is { Kind: VersionSpecKind.Range, Max: { } max }
			&& from.Kind == VersionSpecKind.GreaterThanOrEqual
			&& max.CompareTo(from.Min) <= 0;

	private static SemVersion EndOf(VersionSpec spec) => spec.Kind switch
	{
		VersionSpecKind.Exact => spec.Min,
		VersionSpecKind.Range => spec.Max ?? AllVersions.Instance,
		_ => AllVersions.Instance
	};

	private static bool StartsBeforeEnd(SemVersion start, SemVersion end) => start.CompareTo(end) <= 0;
}
