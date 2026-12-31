// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components;
using Elastic.Documentation.Site.Components.Cards.Card;
using Elastic.Documentation.Site.Components.Cards.CtaCard;
using Elastic.Documentation.Site.Components.Cards.EmptyState;
using Elastic.Documentation.Site.Components.Cards.LinkTile;
using Elastic.Documentation.Site.Components.Cards.ReleaseCard;
using Elastic.Documentation.Site.Components.Chrome.Banner;
using Elastic.Documentation.Site.Components.Chrome.DeploymentInfo;
using Elastic.Documentation.Site.Components.Chrome.DiagnosticsPanel;
using Elastic.Documentation.Site.Components.Chrome.Feedback;
using Elastic.Documentation.Site.Components.Chrome.SiteFooter;
using Elastic.Documentation.Site.Components.Chrome.SiteHeader;
using Elastic.Documentation.Site.Components.Chrome.ThemeSwitch;
using Elastic.Documentation.Site.Components.Forms.Check;
using Elastic.Documentation.Site.Components.Forms.Chip;
using Elastic.Documentation.Site.Components.Forms.FilterBar;
using Elastic.Documentation.Site.Components.Forms.SearchField;
using Elastic.Documentation.Site.Components.Forms.Segmented;
using Elastic.Documentation.Site.Components.Forms.SelectField;
using Elastic.Documentation.Site.Components.Forms.SplitButton;
using Elastic.Documentation.Site.Components.Forms.Switch;
using Elastic.Documentation.Site.Components.Forms.TextField;
using Elastic.Documentation.Site.Components.Navigation.Breadcrumb;
using Elastic.Documentation.Site.Components.Navigation.DocsBar;
using Elastic.Documentation.Site.Components.Navigation.Finder;
using Elastic.Documentation.Site.Components.Navigation.IdentityMenu;
using Elastic.Documentation.Site.Components.Navigation.LinkMenu;
using Elastic.Documentation.Site.Components.Navigation.NavSide;
using Elastic.Documentation.Site.Components.Navigation.PageActions;
using Elastic.Documentation.Site.Components.Navigation.PageJumper;
using Elastic.Documentation.Site.Components.Navigation.Pager;
using Elastic.Documentation.Site.Components.Navigation.RailHead;
using Elastic.Documentation.Site.Components.Navigation.Toc;
using Elastic.Documentation.Site.Components.Overlays.AskAi;
using Elastic.Documentation.Site.Components.Overlays.Flyout;
using Elastic.Documentation.Site.Components.Overlays.Toast;
using Elastic.Documentation.Site.Components.Pages.ApiReference.ExpandAll;
using Elastic.Documentation.Site.Components.Pages.ApiReference.ParamSummary;
using Elastic.Documentation.Site.Components.Pages.ApiReference.Privileges;
using Elastic.Documentation.Site.Components.Pages.ApiReference.RailFacts;
using Elastic.Documentation.Site.Components.Pages.ApiReference.SectionLinks;
using Elastic.Documentation.Site.Components.Pages.SearchPage;
using Elastic.Documentation.Site.Components.Primitives.AppliesPopover;
using Elastic.Documentation.Site.Components.Primitives.Badge;
using Elastic.Documentation.Site.Components.Primitives.Button;
using Elastic.Documentation.Site.Components.Primitives.CopyButton;
using Elastic.Documentation.Site.Components.Primitives.Kbd;
using Elastic.Documentation.Site.Components.Primitives.Link;
using Elastic.Documentation.Site.Components.Primitives.Method;
using Elastic.Documentation.Site.Components.Primitives.Skeleton;
using Elastic.Documentation.Site.Components.Primitives.Tooltip;

namespace Elastic.Documentation.Site.StyleGuide;

public sealed record StyleGuidePage(string Slug, string Title, string Group, string Lead);

public sealed class StyleGuideViewModel
{
	public required StyleGuidePage Page { get; init; }
	public required IReadOnlyList<StyleGuidePage> Pages { get; init; }
	public required Func<string, string> Static { get; init; }

	/// <summary>An exported copy has no dev server behind it, so it leaves out the download button.</summary>
	public bool Offline { get; init; }
}

/// <summary>The living style guide served at <c>/style-guide</c>. Pages render real design-system markup, so the guide cannot drift from the product.</summary>
public static class StyleGuideCatalog
{
	public const string Route = "/style-guide";

