// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Extensions;
using Elastic.Markdown.Diagnostics;
using Elastic.Markdown.Helpers;
using Elastic.Markdown.Myst;
using Elastic.Markdown.Myst.InlineParsers.Substitution;
using Markdig.Syntax;
using SharpYaml;
using SharpYaml.Serialization;

namespace Elastic.Markdown.Myst.Directives.Settings;

public class SettingsBlock(DirectiveBlockParser parser, ParserContext context) : DirectiveBlock(parser, context)
{
	private string[]? _generatedAnchors;
	private YamlSettings? _parsedSettings;
	private int? _groupHeadingLevel;

	public override string Directive => "settings";

	public ParserContext Context { get; } = context;

	public string? IncludePath { get; private set; }

	public IFileInfo IncludeFrom { get; } = context.MarkdownSourcePath;

	public bool Found { get; private set; }

	/// <summary>
	/// When set, only settings available for this deployment type are rendered.
	/// Accepted values: <c>ech</c>, <c>ece</c>, <c>eck</c>, <c>self</c>.
	/// </summary>
	public string? ActiveDeploymentFilter { get; private set; }

	/// <summary>
	/// Heading level for each YAML group title (e.g. 3 when the directive follows an <c>##</c> heading), same rule as <see cref="Stepper.StepBlock"/>.
	/// </summary>
	public int GroupHeadingLevel => _groupHeadingLevel ??= CalculateGroupHeadingLevel();

	/// <inheritdoc />
	public override IEnumerable<string> GeneratedAnchors => _generatedAnchors ??= LoadGeneratedAnchors();

	/// <summary>Right-rail and in-page TOC entries for each settings group.</summary>
	public IEnumerable<PageTocItem> GeneratedTableOfContent
	{
		get
		{
			var settings = SettingsOrNone();
			if (settings is null)
				return [];

			var level = GroupHeadingLevel;
			return settings
				.Groups
				.Where(g => ActiveDeploymentFilter is null || DeploymentFilter.AnyVisible(g.Settings, ActiveDeploymentFilter, null))
				.Select(
					g => new PageTocItem { Heading = g.Name ?? string.Empty, Slug = SettingsViewModel.GroupHeadingSlug(g), Level = level }
				)
				.Where(t => !string.IsNullOrEmpty(t.Slug));
		}
	}

	//TODO add all options from
	//https://mystmd.org/guide/directives#directive-include
	public override void FinalizeAndValidate(ParserContext context)
	{
		ExtractInclusionPath(context);
		ValidateDeploymentFilter();
	}

	/// <summary>
	/// Records docset substitution keys referenced in raw settings YAML (e.g. <c>page_description</c>) so
	/// strict builds do not report them as unused when they never appear in processed markdown.
	/// </summary>
	public static void CollectSubstitutionUsageFromYaml(string yamlContent, BuildContext build)
	{
		if (string.IsNullOrEmpty(yamlContent) || build.Configuration.Substitutions.Count == 0)
			return;

		var span = yamlContent.AsSpan();
		if (span.IndexOf("}}") < 0)
			return;

		var subs = build.Configuration.Substitutions;
		foreach (var match in InterpolationRegex.MatchSubstitutions().EnumerateMatches(span))
		{
			if (match.Length < 4)
				continue;

			var token = span.Slice(match.Index, match.Length).ToString().Trim('{', '}', ' ');
			if (token.Length == 0)
				continue;

			var (cleanKey, _) = SubstitutionMutationHelper.ParseKeyWithMutations(token);
			if (subs.TryGetValue(cleanKey, out _))
				build.Collector.CollectUsedSubstitutionKey(cleanKey);
		}
	}

	/// <summary>
	/// Applies substitutions to raw display-name fields that are not rendered through the markdown pipeline.
	/// </summary>
	public static YamlSettings PrepareSettingsForRendering(YamlSettings settings, ParserContext context)
	{
		settings.Collection = settings.Collection?.ReplaceSubstitutions(context);

		foreach (var group in settings.Groups)
		{
			group.Name = group.Name?.ReplaceSubstitutions(context);

			foreach (var setting in group.Settings)
				PrepareSettingForRendering(setting, context);
		}

		return settings;
	}

	private static void PrepareSettingForRendering(Setting setting, ParserContext context)
	{
		setting.Name = setting.Name?.ReplaceSubstitutions(context);

		foreach (var child in setting.Settings)
			PrepareSettingForRendering(child, context);
	}

	private void ValidateDeploymentFilter()
	{
		var raw = Prop("deployment");
		if (raw is null)
			return;

		var trimmed = raw.Trim().ToLowerInvariant();
		if (!DeploymentFilter.ValidValues.Contains(trimmed))
		{
			this.EmitWarning($"Unknown deployment filter '{raw}'. Valid values are: {string.Join(", ", DeploymentFilter.ValidValues)}.");
			return;
		}

		ActiveDeploymentFilter = trimmed;
	}

