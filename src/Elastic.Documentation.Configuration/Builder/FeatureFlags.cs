// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Configuration.Builder;

public class FeatureFlags(Dictionary<string, bool> initFeatureFlags)
{
	private readonly Dictionary<string, bool> _featureFlags = [with(initFeatureFlags)];

	public void Set(string key, bool value)
	{
		var normalizedKey = key.ToLowerInvariant().Replace('_', '-');
		_featureFlags[normalizedKey] = value;
	}

	public bool PrimaryNavEnabled { get => IsEnabled("primary-nav"); set => _featureFlags["primary-nav"] = value; }

	public bool DisableGitHubEditLink
	{
		get => IsEnabled("disable-github-edit-link");
		set => _featureFlags["disable-github-edit-link"] = value;
	}

	public bool StagingElasticNavEnabled { get => IsEnabled("staging-elastic-nav"); set => _featureFlags["staging-elastic-nav"] = value; }

	public bool WebsiteSearchEnabled { get => IsEnabled("website-search"); set => _featureFlags["website-search"] = value; }

	public string? WebsiteSearchScriptUrl { get; set; }

	public string? WafIntegrationUrl { get; set; }

	public bool AirGappedEnabled { get => IsEnabled("air-gapped"); set => _featureFlags["air-gapped"] = value; }

	public bool DiagnosticsPanelEnabled { get => IsEnabled("diagnostics-panel"); set => _featureFlags["diagnostics-panel"] = value; }

	public bool AssemblerApiExplorerEnabled
	{
		get => IsEnabled("assembler-api-explorer");
		set => _featureFlags["assembler-api-explorer"] = value;
	}

	public bool GuideNavEnabled { get => IsEnabled("guide-nav"); set => _featureFlags["guide-nav"] = value; }

	public bool NavigationPreviewEnabled { get => IsEnabled("navigation-preview"); set => _featureFlags["navigation-preview"] = value; }

	public bool PageFeedbackEnabled { get => IsEnabled("page-feedback"); set => _featureFlags["page-feedback"] = value; }

	// Applicability is read before docset and assembler flags are applied.
	internal static bool NeutralAppliesToEnabled => GetEnvironmentOverride("neutral-applies-to") ?? false;
	public static bool AppliesToV2Enabled => GetEnvironmentOverride("applies-to-v2") ?? false;

	/// <summary>Keys of the typed flags, in kebab-case. Keep in step with the properties above: a test enforces it.</summary>
	public static IReadOnlyList<string> KnownKeys { get; } =
	[
		"air-gapped",
		"assembler-api-explorer",
		"diagnostics-panel",
		"disable-github-edit-link",
		"guide-nav",
		"navigation-preview",
		"page-feedback",
		"primary-nav",
		"staging-elastic-nav",
		"website-search"
	];

	/// <summary>The enabled typed flags, sorted, with environment overrides applied.</summary>
	public IReadOnlyList<string> EnabledKeys() => [.. KnownKeys.Where(IsEnabled)];

	private bool IsEnabled(string key) => GetEnvironmentOverride(key) ?? (_featureFlags.TryGetValue(key, out var value) && value);

	private static bool? GetEnvironmentOverride(string key)
	{
		var envKey = $"FEATURE_{key.ToUpperInvariant().Replace('-', '_')}";
		if (Environment.GetEnvironmentVariable(envKey) is { } envValue)
		{
			if (bool.TryParse(envValue, out var envBool))
				return envBool;
			// if the env var is set but not a bool, we treat it as enabled
			return true;
		}

		return null;
	}
}