	public static IReadOnlyList<StyleGuidePage> Pages { get; } =
	[
		new(
			"foundations",
			"Foundations",
			"Foundations",
			"Colour roles, type, spacing, radius and elevation. Every value on this page is read live from the design tokens."
		),
		new(
			"themes",
			"Themes",
			"Foundations",
			"How light, dark and custom themes work, and how to write your own by overriding tokens only."
		),
		new(
			"layouts",
			"Page width",
			"Foundations",
			"The two width modes, the content measure, and how the sidebar and rail take what is left."
		),
		new(
			"page-layouts",
			"Page layouts",
			"Foundations",
			"The four layouts a page is built on, drawn to scale in both width modes. A new page starts from one of these."
		),
		new(
			"breakpoints",
			"Breakpoints",
			"Foundations",
			"The three widths everything breaks at, and how each layout breaks, shown in live frames."
		),
		new(
			"hero-variants",
			"Hero variants",
			"Foundations",
			"The ten hero variants, the hero with an aside, and the call-to-action band, each with the teal call-to-action button."
		),
		new(
			"backgrounds",
			"Hero and section backgrounds",
			"Foundations",
			"The backgrounds a band can have, from plain to the hero gradient, and which pages use each."
		),
		new("grid", "Grid and rhythm", "Foundations", "The content grid, and the six steps that space everything on a page."),
		new("motion", "Motion", "Foundations", "Durations, easing and the reduced-motion policy."),
		new(
			"decisions",
			"Design decisions and gaps",
			"Foundations",
			"What was normalized, which components were built without a design, and what is not ported yet."
		),
		new(
			"actions",
			"Actions and inputs",
			"Components",
			"Buttons, links and form controls. Each example is the real component, rendered from the model call shown under Code."
		),
		new(
			"content",
			"Content directives",
			"Components",
			"The components behind MyST directives: admonitions, dropdowns, steppers, tabs and buttons."
		),
		new(
			"markdown-compare",
			"Markdown components",
			"Components",
			"Each Markdown component as the design guide draws it, beside the same component written in Markdown and rendered by the real pipeline."
		),
		new(
			"chrome",
			"Header and footer",
			"Components",
			"The bars above and below the page: the site header, the deployment details, the docs bar with its menus, and the footer."
		),
		new(
			"sidebar",
			"Sidebar and rail",
			"Components",
			"The tree beside the content, with and without islands, and the rail on its right: outline, page actions, call to action and feedback."
		),
		new(
			"search",
			"Search",
			"Components",
			"The search field, the dialog in each of its states, the page jumper that searches as you type, and the full search page."
		),
		new("cards", "Cards and tiles", "Components", "Cards, link tiles and release cards. Hover a card to see the slab shadow."),
		new("feedback", "Feedback and overlays", "Components", "Tooltips, toasts, banners, skeletons, empty states and flyouts."),
		new("navigation", "Navigation parts", "Components", "Breadcrumbs and previous/next links."),
		new(
			"heroes",
			"Heroes and sections",
			"Components",
			"The bands that open a page and the sections that make up the landing pages, in every variant."
		),
		new("badges", "Labels and badges", "Components", "Status and tag badges, HTTP methods, applies-to badges and keyboard keys."),
		new(
			"api",
			"API reference",
			"Components",
			"The pieces of the API pages: the facts beside the intro, and the rest as they are built."
		),
		new(
			"previews",
			"Page previews",
			"Previews",
			"Whole pages of the isolated, assembler and Codex builds, rendered with placeholder content."
		),
		new(
			UiStateCatalog.StatesPage,
			"All states",
			"Previews",
			"Every page, component example, layout and preview the UI exposes, each with its own address, with the design system on and off."
		)
	];

