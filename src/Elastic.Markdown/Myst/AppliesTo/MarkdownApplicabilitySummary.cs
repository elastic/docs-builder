// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Site.ApplicabilityBadges;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.AppliesTo;

internal static class MarkdownApplicabilitySummary
{
	public static ApplicabilitySummary? ForTag(ApplicableTo source, VersionsConfiguration versions, MarkdownObject? element)
	{
		if (!FeatureFlags.AppliesToV2Enabled)
			return null;
		var scope = element is null ? null : ApplicabilityScopeResolver.GetScope(element);
		return Create(source, versions, scope);
	}

	internal static ApplicabilitySummary? Create(ApplicableTo source, VersionsConfiguration versions, ApplicabilityScope? scope)
	{
		if (scope is not { Local: { } local, Effective: { } effective })
			return ApplicabilitySummary.Create(source, versions, isPage: false);

		var displayed = local with
		{
			Numbered = local.Numbered is null ? null : effective.Numbered,
			Projects = local.Projects is null ? null : effective.Projects,
			Deployments = local.Deployments ?? (local.Numbered is null ? null : WithoutInheritedLifecycle(effective.Deployments)),
			ExactDeployments = effective.ExactDeployments
		};
		if (local.Deployments is not null)
			displayed = displayed with { Deployments = effective.Deployments };

		var summary = ApplicabilitySummary.Create(source, versions, isPage: false, resolved: displayed);
		if (summary is null && (local.Numbered is not null || local.Projects is not null))
			return new ApplicabilitySummary("Unavailable in this scope", false, [new("Unavailable in this scope.", false)]);
		if (summary is null || scope is not { Local.Numbered: not null, Local.Projects: null, Effective.Projects: { } inherited })
			return summary;

		// The compact label identifies both release streams. The detail remains about the local change.
		var unavailable = inherited.AllProjects?.All(a => a.Lifecycle == ProductLifecycle.Unavailable) == true;
		return summary with { Label = $"Serverless · {summary.Label}", ServerlessUnavailable = unavailable };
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
