// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using CsCheck;
using Elastic.Documentation.Configuration.Builder;

namespace Elastic.Documentation.Testing.Worlds;

/// <summary>Feature flags over every known key, read from an environment with nothing set.</summary>
public static class FeatureFlagsGen
{
	/// <summary>A value for each known flag, written in a spelling the configuration accepts.</summary>
	public static Gen<IReadOnlyDictionary<string, bool>> Values { get; } = Gen
		.Bool
		.List[FeatureFlags.KnownKeys.Count, FeatureFlags.KnownKeys.Count]
		.Select(values => (IReadOnlyDictionary<string, bool>)FeatureFlags.KnownKeys.Zip(values).ToDictionary(p => p.First, p => p.Second));

	public static Gen<FeatureFlags> Flags { get; } = Values.Select(
		values => new FeatureFlags([with(values)], EmptyEnvironmentVariables.Instance)
	);

	/// <summary>The same flags with the design system on or off, since that decides which route every page takes.</summary>
	public static Gen<FeatureFlags> WithNavigationPreview(bool enabled) => Flags.Select(flags => flags.With("navigation-preview", enabled));
}
