// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Configuration.Assembler;

/// <summary>An environment that <c>assembler.yml</c> defines, used as it is. <paramref name="Notice"/> is a warning to report, if any.</summary>
public sealed record EnvironmentConfigured(PublishEnvironment Environment, string? Notice = null);

/// <summary>An environment that is not in <c>assembler.yml</c>, derived from <paramref name="BaseName"/> for this run.</summary>
public sealed record EnvironmentDerived(PublishEnvironment Environment, string BaseName);

/// <summary>An environment that cannot be used, with the message it is reported with.</summary>
public sealed record EnvironmentRejected(string Problem);

/// <summary>What <c>--environment &lt;name&gt;</c> makes of itself.</summary>
public readonly union EnvironmentResolution(EnvironmentConfigured, EnvironmentDerived, EnvironmentRejected);

/// <summary>
/// Resolves the <c>--environment</c> name to a <see cref="PublishEnvironment"/>. A name in <c>assembler.yml</c> is used as it is.
/// A new name is derived from a base block when <see cref="BaseEnvironmentVariable"/> is set, so an operator can add an
/// environment, and with it its own search index, without a change to <c>assembler.yml</c>.
/// </summary>
public static partial class PublishEnvironmentResolver
{
	/// <summary>The <c>assembler.yml</c> block a derived environment copies its content source, path prefix and feature flags from.</summary>
	public const string BaseEnvironmentVariable = "ASSEMBLER_BASE_ENVIRONMENT";

	/// <summary>The absolute URI a derived environment is served from. Defaults to the URI of its base.</summary>
	public const string UriVariable = "ASSEMBLER_ENVIRONMENT_URI";

	// The name is a suffix of Elasticsearch index, alias, synonym set and ruleset names, which are lowercase, and the API
	// lowercases ENVIRONMENT. 40 characters keeps the longest derived name far below the 255 byte limit of Elasticsearch
	// and the Kubernetes namespace docs-<name> below 63.
	[GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,38}[a-z0-9])?$", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex DerivedName();

	public static EnvironmentResolution Resolve(AssemblyConfiguration configuration, string name, IEnvironmentVariables variables)
	{
		var baseName = variables.GetEnvironmentVariable(BaseEnvironmentVariable);
		var derive = !string.IsNullOrWhiteSpace(baseName);
		var defined = configuration.Environments.TryGetValue(name, out var environment);

		return (defined, derive) switch
		{
			(true, false) => new EnvironmentConfigured(environment!),
			// A defined name always wins, so a process that sets the variable and also names a defined block (the commands
			// that build the "dev" environment) behaves as it always has. The variable only ever adds new names.
			(true, true) =>
				new EnvironmentConfigured(
					environment!,
					$"Environment '{name}' is defined in assembler.yml, so {BaseEnvironmentVariable} is ignored. Use a new name to derive an environment."
				),
			(false, false) =>
				new EnvironmentRejected(
					$"Could not find environment {name}. To derive it from a defined environment, set {BaseEnvironmentVariable}."
				),
			(false, true) => Derive(configuration, name, baseName!.Trim(), variables.GetEnvironmentVariable(UriVariable))
		};
	}

	private static EnvironmentResolution Derive(AssemblyConfiguration configuration, string name, string baseName, string? uri)
	{
		if (!DerivedName().IsMatch(name))
			return new EnvironmentRejected(
				$"'{name}' is not a valid name for a derived environment. Use 1 to 40 lowercase letters, digits and hyphens, starting and ending with a letter or digit."
			);

		if (!configuration.Environments.TryGetValue(baseName, out var baseEnvironment))
			return new EnvironmentRejected(
				$"{BaseEnvironmentVariable} names '{baseName}', which is not defined in assembler.yml. Defined: {string.Join(", ", configuration.Environments.Keys.Order())}."
			);

		if (
			!string.IsNullOrWhiteSpace(uri)
			&& !(Uri.TryCreate(uri.Trim(), UriKind.Absolute, out var parsed) && parsed.Scheme is "http" or "https")
		)
			return new EnvironmentRejected($"{UriVariable} must be an absolute http or https URI.");

		// A derived environment is a preview: it never asks search engines to index it and never sends analytics,
		// whatever its base does.
		var derived = baseEnvironment with
		{
			Name = name,
			Uri = string.IsNullOrWhiteSpace(uri) ? baseEnvironment.Uri : uri.Trim(),
			AllowIndexing = false,
			GoogleTagManager = new GoogleTagManager { Enabled = false },
			Optimizely = new Optimizely { Enabled = false }
		};
		return new EnvironmentDerived(derived, baseName);
	}
}
