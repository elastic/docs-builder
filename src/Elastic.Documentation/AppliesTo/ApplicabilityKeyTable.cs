// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.AppliesTo;

/// <summary>One key of an applied <see cref="ApplicableTo"/>: the collection it holds and how each consumer names the key.</summary>
/// <param name="Group">The group the key belongs to, one of <see cref="ApplicabilityKeys.Stack"/>, <see cref="ApplicabilityKeys.Deployment"/>, <see cref="ApplicabilityKeys.Serverless"/>, <see cref="ApplicabilityKeys.Cloud"/>, <see cref="ApplicabilityKeys.Product"/> or <see cref="ApplicabilityKeys.Products"/>.</param>
/// <param name="Key">The key as the YAML reader names it in its findings (underscore form, e.g. <c>apm_agent_java</c>).</param>
/// <param name="WireName">The <c>sub_type</c> of the Elasticsearch document (hyphenated, e.g. <c>apm-agent-java</c>).</param>
/// <param name="Items">The applicability the block holds for the key.</param>
/// <param name="Versionless">Whether the key takes no version.</param>
public sealed record ApplicabilityEntry(string Group, string Key, string WireName, AppliesCollection Items, bool Versionless)
{
	/// <summary>The <c>type</c> of the Elasticsearch document: the products group is <c>product</c> there.</summary>
	public string WireType => ApplicabilityKeys.WireType(Group);

	/// <summary>
	/// The name of the page's <c>&lt;meta&gt;</c> tag for the key: <c>docs:applies-to:stack</c>, <c>docs:applies-to:deployment.ece</c>.
	/// The wire name follows the type unless it repeats it.
	/// </summary>
	public string MetaName => WireName == WireType ? $"docs:applies-to:{WireType}" : $"docs:applies-to:{WireType}.{WireName}";

	/// <summary>The value of the page's <c>&lt;meta&gt;</c> tag for the key in the syntax authors write: <c>ga 9.1+</c>, or <c>deprecated 9.2+, ga 9.0-9.1</c>.</summary>
	public string MetaContent => string.Join(", ", Items.Select(i => i.ToString() is "all" ? "ga" : i.ToString()));
}

/// <summary>The declaration of one key of <see cref="ApplicableTo"/>. The one table of these is <see cref="ApplicabilityKeys.All"/>.</summary>
/// <param name="Group">The group the key belongs to (see <see cref="ApplicabilityEntry.Group"/>).</param>
/// <param name="Key">The key as the YAML reader names it in its findings.</param>
/// <param name="WireName">The <c>sub_type</c> of the Elasticsearch document.</param>
/// <param name="Versionless">Whether the key takes no version.</param>
/// <param name="Get">The collection a block holds for the key, null when it holds none.</param>
/// <param name="Set">The block with the collection set for the key.</param>
/// <param name="ReadAlias">A second <c>sub_type</c> the JSON reader accepts for the key, taking precedence over <see cref="WireName"/>.</param>
public sealed record ApplicabilityKey(
	string Group,
	string Key,
	string WireName,
	bool Versionless,
	Func<ApplicableTo, AppliesCollection?> Get,
	Func<ApplicableTo, AppliesCollection?, ApplicableTo> Set,
	string? ReadAlias = null
);

/// <summary>A group of keys of <see cref="ApplicableTo"/>: a member of the block that holds one collection or a nested record of them.</summary>
/// <param name="Id">The group, and the label <c>ToString</c> gives it.</param>
/// <param name="Get">What the block holds for the group (an <see cref="AppliesCollection"/> or a nested record), null when it holds none.</param>
/// <param name="ShorthandKey">For a group a scalar shorthand (<c>deployment: ga</c>) expands over every key, the key the reader checks the expansion under.</param>
public sealed record ApplicabilityGroup(string Id, Func<ApplicableTo, object?> Get, string? ShorthandKey = null);

public static partial class ApplicabilityKeys
{
	/// <summary>The group of the per-product keys (<c>apm_agent_java</c>, ...); its wire <c>type</c> is <see cref="Product"/>.</summary>
	public const string Products = "products";

	/// <summary>The groups of an <see cref="ApplicableTo"/> in the order every output writes them.</summary>
	public static IReadOnlyList<ApplicabilityGroup> Groups { get; } =
	[
		new(Stack, a => a.Stack),
		new(Deployment, a => a.Deployment, Ess),
		new(Serverless, a => a.Serverless, Serverless),
		new(Cloud, a => a.Cloud),
		new(Product, a => a.Product),
		new(Products, a => a.ProductApplicability)
	];

