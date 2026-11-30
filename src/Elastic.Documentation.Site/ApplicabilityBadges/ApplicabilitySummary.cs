// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Versions;

namespace Elastic.Documentation.Site.ApplicabilityBadges;

public enum ApplicabilitySummaryGroup
{
	Serverless,
	Versions,
	Deployments,
	Orchestration,
	Products
}

public sealed record ApplicabilitySummaryLine(string Text, bool Available = true)
{
	public ApplicabilitySummaryGroup Group { get; init; }
	public string? DisplayName { get; init; }
	public IReadOnlyList<string> Types { get; init; } = [];
	public string? Status { get; init; }
	public ProductLifecycle Lifecycle { get; init; } = ProductLifecycle.Unspecified;
	public bool BecameGenerallyAvailable { get; init; }
	public string? VisibleStatus => Lifecycle == ProductLifecycle.GenerallyAvailable && !BecameGenerallyAvailable ? null : Status;
	public bool Unavailable { get; init; }
	public string? Help { get; init; }
}

/// <summary>Shared availability wording for the HTML summary, popovers, and Markdown.</summary>
public sealed record ApplicabilitySummary(string Label, bool ServerlessUnavailable, IReadOnlyList<ApplicabilitySummaryLine> Details)
{
	public string? StackVersions { get; init; }
	public bool HasEarlierStackVersions { get; init; }
	public bool StackBadge { get; init; }
	public bool HasServerless { get; init; }
	public bool HasProjectLimits { get; init; }
	public bool HasDeploymentLimits { get; init; }
	public IReadOnlyList<string> ExcludedServerlessProjects { get; init; } = [];
	public IReadOnlyList<string> ExcludedDeployments { get; init; } = [];

