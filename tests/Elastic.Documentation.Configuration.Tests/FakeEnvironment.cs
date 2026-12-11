// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Configuration.Tests;

/// <summary>Environment variables a test supplies, so it does not read or change those of the process.</summary>
internal sealed class FakeEnvironment(params (string Name, string Value)[] variables) : IEnvironmentVariables
{
	private readonly Dictionary<string, string> _variables = variables.ToDictionary(v => v.Name, v => v.Value);

	public string? GetEnvironmentVariable(string name) => _variables.GetValueOrDefault(name);

	public bool IsRunningOnCI => _variables.ContainsKey("GITHUB_ACTIONS");
}
