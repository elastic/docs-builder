// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Versions;

namespace Elastic.Documentation.Site.ApplicabilityBadges;

public enum ApplicabilitySummaryGroup
{
	Versions,
	Deployments,
	Orchestration,
	Products
}

public sealed record ApplicabilitySummaryLine(string Text, bool Available = true)
{
	public ApplicabilitySummaryGroup Group { get; init; }
	public string? UnavailableSubject { get; init; }
	public string? Help { get; init; }
}

/// <summary>Shared availability wording for the HTML summary, popovers, and Markdown.</summary>
public sealed record ApplicabilitySummary(string Label, bool ServerlessUnavailable, IReadOnlyList<ApplicabilitySummaryLine> Details)
{
	public string? StackLabel { get; init; }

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
		var serverlessGroup = scope.Deployments is null ? ApplicabilitySummaryGroup.Versions : ApplicabilitySummaryGroup.Deployments;
		if (scope.Projects is { } projects)
		{
			labels.Add("Serverless");
			if (projects.AllProjects is { } all)
			{
				excludesServerless = all.All(IsUnavailable);
				foreach (var status in all)
					details.Add(FormatLine("Elastic Cloud Serverless", status.Lifecycle, "in") with { Group = serverlessGroup });
			}
			else
			{
				(string Name, AppliesCollection? Scope)[] projectTypes =
				[
					("Elasticsearch", projects.Elasticsearch),
					("Observability", projects.Observability),
					("Security", projects.Security),
					("Elasticsearch Vector Database", projects.VectorDatabase)
				];
				foreach (var group in projectTypes.Where(p => p.Scope is not null).GroupBy(p => p.Scope!))
					foreach (var status in group.Key)
						details.Add(FormatLine(
							$"Elastic Cloud Serverless for {JoinNames(group.Select(p => p.Name))} projects",
							status.Lifecycle,
							"in"
						) with
						{ Group = serverlessGroup });
			}
		}

		(string Name, AppliesCollection? Scope, ApplicabilityMappings.ApplicabilityDefinition Mapping)[] deployments =
		[
			("Elastic Cloud Hosted", scope.Deployments?.Ess, ApplicabilityMappings.Ech),
			("Elastic Cloud Enterprise", scope.Deployments?.Ece, ApplicabilityMappings.Ece),
			("Elastic Cloud on Kubernetes", scope.Deployments?.Eck, ApplicabilityMappings.Eck),
			("self-managed Elastic deployments", scope.Deployments?.Self, ApplicabilityMappings.Self)
		];

		string? stackLabel = null;
		if (scope.Numbered is { } stack)
		{
			var versioning = versions.GetVersioningSystem(VersioningSystemId.Stack);
			var releases = stack.Select(a => ShortVersion(a, versioning, isPage)).Distinct();
			stackLabel = $"Elastic {string.Join(", ", releases)}".TrimEnd();
			labels.Add(stackLabel);
			foreach (var applicability in stack)
			{
				var future = IsFuture(applicability, versioning);
				var name = future ? "Elastic" : LongVersion("Elastic", applicability, isPage);
				if (!scope.ExactDeployments || scope.Deployments is null)
				{
					details.Add(FormatLine(name, applicability.Lifecycle, "in", future));
					continue;
				}

				foreach (var group in deployments
					.Where(d => d.Scope is not null)
					.SelectMany(d => d.Scope!.Select(a => (d.Name, a.Lifecycle)))
					.GroupBy(d => d.Lifecycle))
				{
					var status = group.Key == ProductLifecycle.Unspecified ? applicability.Lifecycle : group.Key;
					var environments = JoinNames(group.Select(d => d.Name));
					details.Add(FormatLine($"{name} on {environments}", status, "in", future) with
					{
						Group = ApplicabilitySummaryGroup.Deployments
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
						Group = ApplicabilitySummaryGroup.Deployments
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
					Group = ApplicabilitySummaryGroup.Orchestration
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
				foreach (var availability in item.RenderData.PopoverData?.AvailabilityItems ?? [])
					details.Add(new ApplicabilitySummaryLine($"{product} ({availability.Text.ToLowerInvariant()}).")
					{
						Group = ApplicabilitySummaryGroup.Products,
						Help = availability.LifecycleDescription
					});
			}
		}

		return details.Count == 0
			? null
			: new ApplicabilitySummary(string.Join(" · ", labels), excludesServerless, details) { StackLabel = stackLabel };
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
			return new ApplicabilitySummaryLine($"{name} ({planned}).", false);
		}
		var wording = status switch
		{
			ProductLifecycle.Unavailable => $"Unavailable {preposition} {name}.",
			ProductLifecycle.Unspecified => $"{name}.",
			_ => $"{name} ({ProductLifecycleInfo.GetDisplayText(status).ToLowerInvariant()})."
		};
		return new ApplicabilitySummaryLine(
			wording,
			status is not (ProductLifecycle.Unavailable or ProductLifecycle.Removed or ProductLifecycle.Planned or ProductLifecycle.Discontinued)
		)
		{
			UnavailableSubject = status == ProductLifecycle.Unavailable ? name : null,
			Help = LifecycleDescriptions.GetDescriptionWithProduct(status, !future, name)
		};
	}

	private static bool IsUnavailable(Applicability applicability) => applicability.Lifecycle == ProductLifecycle.Unavailable;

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