	/// <summary>
	/// Every key of an <see cref="ApplicableTo"/> in the order every output writes them. The one place the keys are listed: add a key here (and to its record)
	/// and the Elasticsearch document, the JSON writer and reader, <c>ToString</c> and the model rules all have it. A test holds the table to the record's members.
	/// </summary>
	public static IReadOnlyList<ApplicabilityKey> All { get; } =
	[
		Own(Stack, false, a => a.Stack, (a, c) => a with { Stack = c }),
		Deploy(Self, false, d => d.Self, (d, c) => d with { Self = c }),
		Deploy(Ece, false, d => d.Ece, (d, c) => d with { Ece = c }),
		Deploy(Eck, false, d => d.Eck, (d, c) => d with { Eck = c }),
		Deploy(Ess, true, d => d.Ess, (d, c) => d with { Ess = c }, Ech),
		Project(Elasticsearch, d => d.Elasticsearch, (d, c) => d with { Elasticsearch = c }),
		Project(Observability, d => d.Observability, (d, c) => d with { Observability = c }),
		Project(Security, d => d.Security, (d, c) => d with { Security = c }),
		Project(VectorDb, d => d.VectorDatabase, (d, c) => d with { VectorDatabase = c }),
		Own(Cloud, true, a => a.Cloud, (a, c) => a with { Cloud = c }),
		Own(Product, false, a => a.Product, (a, c) => a with { Product = c }),
		Prod("ecctl", p => p.Ecctl, (p, c) => p with { Ecctl = c }),
		Prod("curator", p => p.Curator, (p, c) => p with { Curator = c }),
		Prod("apm_agent_android", p => p.ApmAgentAndroid, (p, c) => p with { ApmAgentAndroid = c }),
		Prod("apm_agent_dotnet", p => p.ApmAgentDotnet, (p, c) => p with { ApmAgentDotnet = c }),
		Prod("apm_agent_go", p => p.ApmAgentGo, (p, c) => p with { ApmAgentGo = c }),
		Prod("apm_agent_ios", p => p.ApmAgentIos, (p, c) => p with { ApmAgentIos = c }),
		Prod("apm_agent_java", p => p.ApmAgentJava, (p, c) => p with { ApmAgentJava = c }),
		Prod("apm_agent_node", p => p.ApmAgentNode, (p, c) => p with { ApmAgentNode = c }),
		Prod("apm_agent_php", p => p.ApmAgentPhp, (p, c) => p with { ApmAgentPhp = c }),
		Prod("apm_agent_python", p => p.ApmAgentPython, (p, c) => p with { ApmAgentPython = c }),
		Prod("apm_agent_ruby", p => p.ApmAgentRuby, (p, c) => p with { ApmAgentRuby = c }),
		Prod("apm_agent_rum_js", p => p.ApmAgentRumJs, (p, c) => p with { ApmAgentRumJs = c }),
		Prod("edot_ios", p => p.EdotIos, (p, c) => p with { EdotIos = c }),
		Prod("edot_android", p => p.EdotAndroid, (p, c) => p with { EdotAndroid = c }),
		Prod("edot_dotnet", p => p.EdotDotnet, (p, c) => p with { EdotDotnet = c }),
		Prod("edot_java", p => p.EdotJava, (p, c) => p with { EdotJava = c }),
		Prod("edot_node", p => p.EdotNode, (p, c) => p with { EdotNode = c }),
		Prod("edot_browser", p => p.EdotBrowser, (p, c) => p with { EdotBrowser = c }),
		Prod("edot_react_native", p => p.EdotReactNative, (p, c) => p with { EdotReactNative = c }),
		Prod("edot_php", p => p.EdotPhp, (p, c) => p with { EdotPhp = c }),
		Prod("edot_python", p => p.EdotPython, (p, c) => p with { EdotPython = c }),
		Prod("edot_cf_aws", p => p.EdotCfAws, (p, c) => p with { EdotCfAws = c }),
		Prod("edot_cf_azure", p => p.EdotCfAzure, (p, c) => p with { EdotCfAzure = c }),
		Prod("edot_cf_gcp", p => p.EdotCfGcp, (p, c) => p with { EdotCfGcp = c }),
		Prod("edot_collector", p => p.EdotCollector, (p, c) => p with { EdotCollector = c })
	];

	/// <summary>The keys the reader does not accept a version for, under the names it uses in its findings (the shorthands <c>ech</c> and <c>serverless</c> included).</summary>
	public static IReadOnlySet<string> VersionlessReaderKeys { get; } = new HashSet<string>(
		All.Where(k => k.Versionless).Select(k => k.Key).Concat([Ech, Serverless]),
		StringComparer.Ordinal
	);

	/// <summary>The <c>type</c> of the Elasticsearch document for a group.</summary>
	public static string WireType(string group) => group == Products ? Product : group;

	private static ApplicabilityKey Own(
		string key,
		bool versionless,
		Func<ApplicableTo, AppliesCollection?> get,
		Func<ApplicableTo, AppliesCollection?, ApplicableTo> set
	) => new(key, key, key, versionless, get, set);

	private static ApplicabilityKey Deploy(
		string key,
		bool versionless,
		Func<DeploymentApplicability, AppliesCollection?> get,
		Func<DeploymentApplicability, AppliesCollection?, DeploymentApplicability> set,
		string? readAlias = null
	) =>
		new(
			Deployment,
			key,
			key,
			versionless,
			a => a.Deployment is { } d ? get(d) : null,
			(a, c) => a with { Deployment = set(a.Deployment ?? new DeploymentApplicability(), c) },
			readAlias
		);

	private static ApplicabilityKey Project(
		string key,
		Func<ServerlessProjectApplicability, AppliesCollection?> get,
		Func<ServerlessProjectApplicability, AppliesCollection?, ServerlessProjectApplicability> set
	) =>
		new(
			Serverless,
			key,
			key,
			true,
			a => a.Serverless is { } s ? get(s) : null,
			(a, c) => a with { Serverless = set(a.Serverless ?? new ServerlessProjectApplicability(), c) }
		);

	private static ApplicabilityKey Prod(
		string key,
		Func<ProductApplicability, AppliesCollection?> get,
		Func<ProductApplicability, AppliesCollection?, ProductApplicability> set
	) =>
		new(
			Products,
			key,
			key.Replace('_', '-'),
			false,
			a => a.ProductApplicability is { } p ? get(p) : null,
			(a, c) => a with { ProductApplicability = set(a.ProductApplicability ?? new ProductApplicability(), c) }
		);
}
