// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics.CodeAnalysis;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Versions;
using static Elastic.Documentation.AppliesTo.ApplicabilityKeys;

namespace Elastic.Documentation.Configuration.Converters;

internal static class AppliesToV2Yaml
{
	public const string OrchestrationKey = "orchestration";
	private const string VersionKey = "version";
	private const string LegacyCloud = "cloud";
	private const string BeforeNine = "<9.0+";
	private static readonly string[] ProjectKeys = [Elasticsearch, Observability, Security, VectorDb];
	private static readonly string[] DeploymentKeys = [Ech, Ece, Eck, Self];

	public static bool TryRead(
		Dictionary<string, object?> source,
		List<(Severity, string)> diagnostics,
		[NotNullWhen(true)] out ResolvedApplicability? scope
	)
	{
		scope = null;
		var hasStack = source.TryGetValue(Stack, out var stackValue);
		var hasOrchestration = source.TryGetValue(OrchestrationKey, out var orchestrationValue);
		var legacyEnvironment = source.Keys.Any(
			k => k is Deployment or Serverless or Ech or Ess or Self or Ece or Eck or Elasticsearch or Observability or Security or VectorDb
		);
		if (hasOrchestration)
		{
			if (hasStack)
				diagnostics.Add((Severity.Error, "Choose 'stack' or 'orchestration' for the subject of this applicability tag."));
			if (legacyEnvironment)
				diagnostics.Add(
					(Severity.Error, "Describe the environment within 'orchestration' instead of adding a legacy environment key.")
				);
			scope = new ResolvedApplicability { IsNewSyntax = true, Orchestration = ReadOrchestration(orchestrationValue, diagnostics) };
			return true;
		}

		if (!hasStack)
			return false;
		// A blank Stack declaration uses the broad default unless the author also used a
		// legacy environment key. Keep those legacy scopes for migration.
		if ((stackValue is null || (stackValue is string s && string.IsNullOrWhiteSpace(s))) && !legacyEnvironment)
		{
			scope = ReadStack(null, null, diagnostics) with { IsNewSyntax = false };
			return true;
		}
		if (stackValue is Dictionary<string, object?> mapping)
		{
			foreach (var key in mapping.Keys.Where(key => key is not (VersionKey or Deployment or "project")))
				diagnostics.Add((Severity.Error, $"Unknown 'stack' key '{key}'. Valid keys are version, deployment, and project."));
			scope = ReadStack(mapping.GetValueOrDefault(VersionKey), mapping, diagnostics);
		}
		else if (stackValue is string text && Split(text).Any(t => LastToken(t) is Serverless or BeforeNine))
			scope = ReadStack(text, null, diagnostics);
		else
			return false;

		if (legacyEnvironment)
			diagnostics.Add((Severity.Error, "Use 'stack.deployment' and 'stack.project' for qualifiers in the expanded Stack syntax."));
		return true;
	}