	private void ExtractInclusionPath(ParserContext context)
	{
		var includePath = Arguments;
		if (string.IsNullOrWhiteSpace(includePath))
		{
			this.EmitError("include requires an argument.");
			return;
		}

		var includeFrom = context.MarkdownSourcePath.Directory!.FullName;
		if (includePath.StartsWith('/'))
			includeFrom = Build.DocumentationSourceDirectory.FullName;

		var trimmedPath = includePath.TrimStart('/');
		if (Path.IsPathRooted(trimmedPath))
		{
			this.EmitError("Settings path must not be an absolute path.");
			return;
		}

		IncludePath = Path.GetFullPath(Path.Join(includeFrom, trimmedPath));
		var file = Build.ReadFileSystem.FileInfo.New(IncludePath);
		if (!file.IsSubPathOf(Build.DocumentationSourceDirectory))
		{
			this.EmitError("Settings path must resolve within the documentation source directory.");
			return;
		}

		if (SymlinkValidator.ValidateFileAccess(file, Build.DocumentationSourceDirectory) is { } accessError)
		{
			this.EmitError(accessError);
			return;
		}

		if (Build.ReadFileSystem.File.Exists(IncludePath))
			Found = true;
		else
			this.EmitError($"`{IncludePath}` does not exist.");
	}

	private int CalculateGroupHeadingLevel()
	{
		var current = (ContainerBlock)this;
		while (current.Parent is not null)
			current = current.Parent;

		var allBlocks = current.Descendants().ToList();
		var thisIndex = allBlocks.IndexOf(this);
		if (thisIndex == -1)
			return 2;

		for (var i = thisIndex - 1; i >= 0; i--)
		{
			if (allBlocks[i] is HeadingBlock heading)
				return System.Math.Min(heading.Level + 1, 6);
		}

		return 2;
	}

	// These keys appear in settings files in the content repositories but are not modelled, so they are
	// tolerated as hints for now. TODO: make them errors once the repositories drop them, see
	// https://github.com/elastic/docs-eng-team/issues/1076 (`platforms`: .../issues/1075).
	private static YamlUnknownKeyPolicy UnsupportedSettingKeys() =>
		YamlUnknownKeyPolicies.ToleratedAsHint("settings files", "platforms", "warning", "tip", "important");

	// Without a readable settings file every caller renders no settings, so a missing and an unreadable file behave alike.
	private YamlSettings? SettingsOrNone() => LoadSettings() switch
	{
		Loaded<YamlSettings> loaded => loaded.Value,
		Missing => null,
		Unreadable<YamlSettings> => null,
		_ => throw new InvalidOperationException("ReadResult has no value")
	};

	/// <summary>
	/// <see cref="Missing"/> when there is no settings file to read (the include was not found). <see cref="Unreadable{T}"/> when the YAML is invalid:
	/// nothing is written to the collector here, so its findings are empty and every caller renders no settings. The anchors and the table of contents
	/// read the file on the minimal parse, which suppresses diagnostics; the HTML and LLM renderers report the invalid YAML on the full parse.
	/// </summary>
	private ReadResult<YamlSettings> LoadSettings()
	{
		if (_parsedSettings is not null)
			return new Loaded<YamlSettings>(_parsedSettings, []);
		if (!Found || IncludePath is null)
			return new Missing();

		try
		{
			var file = Build.ReadFileSystem.FileInfo.New(IncludePath);
			var yaml = file.FileSystem.File.ReadAllText(file.FullName);
			CollectSubstitutionUsageFromYaml(yaml, Build);
			_parsedSettings = PrepareSettingsForRendering(
				YamlSerialization.Deserialize<YamlSettings>(
					yaml,
					Build.Catalog.Products,
					new YamlUnmappedMemberReporting(Build.Collector, file.FullName, policy: UnsupportedSettingKeys())
				),
				Context
			);
			return new Loaded<YamlSettings>(_parsedSettings, []);
		}
		catch (YamlException)
		{
			return new Unreadable<YamlSettings>([]);
		}
	}

	private string[] LoadGeneratedAnchors()
	{
		var settings = SettingsOrNone();
		if (settings is null)
			return [];

		return CollectSettingIds(settings, ActiveDeploymentFilter).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
	}

	private static IEnumerable<string> CollectSettingIds(YamlSettings yaml, string? deploymentFilter)
	{
		if (!string.IsNullOrWhiteSpace(yaml.Id))
			yield return yaml.Id;

		foreach (var group in yaml.Groups)
		{
			var groupVisible = deploymentFilter is null || DeploymentFilter.AnyVisible(group.Settings, deploymentFilter, null);
			if (!groupVisible)
				continue;

			var groupSlug = SettingsViewModel.GroupHeadingSlug(group);
			if (!string.IsNullOrEmpty(groupSlug))
				yield return groupSlug;
			foreach (var id in CollectSettingIds(group.Settings, parentName: null, deploymentFilter))
				yield return id;
		}
	}

	private static IEnumerable<string> CollectSettingIds(Setting[] settings, string? parentName, string? deploymentFilter)
	{
		foreach (var setting in settings)
		{
			if (deploymentFilter is not null && !setting.IsVisibleForDeployment(deploymentFilter, null))
				continue;

			var displayName = SettingsViewModel.ComposeSettingName(parentName, setting.Name);
			var fragmentId = SettingsViewModel.SettingFragmentId(setting, displayName);
			if (!string.IsNullOrWhiteSpace(fragmentId))
				yield return fragmentId;
			foreach (var id in CollectSettingIds(setting.Settings, displayName, deploymentFilter))
				yield return id;
		}
	}
}
