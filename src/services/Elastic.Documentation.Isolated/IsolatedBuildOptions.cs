// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.ComponentModel.DataAnnotations;
using Nullean.Argh;
using Nullean.Entities;

namespace Elastic.Documentation.Isolated;

/// <summary>Options for an isolated documentation set build, bound from CLI flags via argh <c>[AsParameters]</c>.</summary>
public record IsolatedBuildOptions : IExporterSelection, IHaveConstraints<IsolatedBuildOptions>
{
	public static ConstraintSet<IsolatedBuildOptions> Constraints { get; } = ExporterSelectionConstraints.For<IsolatedBuildOptions>();

	/// <summary>-p, Folder to search for <c>docset.yml</c> or <c>_docset.yml</c>: the folder itself, then its <c>docs</c> subfolder, then any subfolder. Defaults to the current folder.</summary>
	[Existing, ExpandUserProfile, RejectSymbolicLinks]
	public DirectoryInfo? Path { get; init; }

	/// <summary>-o, Destination for generated HTML. Defaults to <c>.artifacts/docs/html</c> in the git checkout of the documentation set.</summary>
	[ExpandUserProfile, RejectSymbolicLinks]
	public DirectoryInfo? Output { get; init; }

	/// <summary>URL path prefix prepended to every generated link.</summary>
	public string? PathPrefix { get; init; }

	/// <summary>Delete and rebuild the output folder even if nothing changed.</summary>
	public bool? Force { get; init; }

	/// <summary>Treat warnings as errors.</summary>
	public bool? Strict { get; init; }

	/// <summary>Emit meta robots tags that allow search engine indexing.</summary>
	public bool? AllowIndexing { get; init; }

	/// <summary>Write only metadata files; skip HTML generation. Ignored when <c>--exporters</c> is also set, and a warning says so.</summary>
	public bool? MetadataOnly { get; init; }

	/// <summary>
	/// Comma-separated list of exporters to run.
	/// </summary>
	[ArgumentParser(typeof(ExporterParser))]
	public IReadOnlySet<Exporter>? Exporters { get; init; }

	bool IExporterSelection.ExportersGiven => Exporters is not null;

	/// <summary>Base URL written into <c>&lt;link rel=canonical&gt;</c> tags.</summary>
	[Url]
	public Uri? CanonicalBaseUrl { get; init; }

	/// <summary>Skip OpenAPI spec generation for faster builds.</summary>
	public bool SkipApi { get; init; }

	/// <summary>Skip fetching cross-doc-set link indexes.</summary>
	public bool SkipCrossLinks { get; init; }
}