	private static ResolvedApplicability ReadStack(
		object? value,
		Dictionary<string, object?>? mapping,
		List<(Severity, string)> diagnostics
	)
	{
		var numbered = new List<Applicability>();
		Applicability? serverless = null;
		var omitted = value is null;
		if (omitted)
		{
			numbered.Add(Applicability.Available);
			serverless = Applicability.Available;
		}
		else if (value is string text)
		{
			foreach (var token in Split(text))
			{
				var symbol = LastToken(token);
				if (symbol == Serverless)
				{
					if (serverless is not null)
						diagnostics.Add((Severity.Error, "Provide one Serverless availability per Stack tag."));
					else
						serverless = ReadQualifiedLifecycle(token, symbol, "stack.version", diagnostics);
					continue;
				}

				if (symbol == BeforeNine)
				{
					if (ReadQualifiedLifecycle(token, symbol, "stack.version", diagnostics) is { } broad)
						numbered.Add(broad with { Version = AllVersionsSpec.Instance });
					continue;
				}

				if (!VersionSpec.TryParse(symbol, out var version))
				{
					diagnostics.Add(
						(Severity.Error, $"Invalid Stack version '{token}'. Use a numbered version, '{BeforeNine}', or 'serverless'.")
					);
					continue;
				}
				if (ReadQualifiedLifecycle(token, symbol, "stack.version", diagnostics) is { } status)
					numbered.Add(status with { Version = version });
			}
		}
		else
			diagnostics.Add((Severity.Error, "Use a string for 'stack.version'. Quote decimal versions such as '9.10'."));

		ValidateRanges("stack.version", numbered, diagnostics);

		var projectList = ReadQualifiers(mapping, "project", ProjectKeys, diagnostics);
		var deploymentList = ReadQualifiers(mapping, Deployment, DeploymentKeys, diagnostics);
		if (projectList is not null && (serverless is null || serverless.Lifecycle == ProductLifecycle.Unavailable))
			diagnostics.Add((Severity.Error, "A Stack project list requires available Serverless in 'stack.version'."));
		if (deploymentList is not null && numbered.Count == 0)
			diagnostics.Add((Severity.Error, "A Stack deployment list requires a numbered release in 'stack.version'."));

		return new ResolvedApplicability
		{
			Numbered = numbered.Count > 0 ? new AppliesCollection(numbered.OrderDescending().ToArray()) : null,
			Projects = serverless is null ? null : ApplyProjectLifecycle(serverless, projectList),
			Deployments = deploymentList is null
				? null
				: new DeploymentApplicability
				{
					Ess = deploymentList.GetValueOrDefault(Ech),
					Ece = deploymentList.GetValueOrDefault(Ece),
					Eck = deploymentList.GetValueOrDefault(Eck),
					Self = deploymentList.GetValueOrDefault(Self)
				},
			IsNewSyntax = true,
			ExplicitServerless = !omitted && serverless is not null,
			HasVersionList = !omitted,
			StackServerlessLifecycle = serverless?.Lifecycle,
			ExactDeployments = true
		};
	}

	private static ServerlessProjectApplicability ApplyProjectLifecycle(
		Applicability serverless,
		Dictionary<string, AppliesCollection>? projects
	)
	{
		if (projects is null)
			return ResolvedApplicability.AllProjects(new AppliesCollection([serverless]));

		AppliesCollection? For(string project) =>
			projects.TryGetValue(project, out var qualifiers)
				? qualifiers.Single().Lifecycle == ProductLifecycle.Unspecified ? new AppliesCollection([serverless]) : qualifiers
				: null;

		return new ServerlessProjectApplicability
		{
			Elasticsearch = For(Elasticsearch),
			Observability = For(Observability),
			Security = For(Security),
			VectorDatabase = For(VectorDb)
		};
	}

	private static Dictionary<string, AppliesCollection>? ReadQualifiers(
		Dictionary<string, object?>? mapping,
		string key,
		string[] knownKeys,
		List<(Severity, string)> diagnostics
	)
	{
		if (mapping is null || !mapping.TryGetValue(key, out var value))
			return null;
		var result = new Dictionary<string, AppliesCollection>();
		if (value is not string text || string.IsNullOrWhiteSpace(text))
		{
			diagnostics.Add((Severity.Error, $"Provide a comma-separated list for 'stack.{key}'."));
			return result;
		}
		foreach (var token in Split(text))
		{
			var name = LastToken(token);
			var canonical = key == Deployment && name == Ess ? Ech : name;
			if (!knownKeys.Contains(canonical, StringComparer.Ordinal))
			{
				diagnostics.Add((Severity.Error, $"Unknown Stack {key} '{name}'. Valid values are {string.Join(", ", knownKeys)}."));
				continue;
			}
			if (
				ReadQualifiedLifecycle(token, name, $"stack.{key}", diagnostics) is { } status
				&& !result.TryAdd(canonical, new AppliesCollection([status]))
			)
				diagnostics.Add((Severity.Error, $"Duplicate Stack {key} '{canonical}'."));
		}
		return result;
	}

