// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics;
using Elastic.Documentation.Versions;
using Generator.Equals;
using Nullean.Entities;
using SharpYaml.Serialization;

namespace Elastic.Documentation.Catalog;

/// <summary>Every versioning system from <c>versions.yml</c>, keyed by id. Part of the <see cref="GlobalCatalog"/> aggregate.</summary>
/// <remarks>
/// Constructed through <c>GlobalCatalog</c>.
/// </remarks>
[Equatable]
public sealed partial record VersioningSystemCatalog : IHaveConstraints<VersioningSystemCatalog>
{
	public static ConstraintSet<VersioningSystemCatalog> Constraints => VersioningSystemConstraints.All;

	[UnorderedEquality]
	public required IReadOnlyDictionary<VersioningSystemId, VersioningSystem> VersioningSystems { get; init; }
	public VersioningSystem GetVersioningSystem(VersioningSystemId versioningSystem)
	{
		if (!VersioningSystems.TryGetValue(versioningSystem, out var version))
			throw new ArgumentException($"Unknown versioning system: {versioningSystem}");
		return version;
	}
}

/// <summary>
/// The id of a versioning system: a key of <c>versions.yml</c>, such as <c>stack</c> or <c>edot-dotnet</c>.
/// Any key is valid. A new product registers its system in <c>versions.yml</c> and needs no code.
/// The static members name the systems that code refers to, for example for <c>applies_to</c> badges.
/// </summary>
/// <remarks>Ids compare ignoring case, and always hold their lower case form.</remarks>
[DebuggerDisplay("{Value}")]
public readonly record struct VersioningSystemId
{
	public static readonly VersioningSystemId Stack = new("stack");
	public static readonly VersioningSystemId All = new("all");
	public static readonly VersioningSystemId Ece = new("ece");
	public static readonly VersioningSystemId Ech = new("ech");
	public static readonly VersioningSystemId Eck = new("eck");
	public static readonly VersioningSystemId Ess = new("ess");
	public static readonly VersioningSystemId Ecs = new("ecs");
	public static readonly VersioningSystemId Self = new("self");
	public static readonly VersioningSystemId Ecctl = new("ecctl");
	public static readonly VersioningSystemId Curator = new("curator");
	public static readonly VersioningSystemId Serverless = new("serverless");
	public static readonly VersioningSystemId Cloud = new("cloud");
	public static readonly VersioningSystemId ElasticsearchProject = new("elasticsearch");
	public static readonly VersioningSystemId ObservabilityProject = new("observability");
	public static readonly VersioningSystemId SecurityProject = new("security");
	public static readonly VersioningSystemId ApmAgentAndroid = new("apm-agent-android");
	public static readonly VersioningSystemId ApmAgentIos = new("apm-agent-ios");
	public static readonly VersioningSystemId ApmAgentDotnet = new("apm-agent-dotnet");
	public static readonly VersioningSystemId ApmAgentGo = new("apm-agent-go");
	public static readonly VersioningSystemId ApmAgentJava = new("apm-agent-java");
	public static readonly VersioningSystemId ApmAgentNode = new("apm-agent-node");
	public static readonly VersioningSystemId ApmAgentPhp = new("apm-agent-php");
	public static readonly VersioningSystemId ApmAgentPython = new("apm-agent-python");
	public static readonly VersioningSystemId ApmAgentRuby = new("apm-agent-ruby");
	public static readonly VersioningSystemId ApmAgentRumJs = new("apm-agent-rum-js");
	public static readonly VersioningSystemId ApmAttacher = new("apm-attacher");
	public static readonly VersioningSystemId ApmLambda = new("apm-lambda");
	public static readonly VersioningSystemId EcsLoggingDotnet = new("ecs-logging-dotnet");
	public static readonly VersioningSystemId EcsLoggingGoLogrus = new("ecs-logging-go-logrus");
	public static readonly VersioningSystemId EcsLoggingGoZap = new("ecs-logging-go-zap");
	public static readonly VersioningSystemId EcsLoggingGoZerolog = new("ecs-logging-go-zerolog");
	public static readonly VersioningSystemId EcsLoggingJava = new("ecs-logging-java");
	public static readonly VersioningSystemId EcsLoggingNodeJs = new("ecs-logging-nodejs");
	public static readonly VersioningSystemId EcsLoggingPhp = new("ecs-logging-php");
	public static readonly VersioningSystemId EcsLoggingPython = new("ecs-logging-python");
	public static readonly VersioningSystemId EcsLoggingRuby = new("ecs-logging-ruby");
	public static readonly VersioningSystemId Esf = new("esf");
	public static readonly VersioningSystemId EdotIos = new("edot-ios");
	public static readonly VersioningSystemId EdotAndroid = new("edot-android");
	public static readonly VersioningSystemId EdotDotnet = new("edot-dotnet");
	public static readonly VersioningSystemId EdotJava = new("edot-java");
	public static readonly VersioningSystemId EdotNode = new("edot-node");
	public static readonly VersioningSystemId EdotBrowser = new("edot-browser");
	public static readonly VersioningSystemId EdotReactNative = new("edot-react-native");
	public static readonly VersioningSystemId EdotPhp = new("edot-php");
	public static readonly VersioningSystemId EdotPython = new("edot-python");
	public static readonly VersioningSystemId EdotCfAws = new("edot-cf-aws");
	public static readonly VersioningSystemId EdotCfAzure = new("edot-cf-azure");
	public static readonly VersioningSystemId EdotCfGcp = new("edot-cf-gcp");
	public static readonly VersioningSystemId TerraformGoogleEdotCf = new("terraform-google-edot-cf");
	public static readonly VersioningSystemId EdotCollector = new("edot-collector");
	public static readonly VersioningSystemId SearchUI = new("search-ui");
	public static readonly VersioningSystemId CloudTerraform = new("cloud-terraform");
	public static readonly VersioningSystemId ElasticsearchClientGo = new("elasticsearch-client-go");
	public static readonly VersioningSystemId ElasticsearchClientJava = new("elasticsearch-client-java");
	public static readonly VersioningSystemId ElasticsearchClientJavascript = new("elasticsearch-client-javascript");
	public static readonly VersioningSystemId ElasticsearchClientDotnet = new("elasticsearch-client-dotnet");
	public static readonly VersioningSystemId ElasticsearchClientPhp = new("elasticsearch-client-php");
	public static readonly VersioningSystemId ElasticsearchClientPython = new("elasticsearch-client-python");
	public static readonly VersioningSystemId ElasticsearchClientRuby = new("elasticsearch-client-ruby");
	public static readonly VersioningSystemId ElasticsearchClientRust = new("elasticsearch-client-rust");

	/// <summary>The id of a product that has no versioning system.</summary>
	public static readonly VersioningSystemId None = new("none");

	/// <summary>The ids that have a static member, for tests and tools that need every one of them.</summary>
	public static IReadOnlyList<VersioningSystemId> GetWellKnown() =>
		[
			Stack,
			All,
			Ece,
			Ech,
			Eck,
			Ess,
			Ecs,
			Self,
			Ecctl,
			Curator,
			Serverless,
			Cloud,
			ElasticsearchProject,
			ObservabilityProject,
			SecurityProject,
			ApmAgentAndroid,
			ApmAgentIos,
			ApmAgentDotnet,
			ApmAgentGo,
			ApmAgentJava,
			ApmAgentNode,
			ApmAgentPhp,
			ApmAgentPython,
			ApmAgentRuby,
			ApmAgentRumJs,
			ApmAttacher,
			ApmLambda,
			EcsLoggingDotnet,
			EcsLoggingGoLogrus,
			EcsLoggingGoZap,
			EcsLoggingGoZerolog,
			EcsLoggingJava,
			EcsLoggingNodeJs,
			EcsLoggingPhp,
			EcsLoggingPython,
			EcsLoggingRuby,
			Esf,
			EdotIos,
			EdotAndroid,
			EdotDotnet,
			EdotJava,
			EdotNode,
			EdotBrowser,
			EdotReactNative,
			EdotPhp,
			EdotPython,
			EdotCfAws,
			EdotCfAzure,
			EdotCfGcp,
			TerraformGoogleEdotCf,
			EdotCollector,
			SearchUI,
			CloudTerraform,
			ElasticsearchClientGo,
			ElasticsearchClientJava,
			ElasticsearchClientJavascript,
			ElasticsearchClientDotnet,
			ElasticsearchClientPhp,
			ElasticsearchClientPython,
			ElasticsearchClientRuby,
			ElasticsearchClientRust,
			None
		];

	/// <summary>The lower case key of the system in <c>versions.yml</c>.</summary>
	public string Value { get; }

	/// <summary>Creates an id from a key of <c>versions.yml</c>. The key must not be empty.</summary>
	public VersioningSystemId(string value)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(value);
		Value = value.Trim().ToLowerInvariant();
	}

	/// <summary>Reads an id from a key of <c>versions.yml</c> or from <c>versioning:</c> in <c>products.yml</c>.</summary>
	/// <returns><see langword="false"/> when <paramref name="value"/> is empty.</returns>
	public static bool TryParse(string? value, out VersioningSystemId id)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			id = default;
			return false;
		}

		id = new VersioningSystemId(value);
		return true;
	}

	/// <inheritdoc />
	public override string ToString() => Value ?? string.Empty;
}

