// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Versions;
using Elastic.Markdown.Myst.Directives;
using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Myst.Directives.AppliesTo;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Elastic.Markdown.Myst.AppliesTo;

public sealed record ApplicabilityScope(
	ApplicableTo? Source,
	ResolvedApplicability? Enclosing,
	ResolvedApplicability? Local,
	ResolvedApplicability? Effective
)
{
	internal bool ExcludesNumberedAlternative { get; init; }
}

public static class ApplicabilityScopeResolver
{
	private static readonly object ScopeKey = new();
	private static readonly ServerlessProjectApplicability UnavailableProjects = ResolvedApplicability.AllProjects(new AppliesCollection([
		new Applicability { Lifecycle = ProductLifecycle.Unavailable }
	]));

	public static ApplicabilityScope? GetScope(MarkdownObject element) => element.GetData(ScopeKey) as ApplicabilityScope;

	public static void Resolve(MarkdownDocument document, ApplicableTo? page, string? sourcePath = null)
	{
		var resolved = page is null ? null : ResolvedApplicability.Resolve(page, isPage: true, sourcePath);
		var scope = new ApplicabilityScope(page, null, resolved, resolved);
		SetScope(document, scope);
		ResolveRegion(document, scope);
	}

	internal static void ResolveInclude(MarkdownDocument document, Block include)
	{
		if (GetScope(include) is not { } scope)
			return;
		var inherited = Inherit(scope);
		SetScope(document, inherited);
		ResolveRegion(document, inherited);
	}

	private static void ResolveRegion(ContainerBlock container, ApplicabilityScope inherited)
	{
		var sections = new Stack<(int Level, ApplicabilityScope Scope)>();
		for (var i = 0; i < container.Count; i++)
		{
			var block = container[i];
			if (block is HeadingBlock heading)
			{
				while (sections.TryPeek(out var previous) && previous.Level >= heading.Level)
					_ = sections.Pop();
				var parent = sections.TryPeek(out var enclosing) ? enclosing.Scope : inherited;
				var tag = i + 1 < container.Count ? container[i + 1] as AppliesToDirective : null;
				var section = ChildScope(parent, tag?.AppliesTo);
				sections.Push((heading.Level, section));
				SetScope(heading, section);
				if (tag is not null)
				{
					SetScope(tag, section);
					i++;
				}
				if (heading.Inline is not null)
					ResolveInline(heading.Inline, section);
				continue;
			}

			var context = sections.TryPeek(out var current) ? current.Scope : inherited;
			ResolveBlock(block, context);
		}
	}

	private static void ResolveBlock(Block block, ApplicabilityScope parent)
	{
		var source = block switch
		{
			IBlockAppliesTo directive => directive.AppliesTo,
			IApplicableToElement element => element.AppliesTo,
			_ => null
		};
		var scope = ChildScope(parent, source);
		if (block is AppliesItemBlock && scope is { Local: { } local, Effective: { } effective })
		{
			if (block.Parent is AppliesSwitchBlock { DisplayAsList: true })
				scope = scope with
				{
					Effective = effective with
					{
						Numbered = local.Numbered is null ? null : effective.Numbered,
						Projects = local.Projects is null ? null : effective.Projects,
						Deployments = local is { Numbered: null, Deployments: null } ? null : effective.Deployments,
						Orchestration = local.Orchestration
					}
				};
			else if (local is { Numbered: not null, Projects: null })
				scope = scope with { Effective = effective with { Projects = UnavailableProjects } };
			if (local is { Numbered: null, Deployments: null, Projects: not null })
				scope = scope with
				{
					Effective = scope.Effective with { Numbered = null, Deployments = null },
					ExcludesNumberedAlternative = true
				};
		}
		SetScope(block, scope);
		if (block is ContainerBlock container)
			ResolveRegion(container, scope);
		else if (block is LeafBlock { Inline: { } inline })
			ResolveInline(inline, scope);
	}

	private static void ResolveInline(ContainerInline container, ApplicabilityScope parent)
	{
		for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
		{
			if (inline is IApplicableToElement { AppliesTo: { } source })
				SetScope(inline, ChildScope(parent, source));
			else if (inline is ContainerInline nested)
				ResolveInline(nested, parent);
		}
	}

	private static void SetScope(MarkdownObject element, ApplicabilityScope scope) => element.SetData(ScopeKey, scope);

	private static ApplicabilityScope Inherit(ApplicabilityScope parent) =>
		new(null, parent.Effective, null, parent.Effective) { ExcludesNumberedAlternative = parent.ExcludesNumberedAlternative };

	private static ApplicabilityScope ChildScope(ApplicabilityScope parent, ApplicableTo? source)
	{
		if (source is null)
			return Inherit(parent);
		var local = ResolvedApplicability.Resolve(source, isPage: false);
		var enclosing = parent.Effective;
		var effective = enclosing is null ? local : Restrict(enclosing, local);
		if (parent.ExcludesNumberedAlternative)
			effective = effective with { Numbered = null, Deployments = null };
		return new ApplicabilityScope(source, enclosing, local, effective)
		{
			ExcludesNumberedAlternative = parent.ExcludesNumberedAlternative
		};
	}

