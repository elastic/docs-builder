// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics.CodeAnalysis;
using Elastic.Documentation.Mcp.Remote.Gateways;
using Elastic.Documentation.Mcp.Remote.Tools;
using Elastic.Documentation.Search;
using Microsoft.Extensions.DependencyInjection;

namespace Elastic.Documentation.Mcp.Remote;

/// <summary>
/// A feature module with DI services and instruction template fragments.
/// WhenToUse bullets should be generic and context-free; the branding introduction frames their meaning.
/// </summary>
/// <param name="Name">Module identifier.</param>
/// <param name="Capability">Capability verb for the preamble (e.g. "search", "retrieve"). Null if the module does not add a capability.</param>
/// <param name="WhenToUse">Bullet points for the "Use the server when the user:" section. Use {docs} for the profile's DocsDescription.</param>
/// <param name="ToolGuidance">Lines for the tool guidance section. Use {tool:name} or {tool:name_{resource}} for tool names (e.g. {tool:search_{resource}}).</param>
/// <param name="ToolType">The tool class type (e.g. typeof(SearchTools)). Null if the module has no tools.</param>
/// <param name="RegisterServices">DI registrations the module's tools depend on.</param>
public sealed record McpFeatureModule(
	string Name,
	string? Capability,
	string[] WhenToUse,
	string[] ToolGuidance,
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods
		| DynamicallyAccessedMemberTypes.PublicConstructors)][property: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods
		| DynamicallyAccessedMemberTypes.PublicConstructors)] Type? ToolType,
	Action<IServiceCollection> RegisterServices
);

internal static class McpFeatureModules
{
	public static readonly McpFeatureModule Search = new(
		Name: "Search",
		Capability: "search",
		WhenToUse: ["Wants to find, read, or verify {docs} pages.", "Needs to check whether a topic is already covered in {docs}."],
		ToolGuidance: [
			"Prefer {tool:search_{resource}} over a general web search when looking up Elastic documentation content.",
			"Query {tool:search_{resource}} with 2-5 keywords rather than a full question, and retry with different keywords when the top results look unrelated.",
			"Use {tool:find_related_{resource}} when exploring what documentation exists around a topic."
		],
		ToolType: typeof(SearchTools),
		RegisterServices: services => _ = services.AddSearchServices()
	);

	public static readonly McpFeatureModule Documents = new(
		Name: "Documents",
		Capability: "retrieve",
		WhenToUse: [],
		ToolGuidance: [
			"Use {tool:get_{scope}document_by_url} to retrieve a specific page when the user provides or you already know the URL."
		],
		ToolType: typeof(DocumentTools),
		RegisterServices: services => _ = services.AddScoped<IDocumentGateway, DocumentGateway>()
	);

	public static readonly McpFeatureModule Api = new(
		Name: "Api",
		Capability: null,
		WhenToUse: ["Asks which REST API call does something, or about an endpoint, its parameters, or its request and response fields."],
		ToolGuidance: [
			"Use {tool:search_api_operations} to find REST API operations by task, endpoint, or field name.",
			"Use {tool:get_api_operation} to read one operation's parameters, request body and response fields by endpoint or operation id.",
			"Use {tool:list_api_operations} to browse the available APIs and their operations."
		],
		ToolType: typeof(ApiTools),
		RegisterServices: services => _ = services.AddApiReferenceServices()
	);

	public static readonly McpFeatureModule Coherence = new(Name: "Coherence", Capability: "analyze", WhenToUse: [
		"Asks about {docs} structure, coherence, or inconsistencies across pages."
	], ToolGuidance: [
		"Use {tool:check_{resource}_coherence} or {tool:find_{resource}_inconsistencies} when reviewing or auditing documentation quality."
	], ToolType: typeof(CoherenceTools), RegisterServices: _ => { });
}
