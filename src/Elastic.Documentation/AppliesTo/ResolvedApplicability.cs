// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Versions;

namespace Elastic.Documentation.AppliesTo;

/// <summary>The availability of a tag. Deployment qualifiers apply to numbered Stack releases, and project qualifiers apply to Serverless.</summary>
public sealed record ResolvedApplicability
{
	public AppliesCollection? Numbered { get; init; }
	public ServerlessProjectApplicability? Projects { get; init; }
	public DeploymentApplicability? Deployments { get; init; }
	public IReadOnlyDictionary<string, AppliesCollection> Orchestration { get; init; } = new Dictionary<string, AppliesCollection>();
	public bool IsNewSyntax { get; init; }
	public bool ExplicitServerless { get; init; }
	public bool HasVersionList { get; init; }
	public ProductLifecycle? StackServerlessLifecycle { get; init; }

	/// <summary>A legacy deployment list can be sparse. Keep the unspecified deployments in scope.</summary>
	public bool ExactDeployments { get; init; }

	public static ServerlessProjectApplicability AllProjects(AppliesCollection applicability) =>
		new() { Elasticsearch = applicability, Observability = applicability, Security = applicability, VectorDatabase = applicability };

	private static readonly AppliesCollection Unavailable = new([new Applicability { Lifecycle = ProductLifecycle.Unavailable }]);
	private const string CircuitBreakerPage = "elasticsearch/configuration-reference/circuit-breaker-settings.md";

	public static ResolvedApplicability Resolve(ApplicableTo source, bool isPage, string? sourcePath = null)
	{
		// A blank legacy Stack tag uses the broad default in front matter and selects numbered releases in body tags.
		var scope = source.Resolved is { } resolved && (isPage || resolved.IsNewSyntax) ? resolved : FromLegacy(source, isPage, sourcePath);
		return isPage && scope.Numbered is not null && scope.Projects is null ? scope with { Projects = AllProjects(Unavailable) } : scope;
	}

	private static ResolvedApplicability FromLegacy(ApplicableTo source, bool isPage, string? sourcePath)
	{
		var numbered = source.Stack;
		var projects = source.Serverless;
		var deployments = source.Deployment;
		var hasVersionList = numbered?.Any(a => a.Version is not (null or AllVersionsSpec)) ?? false;
		var orchestration = new Dictionary<string, AppliesCollection>();
		if (isPage && numbered is null && deployments is not null)
		{
			if (
				sourcePath?.Replace('\\', '/').EndsWith(CircuitBreakerPage, StringComparison.Ordinal) == true
				&& deployments is { Ess: not null, Self: not null, Ece: null, Eck: null }
			)
			{
				return new ResolvedApplicability
				{
					Numbered = AppliesCollection.Available,
					Projects = projects ?? AllProjects(AppliesCollection.Available),
					Deployments = new DeploymentApplicability { Ess = AppliesCollection.Available, Self = AppliesCollection.Available },
					ExactDeployments = true,
					ExplicitServerless = projects is not null
				};
			}

			// A legacy ECE or ECK version belongs to the orchestrator's release stream.
			if (
				projects is null && deployments is { Ess: null, Self: null } && (HasVersion(deployments.Ece) || HasVersion(deployments.Eck))
			)
			{
				if (deployments.Ece is not null)
					orchestration[ApplicabilityKeys.Ece] = deployments.Ece;
				if (deployments.Eck is not null)
					orchestration[ApplicabilityKeys.Eck] = deployments.Eck;
				deployments = null;
			}
		}

		return new ResolvedApplicability
		{
			Numbered = numbered,
			Projects = projects,
			Deployments = deployments,
			Orchestration = orchestration,
			ExplicitServerless = projects is not null,
			HasVersionList = hasVersionList
		};
	}

	private static bool HasVersion(AppliesCollection? applicability) =>
		applicability?.Any(a => a.Version is not (null or AllVersionsSpec)) == true;
}