	private static ResolvedApplicability Restrict(ResolvedApplicability enclosing, ResolvedApplicability local) =>
		local with
		{
			Numbered = RestrictVersions(enclosing.Numbered, local.Numbered),
			Projects = RestrictProjects(enclosing.Projects, local.Projects),
			Deployments = RestrictDeployments(enclosing, local),
			Orchestration = RestrictOrchestration(enclosing.Orchestration, local.Orchestration),
			ExactDeployments = local.Deployments is null ? enclosing.ExactDeployments : local.ExactDeployments || enclosing.ExactDeployments
		};

	private static IReadOnlyDictionary<string, AppliesCollection> RestrictOrchestration(
		IReadOnlyDictionary<string, AppliesCollection> enclosing,
		IReadOnlyDictionary<string, AppliesCollection> local
	)
	{
		if (enclosing.Count == 0 || local.Count == 0)
			return local.Count > 0 ? local : enclosing;
		var result = new Dictionary<string, AppliesCollection>();
		foreach (var (key, history) in local)
		{
			if (enclosing.TryGetValue(key, out var parent) && RestrictVersions(parent, history) is { Count: > 0 } intersection)
				result.Add(key, intersection);
			else if (history.All(entry => IsExcluded(entry.Lifecycle)))
				result.Add(key, history);
		}
		return result;
	}

	private static ServerlessProjectApplicability? RestrictProjects(
		ServerlessProjectApplicability? enclosing,
		ServerlessProjectApplicability? local
	)
	{
		if (enclosing is null || local is null)
			return local ?? enclosing;
		return new ServerlessProjectApplicability
		{
			Elasticsearch = RestrictOffering(enclosing.Elasticsearch, local.Elasticsearch, exact: true),
			Observability = RestrictOffering(enclosing.Observability, local.Observability, exact: true),
			Security = RestrictOffering(enclosing.Security, local.Security, exact: true),
			VectorDatabase = RestrictOffering(enclosing.VectorDatabase, local.VectorDatabase, exact: true)
		};
	}

	private static DeploymentApplicability? RestrictDeployments(ResolvedApplicability enclosing, ResolvedApplicability local)
	{
		if (enclosing.Deployments is not { } parent || local.Deployments is not { } child)
			return local.Deployments ?? enclosing.Deployments;
		var exact = enclosing.ExactDeployments;
		return new DeploymentApplicability
		{
			Ess = RestrictOffering(parent.Ess, child.Ess, exact),
			Self = RestrictOffering(parent.Self, child.Self, exact),
			Ece = RestrictOffering(parent.Ece, child.Ece, exact),
			Eck = RestrictOffering(parent.Eck, child.Eck, exact)
		};
	}

	private static AppliesCollection? RestrictOffering(AppliesCollection? enclosing, AppliesCollection? local, bool exact)
	{
		if (local is null || local.All(a => IsExcluded(a.Lifecycle)))
			return local;
		if (enclosing is null)
			return exact ? null : local;
		return enclosing.All(a => IsExcluded(a.Lifecycle)) ? enclosing : local;
	}

	private static AppliesCollection? RestrictVersions(AppliesCollection? enclosing, AppliesCollection? local)
	{
		if (enclosing is null || local is null)
			return local ?? enclosing;

		var effective = new List<Applicability>();
		foreach (var child in local)
		{
			foreach (var parent in enclosing)
			{
				if (!TryIntersect(parent.Version, child.Version, out var overlap))
					continue;
				var lifecycle = IsExcluded(parent.Lifecycle) && !IsExcluded(child.Lifecycle) ? parent.Lifecycle : child.Lifecycle;
				effective.Add(child with { Version = overlap, Lifecycle = lifecycle });
			}
		}
		return new AppliesCollection([.. effective.Distinct().OrderDescending()]);
	}

	internal static bool TryIntersect(VersionSpec? enclosing, VersionSpec? local, out VersionSpec? overlap)
	{
		overlap = local;
		if (enclosing is null or AllVersionsSpec)
			return true;
		if (local is null or AllVersionsSpec)
		{
			overlap = enclosing;
			return true;
		}

		var min = enclosing.Min >= local.Min ? enclosing.Min : local.Min;
		var leftEnd = End(enclosing);
		var rightEnd = End(local);
		var max = leftEnd is not null && (rightEnd is null || leftEnd <= rightEnd) ? leftEnd : rightEnd;
		if (max is not null && min > max)
			return false;
		if (min == local.Min && Equals(max, rightEnd))
			return true;
		if (min == enclosing.Min && Equals(max, leftEnd))
		{
			overlap = enclosing;
			return true;
		}

		var showMinPatch = min == local.Min ? local.ShowMinPatch : enclosing.ShowMinPatch;
		var showMaxPatch = Equals(max, rightEnd) ? local.ShowMaxPatch : enclosing.ShowMaxPatch;
		overlap = max switch
		{
			null => VersionSpec.GreaterThanOrEqual(min, showMinPatch),
			_ when min == max => VersionSpec.Exact(min, showMinPatch || showMaxPatch),
			_ => VersionSpec.Range(min, max, showMinPatch, showMaxPatch)
		};
		return true;
	}

	private static SemVersion? End(VersionSpec spec) => spec.Kind == VersionSpecKind.Exact ? spec.Min : spec.Max;

	internal static bool IsExcluded(ProductLifecycle lifecycle) =>
		lifecycle is ProductLifecycle.Unavailable or ProductLifecycle.Removed or ProductLifecycle.Discontinued;
}