	public static ApplicabilitySummary? Create(
		ApplicableTo source,
		VersionsConfiguration versions,
		bool isPage,
		string? sourcePath = null,
		ResolvedApplicability? resolved = null
	)
	{
		if (source == ApplicableTo.All || source == ApplicableTo.Default)
			return null;
		var scope = resolved ?? ResolvedApplicability.Resolve(source, isPage, sourcePath);
		var labels = new List<string>();
		var details = new List<ApplicabilitySummaryLine>();
		var excludesServerless = false;
		IReadOnlyList<string> excludedProjects = [];
		if (scope.Projects is { } projects)
		{
			(string Name, string Label, AppliesCollection? Scope)[] projectTypes =
			[
				("Elasticsearch", "Elasticsearch", projects.Elasticsearch),
				("Observability", "Observability", projects.Observability),
				("Security", "Security", projects.Security),
				("Elasticsearch Vector Database", "VectorDB", projects.VectorDatabase)
			];
			if (projects.AllProjects is { } all)
			{
				excludesServerless = all.All(IsUnavailable);
				var projectLabels = projectTypes.Select(p => p.Label).ToArray();
				foreach (var status in all)
					details.Add(FormatLine("Elastic Cloud Serverless", status.Lifecycle, "in") with
					{
						Group = ApplicabilitySummaryGroup.Serverless,
						Types = projectLabels,
						DisplayName = "",
						BecameGenerallyAvailable = BecameGa(status, all)
					});
			}
			else
			{
				foreach (var group in projectTypes.Where(p => p.Scope is not null).GroupBy(p => p.Scope!))
				{
					var projectNames = JoinNames(group.Select(p => p.Name));
					var projectLabels = group.Select(p => p.Label).ToArray();
					foreach (var status in group.Key)
						details.Add(FormatLine($"Elastic Cloud Serverless for {projectNames} projects", status.Lifecycle, "in") with
						{
							Group = ApplicabilitySummaryGroup.Serverless,
							DisplayName = null,
							Types = projectLabels,
							BecameGenerallyAvailable = BecameGa(status, group.Key)
						});
				}
				excludesServerless = scope.IsNewSyntax && details.Count > 0 && details.All(line => line.Unavailable);
				if (scope.IsNewSyntax)
					excludedProjects = projectTypes.Where(p => p.Scope is null).Select(p => p.Label).ToArray();
			}
			var selectedProjects = projectTypes.Where(p => p.Scope is not null).Select(p => p.Label).ToArray();
			labels.Add(!isPage && !excludesServerless && selectedProjects is [var project] ? $"Serverless {project}" : "Serverless");
		}

		(string Name, AppliesCollection? Scope, ApplicabilityMappings.ApplicabilityDefinition Mapping)[] deployments =
		[
			("Elastic Cloud Hosted", scope.Deployments?.Ess, ApplicabilityMappings.Ech),
			("Elastic Cloud Enterprise", scope.Deployments?.Ece, ApplicabilityMappings.Ece),
			("Elastic Cloud on Kubernetes", scope.Deployments?.Eck, ApplicabilityMappings.Eck),
			("self-managed Elastic deployments", scope.Deployments?.Self, ApplicabilityMappings.Self)
		];
		var excludedDeployments = scope.ExactDeployments && scope.Deployments is not null
			? deployments.Where(d => d.Scope is null).Select(d => ShortDeployment(d.Mapping)).ToArray()
			: [];
		var hasDeploymentLimits = excludedDeployments.Length > 0 || deployments.Any(d => d.Scope?.Any(IsUnavailable) == true);
		var hasProjectLimits = !excludesServerless && (excludedProjects.Count > 0 || details.Any(line => line.Unavailable));

		string? stackVersions = null;
		var hasEarlierStackVersions = false;
		if (scope.Numbered is { } stack)
		{
			var defaultDeploymentTypes = deployments.Where(d => d.Scope is null).Select(d => ShortDeployment(d.Mapping)).ToArray();
			var versioning = versions.GetVersioningSystem(VersioningSystemId.Stack);
			var releases = string.Join(", ", stack.Select(a => ShortVersion(a, versioning, isPage)).Distinct());
			var selectedDeployments = !isPage && source.Resolved?.Deployments is not null
				? deployments
					.Where(d => d.Scope?.Any(a => IsAvailable(a.Lifecycle)) == true)
					.Select(d => ShortDeployment(d.Mapping))
					.ToArray()
				: [];
			var deploymentLabel = selectedDeployments is [var deployment] ? deployment : null;
			labels.Add(
				isPage || (stack.Count == 1 && releases.Length > 0)
					? $"{deploymentLabel ?? "Elastic"} {releases}".TrimEnd()
					: deploymentLabel ?? "Elastic Stack"
			);
			stackVersions = isPage
				? string.Join(", ", stack.Select(a => PageStackVersion(a, versioning)).Where(v => v.Length > 0).Distinct())
				: releases;
			hasEarlierStackVersions = isPage
				&& stack.Any(a => IsAvailable(a.Lifecycle) && a.Version is null or AllVersionsSpec or { Min.Major: < 9 });
			foreach (var applicability in stack)
			{
				var future = IsFuture(applicability, versioning);
				var stackName = !isPage && applicability.Version is null or AllVersionsSpec ? "Elastic Stack" : "Elastic";
				var name = future ? stackName : LongVersion(stackName, applicability, isPage);
				var becameGa = BecameGa(applicability, stack);
				var release = stack.Count > 1 && !future ? ShortVersion(applicability, versioning, broadStack: true) : null;
				if (!scope.ExactDeployments || scope.Deployments is null)
				{
					var line = FormatLine(name, applicability.Lifecycle, "in", future) with
					{
						Group = ApplicabilitySummaryGroup.Versions,
						BecameGenerallyAvailable = becameGa
					};
					if (isPage || scope.ExactDeployments)
					{
						line = line with
						{
							Group = ApplicabilitySummaryGroup.Deployments,
							DisplayName = defaultDeploymentTypes.Length == 0 ? line.DisplayName : release,
							Types = defaultDeploymentTypes
						};
					}
					details.Add(line);
					continue;
				}

				foreach (var group in deployments
					.Where(d => d.Scope is not null)
					.SelectMany(d => d.Scope!.Select(a => (d.Name, d.Mapping, a.Lifecycle)))
					.GroupBy(d => d.Lifecycle))
				{
					var status = group.Key == ProductLifecycle.Unspecified ? applicability.Lifecycle : group.Key;
					var environments = JoinNames(group.Select(d => d.Name));
					details.Add(FormatLine($"{name} on {environments}", status, "in", future) with
					{
						Group = ApplicabilitySummaryGroup.Deployments,
						DisplayName = release,
						Types = [.. group.Select(d => ShortDeployment(d.Mapping))],
						BecameGenerallyAvailable = group.Key == ProductLifecycle.Unspecified && becameGa
					});
				}
			}
		}

		if (!scope.ExactDeployments)
		{
			foreach (var (name, applicability, mapping) in deployments)
			{
				if (applicability is null)
					continue;
				if (scope.Numbered is null)
					labels.Add(mapping.Key);
				var versioning = versions.GetVersioningSystem(mapping.VersioningSystemId);
				foreach (var status in applicability)
				{
					var future = IsFuture(status, versioning);
					details.Add(FormatLine(future ? name : LongVersion(name, status), status.Lifecycle, "on", future) with
					{
						Group = ApplicabilitySummaryGroup.Deployments,
						DisplayName = future ? null : ShortVersion(status, versioning),
						Types = [ShortDeployment(mapping)],
						BecameGenerallyAvailable = BecameGa(status, applicability)
					});
				}
			}
		}

		foreach (var (key, values) in scope.Orchestration)
		{
			var (shortName, name, id) = key switch
			{
				ApplicabilityKeys.Ece => ("ECE", "Elastic Cloud Enterprise", VersioningSystemId.Ece),
				ApplicabilityKeys.Eck => ("ECK", "Elastic Cloud on Kubernetes", VersioningSystemId.Eck),
				ApplicabilityKeys.Ech => ("Hosted", "Elastic Cloud Hosted administration", VersioningSystemId.Ess),
				ApplicabilityKeys.Serverless =>
					("Serverless administration", "Elastic Cloud Serverless project administration", VersioningSystemId.Serverless),
				_ => ("Elastic Cloud", "Elastic Cloud account administration", VersioningSystemId.Serverless)
			};
			var versioning = versions.GetVersioningSystem(id);
			labels.Add(
				$"{shortName} {string.Join(", ", values.Select(a => ShortVersion(a, versioning)).Where(v => v.Length > 0).Distinct())}".TrimEnd()
			);
			foreach (var applicability in values)
			{
				var future = IsFuture(applicability, versioning);
				details.Add(FormatLine(future ? name : LongVersion(name, applicability), applicability.Lifecycle, "in", future) with
				{
					Group = ApplicabilitySummaryGroup.Orchestration,
					BecameGenerallyAvailable = BecameGa(applicability, values)
				});
			}
		}

		if (source.Product is not null || source.ProductApplicability is not null)
		{
			var products = new ApplicableToViewModel
			{
				AppliesTo = new ApplicableTo { Product = source.Product, ProductApplicability = source.ProductApplicability },
				Inline = !isPage,
				VersionsConfig = versions
			};
			foreach (var item in products.GetApplicabilityItems())
			{
				labels.Add($"{item.Key} {item.RenderData.Version}".TrimEnd());
				var product = item.ApplicabilityDefinition.DisplayName.Replace("&nbsp;", " ");
				var versioning = versions.GetVersioningSystem(item.ApplicabilityDefinition.VersioningSystemId);
				var availabilityItems = item.RenderData.PopoverData?.AvailabilityItems ?? [];
				var history = availabilityItems.Select(a => a.SourceApplicability).OfType<Applicability>().ToArray();
				foreach (var availability in availabilityItems)
				{
					var nameWithoutGa = availability.SourceApplicability is { Lifecycle: ProductLifecycle.GenerallyAvailable } applicability
						&& !IsFuture(applicability, versioning)
						&& !BecameGa(applicability, history) ? LongVersion(product, applicability) : null;
					details.Add(new ApplicabilitySummaryLine($"{product} ({availability.Text.ToLowerInvariant()}).")
					{
						Group = ApplicabilitySummaryGroup.Products,
						Help = availability.LifecycleDescription,
						DisplayName = nameWithoutGa ?? (availability.LifecycleDescription is not null ? product : null),
						Status = nameWithoutGa is null && availability.LifecycleDescription is not null ? availability.Text : null
					});
				}
			}
		}

		return details.Count == 0
			? null
			: new ApplicabilitySummary(string.Join(" · ", labels), excludesServerless, details)
			{
				StackVersions = stackVersions,
				HasEarlierStackVersions = hasEarlierStackVersions,
				StackBadge = scope.Numbered is not null || (scope.IsNewSyntax && scope.Projects is not null),
				HasServerless = scope.Projects is not null,
				HasProjectLimits = hasProjectLimits,
				HasDeploymentLimits = hasDeploymentLimits,
				ExcludedServerlessProjects = excludedProjects,
				ExcludedDeployments = excludedDeployments
			};
	}

