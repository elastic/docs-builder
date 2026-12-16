// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Testing.Worlds;

/// <summary>A collector that keeps what it is given, so a test can say which diagnostics a world produced.</summary>
public sealed class CapturingCollector() : DiagnosticsCollector([])
{
	private readonly List<Diagnostic> _captured = [];

	public IReadOnlyList<Diagnostic> Captured => _captured;

	public override void Write(Diagnostic diagnostic)
	{
		IncrementSeverityCount(diagnostic);
		_captured.Add(diagnostic);
	}

	public override DiagnosticsCollector StartAsync(Cancel ctx) => this;
}
