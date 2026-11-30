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
	Deployments,
	Orchestration,
	Products
}

public sealed record ApplicabilityHeaderBadge(string Label, string? Status = null, string? Help = null);

public sealed record OrchestratorBadge(
	ApplicabilityHeaderBadge Header,
	string InlineLabel,
	IReadOnlyList<ApplicabilitySummaryLine> Details,
	bool Unavailable
);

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
	public string? PlannedText { get; init; }
}

public sealed record ApplicabilityInlinePart(string Label, string? Unavailability = null);

/// <summary>Shared availability wording for the HTML summary, popovers, and Markdown.</summary>
public sealed record ApplicabilitySummary(string Label, bool ServerlessUnavailable, IReadOnlyList<ApplicabilitySummaryLine> Details)
{
	public IReadOnlyList<ApplicabilityInlinePart> InlineParts { get; init; } = [];
	public IReadOnlyList<ApplicabilityHeaderBadge> StackVersionBadges { get; init; } = [];
	public IReadOnlyList<OrchestratorBadge> OrchestratorBadges { get; init; } = [];
	public bool HasOnlyOrchestratorBadges =>
		OrchestratorBadges.Count > 0 && Details.All(detail => detail.Group == ApplicabilitySummaryGroup.Orchestration);
	public string StackVersions => string.Join(", ", StackVersionBadges.Select(badge => badge.Label));
	public ApplicabilityHeaderBadge ServerlessBadge { get; init; } = new("Serverless");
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
		ResolvedApplicability? resolved = null,
		bool shortenStackLabel = false
	)
	{
		if (source == ApplicableTo.All || source == ApplicableTo.Default)
			return null;
		var scope = resolved ?? ResolvedApplicability.Resolve(source, isPage, sourcePath);
		var labels = new List<string>();
		var details = new List<ApplicabilitySummaryLine>();
		var serverlessBadge = new ApplicabilityHeaderBadge("Serverless");
		var excludesServerless = false;
		string? inlineServerlessLabel = null;
		string? inlineStackLabel = null;
		string? inlineStackScope = null;
		IReadOnlyList<string> excludedProjects = [];
		if (scope.Projects is { } projects)
		{
			var all = projects.AllProjects;
			var serverlessLifecycle = scope.IsNewSyntax
				? scope.StackServerlessLifecycle
				: all is { Count: 1 } ? all.Single().Lifecycle : null;
			if (isPage && serverlessLifecycle is { } lifecycle and not ProductLifecycle.Unavailable)
				serverlessBadge = HeaderBadge("Serverless", lifecycle, "Elastic Cloud Serverless");

			(string Name, string Label, AppliesCollection? Scope)[] projectTypes =
			[
				("Elasticsearch", "Elasticsearch", projects.Elasticsearch),
				("Observability", "Observability", projects.Observability),
				("Security", "Security", projects.Security),
				("Elasticsearch Vector Database", "VectorDB", projects.VectorDatabase)
			];
			if (all is not null)
			{
				excludesServerless = all.All(IsUnavailable);
				var projectLabels = projectTypes.Select(p => p.Label).ToArray();
				foreach (var status in all)
				{
					var line = FormatLine("Elastic Cloud Serverless", status.Lifecycle, "in");
					details.Add(line with
					{
						Group = ApplicabilitySummaryGroup.Serverless,
						Types = projectLabels,
						DisplayName = "",
						BecameGenerallyAvailable = BecameGa(status, all),
						Status = serverlessBadge.Status is not null && status.Lifecycle == serverlessLifecycle ? null : line.Status
					});
				}
			}
			else
			{
				foreach (var group in projectTypes.Where(p => p.Scope is not null).GroupBy(p => p.Scope!))
				{
					var projectNames = JoinNames(group.Select(p => p.Name));
					var projectLabels = group.Select(p => p.Label).ToArray();
					foreach (var status in group.Key)
					{
						var line = FormatLine($"Elastic Cloud Serverless for {projectNames} projects", status.Lifecycle, "in");
						details.Add(line with
						{
							Group = ApplicabilitySummaryGroup.Serverless,
							DisplayName = null,
							Types = projectLabels,
							BecameGenerallyAvailable = BecameGa(status, group.Key) ||
								(serverlessBadge.Status is not null && status.Lifecycle != serverlessLifecycle),
							Status = serverlessBadge.Status is not null && status.Lifecycle == serverlessLifecycle ? null : line.Status
						});
					}
				}
				excludesServerless = scope.IsNewSyntax && details.Count > 0 && details.All(line => line.Unavailable);
				if (scope.IsNewSyntax || details.Any(line => line.Available))
					excludedProjects = projectTypes.Where(p => p.Scope is null).Select(p => p.Label).ToArray();
			}
			var selectedProjects = projectTypes.Where(p => p.Scope is not null).Select(p => p.Label).ToArray();
			inlineServerlessLabel = !isPage && !excludesServerless && selectedProjects is [var project]
				? $"Serverless {project}"
				: "Serverless";
			labels.Add(inlineServerlessLabel);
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

		var stackVersionBadges = new List<ApplicabilityHeaderBadge>();
		var hasEarlierStackVersions = false;
		var stack = scope.Numbered;
		var stackVersioning = stack is null ? null : versions.GetVersioningSystem(VersioningSystemId.Stack);
		var hideUnreleasedStack = stack is not null
			&& stackVersioning is not null
			&& details.Any(line => line.Available || line.Lifecycle is ProductLifecycle.Removed or ProductLifecycle.Discontinued)
			&& stack.All(entry => IsFuture(entry, stackVersioning));
		if (stack is not null && stackVersioning is not null && !hideUnreleasedStack)
		{
			var defaultDeploymentTypes = deployments.Where(d => d.Scope is null).Select(d => ShortDeployment(d.Mapping)).ToArray();
			var releases = isPage ? string.Join(", ", stack.Select(a => ShortVersion(a, stackVersioning, isPage)).Distinct()) : "";
			var selectedDeployments = !isPage && source.Resolved?.Deployments is not null
				? deployments
					.Where(d => d.Scope?.Any(a => IsAvailable(a.Lifecycle)) == true)
					.Select(d => ShortDeployment(d.Mapping))
					.ToArray()
				: [];
			if (!isPage && stack.Count > 0)
				(inlineStackLabel, inlineStackScope) = InlineStackVersion(stack, stackVersioning, selectedDeployments, shortenStackLabel);
			labels.Add(inlineStackLabel ?? $"Elastic {releases}".TrimEnd());
			hasEarlierStackVersions = isPage
				&& stack.Any(a => IsAvailable(a.Lifecycle) && a.Version is null or AllVersionsSpec or { Min.Major: < 9 });
			foreach (var applicability in stack)
			{
				var future = IsFuture(applicability, stackVersioning);
				var stackName = !isPage && (shortenStackLabel || applicability.Version is null or AllVersionsSpec)
					? "Elastic Stack"
					: "Elastic";
				var name = future ? stackName : LongVersion(stackName, applicability, isPage);
				var plannedRelease = future ? PlannedRelease("Elastic Stack", applicability) : null;
				var becameGa = BecameGa(applicability, stack);
				var headerStatus = false;
				if (isPage && PageStackVersion(applicability, stackVersioning) is { Length: > 0 } version)
				{
					var badge = future
						? new ApplicabilityHeaderBadge(version)
						: HeaderBadge(version, applicability.Lifecycle, name, becameGa);
					if (!stackVersionBadges.Contains(badge))
						stackVersionBadges.Add(badge);
					headerStatus = badge.Status is not null;
				}
				var release = stack.Count > 1 && !future ? ShortVersion(applicability, stackVersioning, broadStack: true) : null;
				if (!scope.ExactDeployments || scope.Deployments is null)
				{
					var line = FormatLine(name, applicability.Lifecycle, "in", future, plannedRelease);
					line = line with
					{
						Group = ApplicabilitySummaryGroup.Deployments,
						BecameGenerallyAvailable = becameGa,
						Status = headerStatus ? null : line.Status
					};
					if (isPage || scope.ExactDeployments)
					{
						line = line with
						{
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
					var plannedDeployment = plannedRelease is null ? null : $"{plannedRelease} on {environments}";
					var line = FormatLine($"{name} on {environments}", status, "in", future, plannedDeployment);
					details.Add(line with
					{
						Group = ApplicabilitySummaryGroup.Deployments,
						DisplayName = release,
						Types = [.. group.Select(d => ShortDeployment(d.Mapping))],
						BecameGenerallyAvailable = (group.Key == ProductLifecycle.Unspecified && becameGa) ||
							(headerStatus && status != applicability.Lifecycle),
						Status = headerStatus && status == applicability.Lifecycle ? null : line.Status
					});
				}
			}
		}

		if (!scope.ExactDeployments && !hideUnreleasedStack)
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
					details.Add(FormatLine(
						future ? name : LongVersion(name, status),
						status.Lifecycle,
						"on",
						future,
						future ? PlannedRelease(name, status) : null
					) with
					{
						Group = ApplicabilitySummaryGroup.Deployments,
						DisplayName = future ? null : ShortVersion(status, versioning),
						Types = [ShortDeployment(mapping)],
						BecameGenerallyAvailable = BecameGa(status, applicability)
					});
				}
			}
		}

		var orchestratorBadges = new List<OrchestratorBadge>();
		foreach (var (key, values) in scope.Orchestration)
		{
			var (shortName, name, scopeName, id) = key switch
			{
				ApplicabilityKeys.Ece => ("ECE", "Elastic Cloud Enterprise", "Elastic Cloud Enterprise", VersioningSystemId.Ece),
				ApplicabilityKeys.Eck => ("ECK", "Elastic Cloud on Kubernetes", "Elastic Cloud on Kubernetes", VersioningSystemId.Eck),
				ApplicabilityKeys.Ech => ("Hosted", "Elastic Cloud Hosted", "Elastic Cloud Hosted administration", VersioningSystemId.None),
				ApplicabilityKeys.Serverless =>
					("Serverless administration", "Elastic Cloud Serverless", "Elastic Cloud Serverless project administration", VersioningSystemId.None),
				ApplicabilityKeys.Self => ("Self-managed", "Self-managed", "Self-managed administration", VersioningSystemId.None),
				ApplicabilityKeys.Ecloud => ("Elastic Cloud", "Elastic Cloud", "Elastic Cloud administration", VersioningSystemId.None),
				_ => (key, key, key, VersioningSystemId.None)
			};
			var versioning = id == VersioningSystemId.None ? VersioningSystem.None : versions.GetVersioningSystem(id);
			var current = values.FirstOrDefault(a => !IsFuture(a, versioning)) ?? values.First();
			var version = ShortVersion(current, versioning).TrimStart('=');
			var inlineLabel = $"{shortName} {version}".TrimEnd();
			var headerLabel = $"{name} {version}".TrimEnd();
			var header = IsFuture(current, versioning)
				? new ApplicabilityHeaderBadge(headerLabel)
				: HeaderBadge(headerLabel, current.Lifecycle, scopeName, BecameGa(current, values));
			var platformDetails = new List<ApplicabilitySummaryLine>();
			foreach (var applicability in values)
			{
				var future = IsFuture(applicability, versioning);
				platformDetails.Add(FormatLine(
					future ? scopeName : LongVersion(scopeName, applicability),
					applicability.Lifecycle,
					"in",
					future,
					future ? PlannedRelease(scopeName, applicability) : null
				) with
				{ Group = ApplicabilitySummaryGroup.Orchestration, BecameGenerallyAvailable = BecameGa(applicability, values) });
			}
			labels.Add(inlineLabel);
			details.AddRange(platformDetails);
			orchestratorBadges.Add(new OrchestratorBadge(header, inlineLabel, platformDetails, IsUnavailable(current)));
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

		var label = string.Join(" · ", labels);
		IReadOnlyList<ApplicabilityInlinePart> inlineParts = [];
		if (!isPage && orchestratorBadges.Count == 0 && source.Product is null && source.ProductApplicability is null)
		{
			var excludesStack = inlineStackLabel is not null && stack!.All(IsUnavailable);
			if (inlineStackLabel is not null && inlineServerlessLabel is not null)
			{
				var (stackPart, serverlessPart) = InlineStackAndServerless(
					inlineStackLabel,
					inlineServerlessLabel,
					stack!,
					stackVersioning!,
					scope.Projects!
				);
				label = $"{stackPart}, {serverlessPart}";
				if (excludesStack || excludesServerless)
					inlineParts =
					[
						new(stackPart, excludesStack ? $"Not available on {inlineStackScope}" : null),
						new(serverlessPart, excludesServerless ? "Not available on Serverless" : null)
					];
			}
			else if (excludesStack)
				inlineParts = [new(inlineStackLabel!, $"Not available on {inlineStackScope}")];
			else if (excludesServerless && scope.Deployments is null)
				inlineParts = [new("Serverless", "Not available on Serverless")];
		}
		return details.Count == 0
			? null
			: new ApplicabilitySummary(label, excludesServerless, details)
			{
				StackVersionBadges = stackVersionBadges,
				OrchestratorBadges = orchestratorBadges,
				InlineParts = inlineParts,
				ServerlessBadge = serverlessBadge,
				HasEarlierStackVersions = hasEarlierStackVersions,
				StackBadge = scope.Numbered is not null
					|| (scope.Projects is not null && scope.Deployments is null && orchestratorBadges.Count == 0),
				HasServerless = scope.Projects is not null,
				HasProjectLimits = hasProjectLimits,
				HasDeploymentLimits = !hideUnreleasedStack && hasDeploymentLimits,
				ExcludedServerlessProjects = excludedProjects,
				ExcludedDeployments = excludedDeployments
			};
	}

	private static Applicability CurrentStackRelease(AppliesCollection stack, VersioningSystem system) =>
		stack.FirstOrDefault(entry => !IsFuture(entry, system)) ?? stack.First();

	private static (string Label, string Scope) InlineStackVersion(
		AppliesCollection stack,
		VersioningSystem system,
		string[] deployments,
		bool shortenStackLabel
	)
	{
		var release = CurrentStackRelease(stack, system);
		var version = release.Version is { Kind: VersionSpecKind.Range } range && stack.Any(entry => IsFuture(entry, system))
			? $"{VersionName(range.Min, range.ShowMinPatch)}+"
			: ShortVersion(release, system).TrimStart('=');
		var subject = deployments switch
		{
			[var deployment] => deployment,
			[var first, var second] when version.Length == 0 => $"{first}, {second}",
			_ => "Elastic Stack"
		};
		var scope = $"{subject} {version}".TrimEnd();
		if (!shortenStackLabel || subject != "Elastic Stack")
			return (scope, scope);
		var label = version switch
		{
			"" => "Stack",
			"(planned)" => "Stack (planned)",
			_ => version
		};
		return (label, scope);
	}

	private static (string Stack, string Serverless) InlineStackAndServerless(
		string stackLabel,
		string serverlessLabel,
		AppliesCollection stack,
		VersioningSystem system,
		ServerlessProjectApplicability projects
	)
	{
		var stackLifecycle = CurrentStackRelease(stack, system).Lifecycle;
		ProductLifecycle[] projectLifecycles =
		[
			.. new[] { projects.Elasticsearch, projects.Observability, projects.Security, projects.VectorDatabase }
				.OfType<AppliesCollection>()
				.SelectMany(history => history.Select(entry => entry.Lifecycle))
				.Distinct()
		];
		var serverlessLifecycle = projectLifecycles is [var lifecycle] ? lifecycle : ProductLifecycle.Unspecified;
		var statusDiffers = stackLifecycle != serverlessLifecycle;
		var showGa = statusDiffers && IsVisibleInlineLifecycle(stackLifecycle) && IsVisibleInlineLifecycle(serverlessLifecycle);
		if (!statusDiffers)
			return (stackLabel, WithLifecycle(serverlessLabel, serverlessLifecycle, showGa: false));
		return (WithLifecycle(stackLabel, stackLifecycle, showGa), WithLifecycle(serverlessLabel, serverlessLifecycle, showGa));
	}

	private static bool IsVisibleInlineLifecycle(ProductLifecycle lifecycle) =>
		lifecycle is not (ProductLifecycle.Unspecified or ProductLifecycle.Unavailable);

	private static string WithLifecycle(string label, ProductLifecycle lifecycle, bool showGa) =>
		!IsVisibleInlineLifecycle(lifecycle) || (lifecycle == ProductLifecycle.GenerallyAvailable && !showGa)
			? label
			: $"{label} ({InlineLifecycleName(lifecycle)})";

	private static string InlineLifecycleName(ProductLifecycle lifecycle) =>
		lifecycle == ProductLifecycle.GenerallyAvailable ? "GA" : ProductLifecycleInfo.GetShortName(lifecycle).ToLowerInvariant();

	private static ApplicabilityHeaderBadge HeaderBadge(string label, ProductLifecycle lifecycle, string scope, bool becameGa = false) =>
		lifecycle == ProductLifecycle.Unspecified || (lifecycle == ProductLifecycle.GenerallyAvailable && !becameGa)
			? new(label)
			: new(
				label,
				ProductLifecycleInfo.GetShortName(lifecycle),
				LifecycleDescriptions.GetDescriptionWithProduct(lifecycle, true, scope)
			);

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

	private static string? PlannedRelease(string name, Applicability applicability) =>
		applicability.Version is { } version ? $"{name} {VersionName(version.Min, version.ShowMinPatch)}" : null;

	private static ApplicabilitySummaryLine FormatLine(
		string name,
		ProductLifecycle status,
		string preposition,
		bool future = false,
		string? plannedRelease = null
	)
	{
		if (future && status != ProductLifecycle.Unavailable)
		{
			var planned = status switch
			{
				ProductLifecycle.Deprecated => "deprecation planned",
				ProductLifecycle.Removed => "removal planned",
				_ => "planned"
			};
			var plannedStatus = char.ToUpperInvariant(planned[0]) + planned[1..];
			return new ApplicabilitySummaryLine($"{name} ({planned}).", false)
			{
				DisplayName = name,
				Status = plannedStatus,
				PlannedText = plannedRelease is null ? null : $"{plannedStatus} for {plannedRelease}.",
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
