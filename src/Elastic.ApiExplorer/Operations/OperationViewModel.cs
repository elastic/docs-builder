// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Structural;
using Elastic.Documentation;
using Microsoft.AspNetCore.Html;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Operations;

/// <summary>The Authentication section of an endpoint that sets its own <c>security</c>: the alternatives to authenticate with.</summary>
public record AuthenticationSectionModel(
	IReadOnlyList<AuthRequirement> Requirements,
	bool Optional,
	Func<string?, HtmlString> RenderMarkdown
);

/// <summary>Required privileges and credentials for the Required privileges and Authentication sections; <paramref name="RenderMarkdown"/> renders descriptions.</summary>
public record AuthorizationSectionModel(
	IReadOnlyList<AuthRequirement> Requirements,
	IReadOnlyList<PrivilegeRow> Privileges,
	Func<string?, HtmlString> RenderMarkdown,
	bool AuthenticationOptional = false
);

/// <summary>One link of the section bar above an operation's description.</summary>
public record SectionLink(string Label, string Anchor);

/// <summary>The section bar: its links, and the operation's methods and title that it shows on a row above them once it pins.</summary>
public record SectionLinksModel(string? Title, IReadOnlyList<string> Methods, IReadOnlyList<SectionLink> Links);

public class OperationViewModel(ApiRenderContext context) : ApiViewModel(context)
{
	public required ApiOperation Operation { get; init; }

	public override bool VersionNoticeInBadges => true;

	/// <summary>Precomputed structural content of the page; built before the slice renders.</summary>
	public required OperationPageModel Page { get; init; }

	public AuthorizationSectionModel Authorization =>
		new(
			Page.AuthRequirements,
			Page.RequiredPrivileges,
			markdown => RenderMarkdown(markdown),
			Page.AuthBadge?.Kind == AuthBadgeKind.Optional
		);

	/// <summary>The sections the section bar links to, in page order, after Overview.</summary>
	public IReadOnlyList<SectionLink> SectionLinks => field ??= BuildSectionLinks();

	private List<SectionLink> BuildSectionLinks()
	{
		var links = new List<SectionLink>(
			Page.ParameterSections.Select(static s => new SectionLink(ParameterLabel(s.Location), s.Header.Anchor))
		);
		if (Operation.Operation.RequestBody is not null)
			links.Add(new SectionLink("Body", "request-body"));
		if (Page.Responses.Count > 0)
			links.Add(new SectionLink("Responses", "responses"));
		return links;
	}

	private static string ParameterLabel(ParameterLocation location) =>
		location == ParameterLocation.Header ? "Headers" : location.ToString();

	/// <summary>Where the <c>auth</c> badge links: the Authentication page, or the endpoint's own section.</summary>
	public string? AuthBadgeHref => Page.AuthBadge?.Target switch
	{
		AuthBadgeTarget.Section => "#authentication",
		AuthBadgeTarget.Page => LandingNavigationItem.Of(CurrentNavigationItem.NavigationRoot)?.AuthenticationUrl,
		_ => null
	};

	protected override string? LayoutPageTitle =>
		OpenApiExtensionReader.GetSummary(Operation.Operation) ?? CurrentNavigationItem.NavigationTitle;

	// Lifting the authorization text out can leave nothing in the description, and a page with no meta description is worse.
	protected override string? LayoutPageDescription =>
		ApiSeoDescription.OperationText(Page.DescriptionMarkdown, OpenApiExtensionReader.GetSummary(Operation.Operation));

	protected override string? FallbackPageDescription =>
		ApiFallbackDescription.For(Operation, RenderContext, CurrentNavigationItem.NavigationTitle);

	protected override IReadOnlyList<HeadingItem> GetTocItems()
	{
		var operation = Operation.Operation;
		var tocItems = new List<HeadingItem> { new("Paths", "paths", 2) };

		if (Page.RequiredPrivileges.Count > 0)
			tocItems.Add(new HeadingItem("Required privileges", "required-privileges", 2));

		if (Page.AuthRequirements.Count > 0)
			tocItems.Add(new HeadingItem("Authentication", "authentication", 2));

		// The path parameters have never had an entry: they sit right under the paths they belong to.
		tocItems.AddRange(
			Page
				.ParameterSections
				.Where(static s => s.Location != ParameterLocation.Path)
				.Select(static s => new HeadingItem(s.Header.Title, s.Header.Anchor, 2))
		);

		if (operation.RequestBody is not null)
			tocItems.Add(new HeadingItem("Request body", "request-body", 2));

		if (operation.Responses is { Count: > 0 })
			tocItems.Add(new HeadingItem("Responses", "responses", 2));

		return tocItems;
	}

	public IReadOnlyList<ApiServerDisplay> Servers => field ??= StructuralViewModel.ToDisplays(Page.Servers);

	public OperationExamplesPanelModel? ExamplesPanel =>
		Page.Scenarios.Count == 0 ? null : new OperationExamplesPanelModel { Scenarios = Page.Scenarios };
}