	public string ToMarkdown()
	{
		var available = Details.Where(line => line.Available).Select(line => $"- {line.Text}");
		var other = Details.Where(line => !line.Available).Select(line => line.Text);
		var sections = new List<string>();
		if (Details.Any(line => line.Available))
			sections.Add("**Available on**\n\n" + string.Join('\n', available));
		sections.AddRange(other);
		return string.Join("\n\n", sections);
	}

	private static ApplicabilitySummaryLine FormatLine(string name, ProductLifecycle status, string preposition, bool future = false)
	{
		if (future && status != ProductLifecycle.Unavailable)
		{
			var planned = status switch
			{
				ProductLifecycle.Deprecated => "deprecation planned",
				ProductLifecycle.Removed => "removal planned",
				_ => "planned"
			};
			return new ApplicabilitySummaryLine($"{name} ({planned}).", false)
			{
				DisplayName = name,
				Status = char.ToUpperInvariant(planned[0]) + planned[1..],
				Help = LifecycleDescriptions.GetDescriptionWithProduct(status, isReleased: false, name)
					?? "This functionality is planned for a future release."
			};
		}
		var wording = status switch
		{
			ProductLifecycle.Unavailable => $"Unavailable {preposition} {name}.",
			ProductLifecycle.Unspecified => $"{name}.",
			_ => $"{name} ({ProductLifecycleInfo.GetDisplayText(status).ToLowerInvariant()})."
		};
		return new ApplicabilitySummaryLine(wording, IsAvailable(status))
		{
			DisplayName = name,
			Status = status == ProductLifecycle.Unspecified ? null : ProductLifecycleInfo.GetDisplayText(status),
			Lifecycle = status,
			Unavailable = status == ProductLifecycle.Unavailable,
			Help = status switch
			{
				ProductLifecycle.Planned => "This functionality is planned for a future release.",
				ProductLifecycle.Development => "This functionality is still in development.",
				ProductLifecycle.Discontinued => "Elastic no longer offers this functionality.",
				ProductLifecycle.Unavailable => null,
				_ => LifecycleDescriptions.GetDescriptionWithProduct(status, !future, name)
			}
		};
	}

