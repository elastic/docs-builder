// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation;

/// <summary>An environment with no variables set, so that nothing from the process leaks into the code reading it.</summary>
public sealed class EmptyEnvironmentVariables : IEnvironmentVariables
{
	public static readonly EmptyEnvironmentVariables Instance = new();

	private EmptyEnvironmentVariables() { }

	/// <inheritdoc />
	public string? GetEnvironmentVariable(string name) => null;

	/// <inheritdoc />
	public bool IsRunningOnCI => false;
}
