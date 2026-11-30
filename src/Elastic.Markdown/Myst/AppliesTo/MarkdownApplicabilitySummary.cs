// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Site.ApplicabilityBadges;
using Elastic.Documentation.Versions;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.AppliesTo;

internal static class MarkdownApplicabilitySummary
{
	public static ApplicabilitySummary? ForTag(
		ApplicableTo source,
		VersionsConfiguration versions,
		MarkdownObject? element,
		bool shortenStackLabel = false
	)
	{
		if (!FeatureFlags.AppliesToV2Enabled)
			return null;
		var scope = element is null ? null : ApplicabilityScopeResolver.GetScope(element);
		return Create(source, versions, scope, shortenStackLabel);
	}

	internal static ApplicabilitySummary? Create(
		ApplicableTo source,
		VersionsConfiguration versions,
		ApplicabilityScope? scope,
		bool shortenStackLabel = false
	)
	{
		if (scope is not { Local: { } local, Effective: { } effective })
			return ApplicabilitySummary.Create(source, versions, isPage: false, shortenStackLabel: shortenStackLabel);

		var displayed = local with
		{
			Numbered = local.Numbered is null ? null : effective.Numbered,
			Projects = local.Projects is null ? null : effective.Projects,
			Orchestration = local.Orchestration.Count == 0 ? local.Orchestration : effective.Orchestration,
			Deployments = local.Deployments ?? (local.Numbered is null ? null : WithoutInheritedLifecycle(effective.Deployments)),
			ExactDeployments = effective.ExactDeployments
		};
		if (local.Deployments is not null)
			displayed = displayed with { Deployments = effective.Deployments };
		if (scope.Enclosing is { } enclosing)
		{
			displayed = WithoutRepeatedLifecycle(displayed, enclosing);
			if (local.Deployments is null && OnlyAddsServerlessExclusion(displayed, enclosing))
				displayed = displayed with { Numbered = null, Deployments = null };
		}

		var summary = ApplicabilitySummary.Create(
			source,
			versions,
			isPage: false,
			resolved: displayed,
			shortenStackLabel: shortenStackLabel
		);
		if (summary is null && (local.Numbered is not null || local.Projects is not null || local.Orchestration.Count > 0))
			return new ApplicabilitySummary("Unavailable in this scope", false, [new("Unavailable in this scope.", false)]);
		return summary;
	}

	private static bool OnlyAddsServerlessExclusion(ResolvedApplicability local, ResolvedApplicability enclosing)
	{
		if (
			local.Projects?.AllProjects?.All(a => a.Lifecycle == ProductLifecycle.Unavailable) != true
			|| local.Numbered is not { Count: 1 } numbered
			|| enclosing.Numbered is not { Count: 1 } parentNumbered
			|| numbered.Single() is not { Lifecycle: ProductLifecycle.Unspecified, Version: var child }
		)
			return false;
		var parent = parentNumbered.Single().Version;
		return Equals(child, parent) || (child is null or AllVersionsSpec && parent is null or AllVersionsSpec);
	}

	private static ResolvedApplicability WithoutRepeatedLifecycle(ResolvedApplicability local, ResolvedApplicability enclosing) =>
		local with
		{
			Numbered = WithoutRepeatedLifecycle(local.Numbered, enclosing.Numbered),
			Projects = local.Projects is { } projects && enclosing.Projects is { } parentProjects
				? new ServerlessProjectApplicability
				{
					Elasticsearch = WithoutRepeatedLifecycle(projects.Elasticsearch, parentProjects.Elasticsearch),
					Observability = WithoutRepeatedLifecycle(projects.Observability, parentProjects.Observability),
					Security = WithoutRepeatedLifecycle(projects.Security, parentProjects.Security),
					VectorDatabase = WithoutRepeatedLifecycle(projects.VectorDatabase, parentProjects.VectorDatabase)
				}
				: local.Projects,
			Deployments = local.Deployments is { } deployments && enclosing.Deployments is { } parentDeployments
				? new DeploymentApplicability
				{
					Ess = WithoutRepeatedLifecycle(deployments.Ess, parentDeployments.Ess),
					Ece = WithoutRepeatedLifecycle(deployments.Ece, parentDeployments.Ece),
					Eck = WithoutRepeatedLifecycle(deployments.Eck, parentDeployments.Eck),
					Self = WithoutRepeatedLifecycle(deployments.Self, parentDeployments.Self)
				}
				: local.Deployments,
			Orchestration = local.Orchestration.ToDictionary(
				entry => entry.Key,
				entry => WithoutRepeatedLifecycle(entry.Value, enclosing.Orchestration.GetValueOrDefault(entry.Key))!
			)
		};

	private static AppliesCollection? WithoutRepeatedLifecycle(AppliesCollection? local, AppliesCollection? enclosing)
	{
		if (local?.FirstOrDefault() is not { Lifecycle: var lifecycle } || enclosing is null)
			return local;
		if (lifecycle is ProductLifecycle.Unspecified or ProductLifecycle.Planned || ApplicabilityScopeResolver.IsExcluded(lifecycle))
			return local;
		// Keep local lifecycle transitions. A repeated lifecycle must cover every release in the child scope.
		if (local.Any(entry => entry.Lifecycle != lifecycle || !LifecycleCovers(entry, enclosing)))
			return local;
		return new AppliesCollection([.. local.Select(entry => entry with { Lifecycle = ProductLifecycle.Unspecified })]);
	}

	private static bool LifecycleCovers(Applicability local, AppliesCollection enclosing)
	{
		var covered = false;
		foreach (var entry in enclosing)
		{
			if (!ApplicabilityScopeResolver.TryIntersect(entry.Version, local.Version, out var overlap))
				continue;
			if (entry.Lifecycle != local.Lifecycle)
				return false;
			covered |= Equals(overlap, local.Version);
		}
		return covered;
	}

	private static DeploymentApplicability? WithoutInheritedLifecycle(DeploymentApplicability? inherited)
	{
		if (inherited is null)
			return null;

		static AppliesCollection? Neutralize(AppliesCollection? scope) =>
			scope is null
				? null
				: new AppliesCollection([
					.. scope.Select(
						a => ApplicabilityScopeResolver.IsExcluded(a.Lifecycle) ? a : a with { Lifecycle = ProductLifecycle.Unspecified }
					)
				]);

		return new DeploymentApplicability
		{
			Ess = Neutralize(inherited.Ess),
			Ece = Neutralize(inherited.Ece),
			Eck = Neutralize(inherited.Eck),
			Self = Neutralize(inherited.Self)
		};
	}
}
