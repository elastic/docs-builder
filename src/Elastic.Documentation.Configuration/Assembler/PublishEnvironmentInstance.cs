// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Configuration.Assembler;

/// <summary>No instance is named: the environment is used as <c>assembler.yml</c> defines it.</summary>
public sealed record InstanceNone(PublishEnvironment Environment);

/// <summary>The environment as the instance <paramref name="Name"/> builds it.</summary>
public sealed record InstanceApplied(PublishEnvironment Environment, string Name);

/// <summary>An instance that cannot be used, with the message it is reported with.</summary>
public sealed record InstanceRejected(string Problem);

/// <summary>What <see cref="DocsInstance.Variable"/> makes of an environment.</summary>
public readonly union InstanceResolution(InstanceNone, InstanceApplied, InstanceRejected);

/// <summary>
/// Applies the instance named by <see cref="DocsInstance.Variable"/> to an environment. An instance is a copy of the
/// environment's site with its own search index, so several long-lived previews can build from one environment.
/// </summary>
public static class PublishEnvironmentInstance
{
	/// <summary>The absolute URI the instance is served from. Defaults to the URI of the environment.</summary>
	public const string UriVariable = "DOCS_INSTANCE_URI";

	/// <summary>The path prefix of the instance. Defaults to the path prefix of the environment.</summary>
	public const string PathPrefixVariable = "DOCS_INSTANCE_PATH_PREFIX";

	public static InstanceResolution Resolve(
		AssemblyConfiguration configuration,
		PublishEnvironment environment,
		IEnvironmentVariables variables
	)
	{
		var name = variables.GetEnvironmentVariable(DocsInstance.Variable)?.Trim();
		if (string.IsNullOrEmpty(name))
			return new InstanceNone(environment);

		if (!DocsInstance.IsValidName(name))
			return new InstanceRejected($"{DocsInstance.Variable} '{name}' is not a valid instance name. {DocsInstance.NameRule}");

		// The search resources of an instance must not be those of another environment.
		var resourceEnvironment = DocsInstance.ResourceEnvironment(environment.Name, name);
		if (configuration.Environments.ContainsKey(resourceEnvironment))
			return new InstanceRejected(
				$"{DocsInstance.Variable} '{name}' on environment '{environment.Name}' would share the search index of the environment '{resourceEnvironment}'. Use another instance name."
			);

		var uri = variables.GetEnvironmentVariable(UriVariable)?.Trim();
		if (!string.IsNullOrEmpty(uri) && !(Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.Scheme is "http" or "https"))
			return new InstanceRejected($"{UriVariable} must be an absolute http or https URI.");

		var pathPrefix = variables.GetEnvironmentVariable(PathPrefixVariable)?.Trim('/', ' ');

		// An instance is a copy of the environment's site. It never asks search engines to index it and never sends
		// analytics, whatever the environment does.
		var applied = environment with
		{
			Uri = string.IsNullOrEmpty(uri) ? environment.Uri : uri,
			PathPrefix = string.IsNullOrEmpty(pathPrefix) ? environment.PathPrefix : pathPrefix,
			AllowIndexing = false,
			GoogleTagManager = new GoogleTagManager { Enabled = false },
			Optimizely = new Optimizely { Enabled = false }
		};
		return new InstanceApplied(applied, name);
	}
}
