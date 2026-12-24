// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation;
using Nullean.Argh;
using Nullean.Entities;

namespace Elastic.Documentation.Assembler.Building;

/// <summary>Options for an assembler build, bound from CLI flags via argh <c>[AsParameters]</c>.</summary>
public record AssemblerBuildOptions : IExporterSelection, IHaveConstraints<AssemblerBuildOptions>
{
	public static ConstraintSet<AssemblerBuildOptions> Constraints { get; } = ExporterSelectionConstraints.For<AssemblerBuildOptions>();

	/// <summary>Treat warnings as errors.</summary>
	public bool? Strict { get; init; }

	/// <summary>Named deployment target, e.g. <c>dev</c>, <c>staging</c>, <c>production</c>. Determines which configuration branch and index names are used.</summary>
	public string? Environment { get; init; }

	/// <summary>Write only metadata files; skip HTML generation. Ignored when <c>--exporters</c> is also set, and a warning says so.</summary>
	public bool? MetadataOnly { get; init; }

	/// <summary>Print documentation hints emitted during the build.</summary>
	public bool? ShowHints { get; init; }

	/// <summary>
	/// Comma-separated list of exporters to run.
	/// </summary>
	[ArgumentParser(typeof(ExporterParser))]
	public IReadOnlySet<Exporter>? Exporters { get; init; }

	bool IExporterSelection.ExportersGiven => Exporters is not null;

	/// <summary>
	/// Skip the build when the build stamp is up to date. When omitted, the assembler defaults to
	/// <c>true</c> locally and <c>false</c> on CI. Use <c>--no-assume-build</c> to force a full rebuild.
	/// </summary>
	public bool? AssumeBuild { get; init; }
}