	// Components that render Markdown live in Elastic.Markdown, which depends on this project, so they add their sections through
	// Add. Sections added later follow the ones listed here.
	private static readonly Dictionary<string, List<ComponentSection>> Sections = new(StringComparer.OrdinalIgnoreCase)
	{
		["actions"] =
		[
			ButtonExamples.Buttons,
			LinkExamples.Links,
			TextFieldExamples.Fields,
			SelectFieldExamples.Selects,
			CheckExamples.Checks,
			SwitchExamples.Switches,
			ChipExamples.Chips,
			SegmentedExamples.Segmenteds,
			FilterBarExamples.FilterBars,
			SplitButtonExamples.SplitButtons,
			CopyButtonExamples.Buttons
		],
		["api"] =
		[
			RailFactsExamples.Facts,
			ParamSummaryExamples.Summaries,
			ExpandAllExamples.Toggles,
			PrivilegesExamples.Privileges,
			SectionLinksExamples.Bars
		],
		["content"] = [],
		["markdown-compare"] = [],
		["chrome"] =
		[
			SiteHeaderExamples.Headers,
			ThemeSwitchExamples.Switches,
			DeploymentInfoExamples.Deployments,
			DocsBarExamples.Bars,
			LinkMenuExamples.Menus,
			IdentityMenuExamples.Menus,
			SiteFooterExamples.Footers,
			DiagnosticsPanelExamples.Panels
		],
		["sidebar"] =
		[
			RailHeadExamples.Heads,
			NavSideExamples.Sidebars,
			TocExamples.Tocs,
			PageActionsExamples.Actions,
			CtaCardExamples.Ctas,
			FeedbackExamples.Feedbacks
		],
		["search"] = [SearchFieldExamples.Searches, FinderExamples.Finders, PageJumperExamples.Jumpers, SearchPageExamples.Pages],
		["feedback"] =
		[
			AskAiExamples.Assistants,
			TooltipExamples.Tooltips,
			ToastExamples.Toasts,
			BannerExamples.Banners,
			SkeletonExamples.Skeletons,
			EmptyStateExamples.EmptyStates,
			FlyoutExamples.Flyouts
		],
		["cards"] = [CardExamples.Cards, LinkTileExamples.Tiles, ReleaseCardExamples.Releases],
		["navigation"] = [BreadcrumbExamples.Trails, PagerExamples.Pagers],
		["badges"] =
		[
			BadgeExamples.Badges,
			MethodBadgeExamples.Methods,
			AppliesPopoverExamples.Popovers,
			AppliesPopoverExamples.Lifecycles,
			AppliesPopoverExamples.Several,
			AppliesPopoverExamples.InPage,
			KbdExamples.Keys
		]
	};

	private static readonly Lock SectionsGate = new();

	/// <summary>The component sections shown on each component page, keyed by page slug.</summary>
	public static IReadOnlyDictionary<string, IReadOnlyList<ComponentSection>> ComponentPages
	{
		get
		{
			lock (SectionsGate)
				return Sections.ToDictionary(
					page => page.Key,
					page => (IReadOnlyList<ComponentSection>)page.Value.ToArray(),
					StringComparer.OrdinalIgnoreCase
				);
		}
	}

	/// <summary>Adds component sections to a component page. A section that is already on the page, by title, is not added twice.</summary>
	public static void Add(string slug, params ComponentSection[] sections)
	{
		lock (SectionsGate)
		{
			if (!Sections.TryGetValue(slug, out var page))
				Sections[slug] = page = [];
			foreach (var section in sections.Where(s => page.TrueForAll(p => p.Title != s.Title)))
				page.Add(section);
		}
	}

	public static StyleGuidePage Default => Pages[0];

	public static StyleGuidePage? Find(string? slug) =>
		string.IsNullOrEmpty(slug)
			? Default
			: Pages.FirstOrDefault(p => string.Equals(p.Slug, slug.Trim('/'), StringComparison.OrdinalIgnoreCase));

	/// <summary>Renders a guide page to a complete HTML document, or <c>null</c> when the slug is unknown.</summary>
	public static Task<string?> RenderAsync(string? slug, Func<string, string> staticUrl, Cancel ctx = default) =>
		RenderPageAsync(slug, staticUrl, offline: false, ctx);

	/// <summary>Renders a guide page, optionally as the offline copy that leaves out the dev-server controls.</summary>
	public static async Task<string?> RenderPageAsync(string? slug, Func<string, string> staticUrl, bool offline, Cancel ctx)
	{
		var page = Find(slug);
		if (page is null)
			return null;

		// The states page links to routes only the dev server has, so an exported copy leaves it out.
		var pages = offline ? Pages.Where(p => p.Slug != UiStateCatalog.StatesPage).ToList() : Pages;
		var model = new StyleGuideViewModel { Page = page, Pages = pages, Static = staticUrl, Offline = offline };
		using var writer = new StringWriter();
		if (ComponentPages.TryGetValue(page.Slug, out var sections))
		{
			await ComponentsView.Create(new ComponentsPageModel { Guide = model, Sections = sections }).RenderAsync(
				writer,
				cancellationToken: ctx
			);
			return writer.ToString();
		}

		switch (page.Slug)
		{
			case "themes":
				await Themes.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "grid":
				await Grid.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "hero-variants":
				await HeroVariants.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "backgrounds":
				await Backgrounds.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "breakpoints":
				await Breakpoints.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "page-layouts":
				await PageLayouts.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "layouts":
				await Layouts.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "motion":
				await Motion.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "heroes":
				await Heroes.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "previews":
				await Previews.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case UiStateCatalog.StatesPage:
				await States.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			case "decisions":
				await Decisions.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
			default:
				await Foundations.Create(model).RenderAsync(writer, cancellationToken: ctx);
				break;
		}
		return writer.ToString();
	}
}
