// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Nullean.Entities;

namespace Elastic.Documentation;

/// <summary>What a build command says about its output: <c>--metadata-only</c> and <c>--exporters</c>.</summary>
public interface IExporterSelection
{
	bool? MetadataOnly { get; }

	/// <summary>Whether <c>--exporters</c> was given.</summary>
	bool ExportersGiven { get; }
}

/// <summary>The rules of <see cref="IExporterSelection"/>, shared by the build commands that take both flags.</summary>
public static class ExporterSelectionConstraints
{
	/// <summary>The build services read <c>--metadata-only</c> only when no exporters were given (<c>exporters ??= metadataOnly ? MetadataOnly : Default</c>).</summary>
	public static Constraint<T> MetadataOnlyAndExportersAreAlternatives<T>() where T : IExporterSelection =>
		Constraints<T>
			.AtMostOne(("--metadata-only", o => o.MetadataOnly == true), ("--exporters", o => o.ExportersGiven))
			.WithSeverity(Severity.Warning)
			.Describe("--metadata-only is ignored when --exporters is given: say which exporters to run, or ask for metadata only.");

	public static ConstraintSet<T> For<T>() where T : IExporterSelection =>
		ConstraintSet.From(("metadata-only-and-exporters-are-alternatives", MetadataOnlyAndExportersAreAlternatives<T>()));
}