	private static IReadOnlyDictionary<string, AppliesCollection> ReadOrchestration(object? value, List<(Severity, string)> diagnostics)
	{
		var result = new Dictionary<string, AppliesCollection>();
		if (value is not Dictionary<string, object?> { Count: > 0 } mapping)
		{
			diagnostics.Add((Severity.Error, "Provide an environment map for 'orchestration'."));
			return result;
		}
		foreach (var (key, entry) in mapping)
		{
			if (key is not (Ece or Eck or Ecloud or Ech or Serverless or Self or LegacyCloud))
			{
				diagnostics.Add(
					(Severity.Error, $"Unknown orchestration environment '{key}'. Valid values are ece, eck, ecloud, ech, serverless, and self.")
				);
				continue;
			}
			if (entry is not (null or string))
			{
				diagnostics.Add((Severity.Error, $"Use a string for 'orchestration.{key}'. Quote decimal versions such as '4.2'."));
				continue;
			}

			var entries = string.IsNullOrWhiteSpace((string?)entry) ? [Applicability.Available] : new List<Applicability>();
			foreach (var token in Split((string?)entry ?? ""))
			{
				var last = LastToken(token);
				if (VersionSpec.TryParse(last, out var spec) && key is Ece or Eck)
				{
					if (ReadQualifiedLifecycle(token, last, $"orchestration.{key}", diagnostics) is { } status)
						entries.Add(status with { Version = spec });
				}
				else if (!token.Contains(' ') && ReadLifecycle(token, $"orchestration.{key}", diagnostics) is { } lifecycle)
					entries.Add(lifecycle);
				else if (token.Contains(' '))
					diagnostics.Add((Severity.Error, $"Invalid orchestration availability '{token}' for '{key}'."));
			}
			ValidateRanges($"orchestration.{key}", entries, diagnostics);
			var canonical = key == LegacyCloud ? Ecloud : key;
			if (entries.Count > 0 && !result.TryAdd(canonical, new AppliesCollection(entries.OrderDescending().ToArray())))
				diagnostics.Add((Severity.Error, $"Duplicate orchestration environment '{canonical}'."));
		}
		return result;
	}

	private static void ValidateRanges(string key, List<Applicability> items, List<(Severity, string)> diagnostics)
	{
		for (var i = 0; i < items.Count; i++)
		{
			var first = items[i].Version;
			if (first is { Kind: VersionSpecKind.Range, Max: not null } && first.Min.CompareTo(first.Max) > 0)
				diagnostics.Add((Severity.Error, $"'{key}' contains an inverted version range '{first}'."));
			for (var j = i + 1; j < items.Count; j++)
			{
				var second = items[j].Version;
				if (
					first is null or AllVersionsSpec
					|| second is null or AllVersionsSpec
					|| (first.Min.CompareTo(End(second)) <= 0 && second.Min.CompareTo(End(first)) <= 0)
				)
					diagnostics.Add((Severity.Error, $"'{key}' contains overlapping version ranges."));
			}
		}
	}

	private static SemVersion End(VersionSpec spec) => spec.Kind switch
	{
		VersionSpecKind.Exact => spec.Min,
		VersionSpecKind.Range => spec.Max!,
		_ => AllVersions.Instance
	};

	private static Applicability? ReadQualifiedLifecycle(string token, string name, string key, List<(Severity, string)> diagnostics) =>
		token == name ? Applicability.Available : ReadLifecycle(token[..^name.Length].TrimEnd(), key, diagnostics);

	private static Applicability? ReadLifecycle(string lifecycle, string key, List<(Severity, string)> diagnostics)
	{
		if (
			!lifecycle.Contains(' ')
			&& !lifecycle.Equals("all", StringComparison.OrdinalIgnoreCase)
			&& Applicability.TryParse(lifecycle, diagnostics, out var status)
			&& status.Version is null
		)
			return status;
		diagnostics.Add((Severity.Error, $"Invalid lifecycle '{lifecycle}' for '{key}'."));
		return null;
	}

	private static string[] Split(string text) => text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
	private static string LastToken(string text) => text[(text.LastIndexOf(' ') + 1)..];
}