	private static string ShortDeployment(ApplicabilityMappings.ApplicabilityDefinition deployment) =>
		deployment == ApplicabilityMappings.Self ? "self-managed" : deployment.Key;

	private static bool BecameGa(Applicability current, IEnumerable<Applicability> history)
	{
		if (current.Lifecycle != ProductLifecycle.GenerallyAvailable || current.Version is null or AllVersionsSpec)
			return false;

		var previous = history.Where(entry => entry.Version is null or AllVersionsSpec || entry.Version.Min < current.Version.Min).MaxBy(
			entry => entry.Version is null or AllVersionsSpec ? ZeroVersion.Instance : entry.Version.Min
		);
		return previous?.Lifecycle is { } lifecycle and not (ProductLifecycle.GenerallyAvailable or ProductLifecycle.Unspecified);
	}

	private static bool IsUnavailable(Applicability applicability) => applicability.Lifecycle == ProductLifecycle.Unavailable;

	private static bool IsAvailable(ProductLifecycle status) =>
		status is not (ProductLifecycle.Unavailable or ProductLifecycle.Removed or ProductLifecycle.Planned or ProductLifecycle.Discontinued);

	private static bool IsFuture(Applicability applicability, VersioningSystem system) =>
		system.IsVersioned() && applicability.Version is not (null or AllVersionsSpec) && applicability.Version.Min > system.Current;

	private static string VersionName(SemVersion version, bool showPatch) =>
		showPatch ? $"{version.Major}.{version.Minor}.{version.Patch}" : $"{version.Major}.{version.Minor}";

	private static string ShortVersion(Applicability applicability, VersioningSystem system, bool broadStack = false)
	{
		if (IsFuture(applicability, system))
			return "(planned)";
		return applicability.Version is null or AllVersionsSpec
			? broadStack ? "<9.0+" : ""
			: applicability.Version.ToString().Replace("!", "");
	}

	private static string PageStackVersion(Applicability applicability, VersioningSystem system) => applicability.Version switch
	{
		null or AllVersionsSpec => "9.0+",
		{ Min.Major: >= 9 } => ShortVersion(applicability, system),
		{ Kind: VersionSpecKind.GreaterThanOrEqual } => "9.0+",
		{ Max: { Major: >= 9 } max } range =>
			VersionSpec.Range(new SemVersion(9, 0, 0), max, showMaxPatch: range.ShowMaxPatch).ToString().Replace("!", ""),
		_ => ""
	};

	private static string LongVersion(string name, Applicability applicability, bool broadStack = false)
	{
		if (applicability.Version is not { } version || version is AllVersionsSpec)
			return broadStack ? $"{name} versions from before 9.0 onward" : name;
		var min = VersionName(version.Min, version.ShowMinPatch);
		return version.Kind switch
		{
			VersionSpecKind.Range => $"{name} {min} through {VersionName(version.Max!, version.ShowMaxPatch)}",
			VersionSpecKind.GreaterThanOrEqual => $"{name} {min} or later",
			_ => $"{name} {min}"
		};
	}

	private static string JoinNames(IEnumerable<string> names)
	{
		var values = names.ToArray();
		return values.Length <= 1 ? string.Join("", values) : $"{string.Join(", ", values[..^1])} and {values[^1]}";
	}
}
