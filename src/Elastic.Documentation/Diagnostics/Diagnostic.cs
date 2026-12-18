// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Diagnostics;

public readonly record struct Diagnostic
{
	public Severity Severity { get; init; }
	public int? Line { get; init; }
	public int? Column { get; init; }
	public int? Length { get; init; }
	public string File { get; init; }
	public string Message { get; init; }

	/// <summary>
	/// Optional path to the original source file when File points to a generated/virtual file.
	/// Used to provide context when the virtual file doesn't exist on disk.
	/// </summary>
	public string? OriginalSourceFile { get; init; }

	/// <summary>The id of the domain constraint that produced this diagnostic (<c>"environment-uri-required"</c>), when one did.</summary>
	public string? RuleId { get; init; }

	/// <summary>A short grouping for the diagnostic (<c>"links"</c>). Null when absent.</summary>
	public string? Category { get; init; }

	/// <summary>How to fix it, separate from <see cref="Message"/>. Null when absent.</summary>
	public string? Help { get; init; }

	/// <summary>Longer explanation that does not fit the one-line <see cref="Message"/>. Null when absent.</summary>
	public string? Detail { get; init; }

	// An IReadOnlyList compares by reference, so two Diagnostics with equal but distinct Related lists are not equal.
	/// <summary>Other places that bear on the diagnostic. Null or empty means none; read <see cref="RelatedLocations"/>.</summary>
	public IReadOnlyList<DiagnosticLocation>? Related { get; init; }

	/// <summary><see cref="Related"/>, never null.</summary>
	public IReadOnlyList<DiagnosticLocation> RelatedLocations => Related ?? [];
}

/// <summary>A position in a file that a <see cref="Diagnostic"/> points at besides its own.</summary>
public readonly record struct DiagnosticLocation(string File, int? Line, int? Column, int? Length, string? Label);