/// <summary>A version line with a <c>base</c> (first version the docs cover) and a <c>current</c> (latest release).</summary>
/// <remarks>
/// Constructed through <c>VersioningSystemCatalog</c>.
/// </remarks>
public sealed record VersioningSystem
{
	/// <summary>
	/// The sentinel major version value used for "versionless" products (serverless, cloud, etc.)
	/// Products with this version should not display a version dropdown.
	/// </summary>
	public const int VersionlessSentinel = 99999;

	/// <summary>
	/// A versionless sentinel for products that have no versioning system at all
	/// (e.g. release-notes-only products without public documentation).
	/// </summary>
	[YamlIgnore]
	public static VersioningSystem None { get; } = new()
	{
		Id = VersioningSystemId.None,
		Base = new SemVersion(VersionlessSentinel, 0, 0),
		Current = new SemVersion(VersionlessSentinel, 0, 0)
	};

	public required VersioningSystemId Id { get; init; }

	public required SemVersion Base { get; init; }

	public required SemVersion Current { get; init; }

	public bool IsVersioned() => Base.Major != AllVersions.Instance.Major;
	/// <summary>
	/// Returns true if this versioning system represents a "versionless" product
	/// (e.g., serverless, cloud services) that should not display a version dropdown.
	/// </summary>
	public bool IsVersionless => Current.Major >= VersionlessSentinel;
}
