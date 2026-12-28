// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.StyleGuide;

public sealed record TokenInfo(string Name, string Role, bool Swatch = false);

/// <summary>
/// The tokens the style guide documents. A test asserts each name is defined in the design-system CSS,
/// so a renamed or removed token fails the build instead of leaving a stale swatch.
/// </summary>
public static class StyleGuideTokens
{
	public static IReadOnlyList<TokenInfo> Surfaces { get; } =
	[
		new("--color-page", "Page background"),
		new("--color-surface", "Cards, inputs, overlays"),
		new("--color-surface-sunken", "Wells, code, sidebars")
	];

	public static IReadOnlyList<TokenInfo> Text { get; } =
	[
		new("--color-heading", "Headings"),
		new("--color-text", "Body copy"),
		new("--color-text-muted", "Secondary copy, captions")
	];

	public static IReadOnlyList<TokenInfo> Borders { get; } =
	[
		new("--color-border", "Dividers, card outlines"),
		new("--color-border-control", "Input and control outlines"),
		new("--color-border-strong", "Slab outlines, emphasis")
	];

	public static IReadOnlyList<TokenInfo> Accent { get; } =
	[
		new("--color-accent", "Links, primary actions"),
		new("--color-accent-hover", "Hover for accent"),
		new("--color-on-accent", "Text on accent fills"),
		new("--color-accent-surface", "Selected, tinted fills"),
		new("--color-accent-border", "Tinted outlines"),
		new("--color-brand-deep", "Slab plate, brand blocks"),
		new("--color-brand-bright", "Brand highlight"),
		new("--color-highlight", "Editorial highlight"),
		new("--color-emphasis", "Tags and badges that stand out"),
		new("--color-on-emphasis", "Text on emphasis fills"),
		new("--color-focus-ring", "Keyboard focus")
	];

	public static IReadOnlyList<TokenInfo> SectionTones { get; } =
	[
		new("--section-tone-default", "Rail head of a page outside a known section"),
		new("--section-tone-guides", "Rail head in Guides"),
		new("--section-tone-reference", "Rail head in Reference"),
		new("--section-tone-troubleshoot", "Rail head in Troubleshoot"),
		new("--section-tone-release-notes", "Rail head in Release notes"),
		new("--section-tone-apis", "Rail head in the APIs")
	];

	public static IReadOnlyList<TokenInfo> Code { get; } =
	[
		new("--color-code-bg", "Code panel background"),
		new("--color-code-border", "Code panel outline"),
		new("--color-code-text", "Code text"),
		new("--color-code-muted", "Code headers and comments"),
		new("--color-code-gutter", "Line numbers"),
		new("--color-code-keyword", "Keywords"),
		new("--color-code-string", "Strings"),
		new("--color-code-number", "Numbers"),
		new("--color-code-attr", "Attributes"),
		new("--color-code-type", "Types"),
		new("--color-code-variable", "Variables"),
		new("--color-code-literal", "Literals"),
		new("--color-code-punctuation", "Punctuation")
	];

	public static IReadOnlyList<TokenInfo> Status { get; } =
	[
		new("--color-success", "Success text and icons"),
		new("--color-success-surface", "Success fill"),
		new("--color-warning", "Warning text and icons"),
		new("--color-warning-surface", "Warning fill"),
		new("--color-danger", "Error text and icons"),
		new("--color-danger-surface", "Error fill"),
		new("--color-important", "Important text and icons"),
		new("--color-important-surface", "Important fill")
	];

	public static IReadOnlyList<TokenInfo> Lifecycle { get; } =
	[
		new("--lifecycle-ga", "GA: the dot and the word"),
		new("--lifecycle-preview", "Technical preview"),
		new("--lifecycle-beta", "Beta"),
		new("--lifecycle-experimental", "Experimental"),
		new("--lifecycle-planned", "Planned"),
		new("--lifecycle-development", "Development"),
		new("--lifecycle-deprecated", "Deprecated"),
		new("--lifecycle-removed", "Removed"),
		new("--lifecycle-discontinued", "Discontinued"),
		new("--lifecycle-unavailable", "Unavailable: the product is struck through")
	];

	public static IReadOnlyList<TokenInfo> Palette { get; } =
	[
		new("--palette-developer-blue", "Developer Blue"),
		new("--palette-midnight", "Midnight"),
		new("--palette-elastic-blue", "Elastic Blue"),
		new("--palette-elastic-blue-dark", "Elastic Blue, dark"),
		new("--palette-teal", "Teal"),
		new("--palette-pink", "Pink"),
		new("--palette-grey-50", "Grey 50"),
		new("--palette-grey-100", "Grey 100"),
		new("--palette-grey-300", "Grey 300"),
		new("--palette-grey-600", "Grey 600"),
		new("--palette-grey-800", "Grey 800"),
		new("--palette-white", "White")
	];

	public static IReadOnlyList<TokenInfo> TextSizes { get; } =
	[
		new("--text-xs", "12px · captions, labels"),
		new("--text-sm", "14px · UI text, tables"),
		new("--text-base", "16px · body"),
		new("--text-lg", "18px · lead"),
		new("--text-xl", "20px · h4"),
		new("--text-2xl", "24px · h3"),
		new("--text-3xl", "28px · h2"),
		new("--text-4xl", "40px · h1"),
		new("--text-5xl", "64px · display")
	];

	public static IReadOnlyList<TokenInfo> Spacing { get; } =
	[
		new("--space-1", "4px"),
		new("--space-2", "8px"),
		new("--space-3", "12px"),
		new("--space-4", "16px"),
		new("--space-5", "24px"),
		new("--space-6", "32px"),
		new("--space-7", "48px"),
		new("--space-8", "72px")
	];

	public static IReadOnlyList<TokenInfo> Radii { get; } =
	[
		new("--radius-sm", "4px · chips, code"),
		new("--radius-md", "6px · controls, cards"),
		new("--radius-lg", "12px · panels"),
		new("--radius-pill", "pill")
	];

	public static IReadOnlyList<TokenInfo> Shadows { get; } =
	[
		new("--shadow-slab-rest", "Resting slab"),
		new("--shadow-slab-sm", "Small slab"),
		new("--shadow-slab", "Raised slab")
	];

	public static IReadOnlyList<TokenInfo> Durations { get; } =
	[
		new("--duration-fast", "120ms · hover and focus colour changes"),
		new("--duration-base", "200ms · default for state changes"),
		new("--duration-slow", "360ms · entrances and large movement")
	];

	public static IReadOnlyList<TokenInfo> Rhythm { get; } =
	[
		new("--rhythm-tight", "8px · inside a component, such as a label and its field"),
		new("--rhythm-stack", "16px · between paragraphs and siblings in running content"),
		new("--rhythm-block", "24px · between a heading and its content, and between components"),
		new("--rhythm-group", "32px · between groups of components"),
		new("--rhythm-section", "48px · between sections of a page, and the padding of a band"),
		new("--rhythm-band", "72px · the top of a hero and the foot of the page's last band")
	];

	public static IReadOnlyList<TokenInfo> Fonts { get; } =
	[
		new("--font-body", "Inter · the interface and prose"),
		new("--font-display", "Geist Mono · hero titles, section headings and eyebrows"),
		new("--font-mono", "JetBrains Mono · code blocks, inline code and key caps")
	];

	public static IReadOnlyList<TokenInfo> Layouts { get; } =
	[
		new("--layout-max", "84.5rem (1352px) · contained: as wide as the elastic.co header"),
		new("--layout-max-wide", "120rem (1920px) · full width stops here and centres beyond it"),
		new("--layout-gutter", "1rem · between the window edge and the box, at every width"),
		new("--layout-gap", "2rem · between the sidebar, content and rail"),
		new("--layout-measure", "90ch · the reading measure the content is optimised for"),
		new("--layout-measure-wide", "110ch · the same in the full-width layout"),
		new("--layout-nav-min", "14rem · the sidebar stops shrinking here"),
		new("--layout-nav-max", "20rem · and stops growing here"),
		new("--layout-rail-min", "11rem · the rail stops shrinking here"),
		new("--layout-rail-max", "16rem · and stops growing here"),
		new("--layout-offset", "3rem · where the sticky sidebar and rail stick, under the header")
	];

	public static IReadOnlyList<TokenInfo> Controls { get; } =
	[
		new("--control-height-sm", "2rem · chips, small buttons, kbd rows"),
		new("--control-height-md", "2.5rem · buttons, fields, selects, quiet buttons"),
		new("--control-height-lg", "3rem · large buttons"),
		new("--control-gap", "0.5rem · between a control's icon, label and trailing parts"),
		new("--control-radius-sm", "8px · small controls, check boxes, kbd"),
		new("--control-radius-md", "10px · buttons, fields, selects"),
		new("--control-radius-lg", "12px · large buttons, toasts, pager links"),
		new("--kbd-height", "1.375rem · every key cap, so hints align"),
		new("--panel-radius", "14px · fold-outs: finder, jumper, menus"),
		new("--panel-pad", "0.375rem · inside a fold-out, so rows sit inset"),
		new("--row-radius", "9px · a row in a fold-out"),
		new("--row-pad", "Padding of a menu row"),
		new("--glass-blur", "The blur behind glass controls")
	];

	public static IReadOnlyList<TokenInfo> GlassRoles { get; } =
	[
		new("--glass-fill", "Glass control fill"),
		new("--glass-fill-hover", "Glass control fill under the pointer"),
		new("--glass-edge", "Glass control edge"),
		new("--glass-lit", "The light top edge of glass"),
		new("--glass-drop", "The small drop shadow of a resting control"),
		new("--glass-hover-lift", "Shadow of a hovered control"),
		new("--glass-press", "Inset shadow of a pressed control"),
		new("--glass-track", "Inset shadow of a sunken track"),
		new("--glass-hatch", "Disabled hatch"),
		new("--glass-sheen", "The sweep across a hovered button"),
		new("--glass-tooltip", "Tooltip fill"),
		new("--glass-tooltip-edge", "Tooltip edge"),
		new("--glass-tooltip-fg", "Tooltip text"),
		new("--glass-tooltip-shadow", "Tooltip shadow"),
		new("--glass-halo", "The soft halo around a hovered check box"),
		new("--color-tint", "The accent washed thin: hover rows and tinted hover"),
		new("--color-tint-strong", "The accent washed stronger: selected rows and chips"),
		new("--color-tint-edge", "The accent edge of a hovered field or chip"),
		new("--color-placeholder", "Placeholder text, lighter than the text"),
		new("--color-placeholder-focus", "Placeholder text while the field has focus"),
		new("--aurora-pink", "The pink end of the aurora gradient"),
		new("--aurora-gradient", "Blue, teal and pink: the edge of a hovered secondary button and the segmented underline"),
		new("--focus-ring", "The one focus ring of every control"),
		new("--action-fill", "Primary action fill"),
		new("--action-fill-hover", "Primary action fill under the pointer"),
		new("--action-shadow", "Primary action shadow"),
		new("--action-shadow-hover", "Primary action shadow under the pointer"),
		new("--action-shadow-press", "Primary action shadow while pressed"),
		new("--action-shadow-small", "Shadow of a filled check box or switch"),
		new("--danger-fill", "Danger action fill"),
		new("--danger-shadow", "Danger action shadow"),
		new("--thumb-fill", "Switch thumb"),
		new("--thumb-shadow", "Switch thumb shadow"),
		new("--panel-bg", "Fold-out glass"),
		new("--panel-shadow", "Fold-out shadow"),
		new("--panel-footer", "The hint row at the foot of a fold-out"),
		new("--glyph-check", "A tick, as a mask"),
		new("--glyph-plus", "A plus, as a mask"),
		new("--glyph-warning", "A warning mark, as a mask"),
		new("--glyph-error", "An error mark, as a mask"),
		new("--glyph-success", "A success mark, as a mask")
	];

	public static IReadOnlyList<TokenInfo> Motion { get; } =
	[
		new("--motion-fade", "180ms · colour and edge changes; stays under reduced motion"),
		new("--motion-press", "60ms · a press; zero under reduced motion"),
		new("--motion-lift", "180ms · a hover lift or a spring; zero under reduced motion"),
		new("--motion-slide", "420ms · a thumb sliding, a tick drawing; zero under reduced motion"),
		new("--motion-sweep", "650ms · the sweep across a button; zero under reduced motion"),
		new("--motion-spring", "Spring easing for what moves"),
		new("--motion-ease", "Ease for what fades")
	];

	public static IReadOnlyList<TokenInfo> Landing { get; } =
	[
		new("--fx-blob-1", "Moving aurora, first blob", true),
		new("--fx-blob-2", "Moving aurora, second blob", true),
		new("--fx-blob-3", "Moving aurora, third blob", true),
		new("--fx-blob-4", "Moving aurora, fourth blob", true),
		new("--fx-ribbon", "The slowly turning ribbon behind the aurora"),
		new("--fx-ribbon-opacity", "How strongly the ribbon shows"),
		new("--fx-lines", "Large contour lines far behind everything"),
		new("--fx-lines-2", "A second, wider tile of lines drifting at its own pace, so the pair does not visibly repeat"),
		new("--fx-lines-opacity", "How strongly the lines show, lighter on a light page"),
		new("--fx-tone-1", "Section tone, blue", true),
		new("--fx-tone-2", "Section tone, teal", true),
		new("--fx-tone-3", "Section tone, pink", true),
		new("--fx-tone-4", "Section tone, violet", true),
		new("--fx-tone-5", "Section tone, amber", true),
		new("--fx-tone-6", "Section tone, coral", true),
		new("--landing-glass-fill", "Frosted surface fill: header, pills, hovered rows", true),
		new("--landing-glass-fill-hi", "Frosted surface fill for cards and tiles", true),
		new("--landing-glass-edge", "Frosted surface light edge", true),
		new("--landing-glass-line", "Frosted surface dividers and the bar's border", true),
		new("--landing-glass-shadow", "Shadow under a frosted card"),
		new("--landing-glass-shadow-bar", "Shadow under a frosted header"),
		new("--landing-glass-shadow-icon", "Shadow under a frosted icon tile")
	];

	public static IReadOnlyList<TokenInfo> AllNames { get; } =
	[
		.. Surfaces,
		.. Text,
		.. Borders,
		.. Accent,
		.. SectionTones,
		.. Status,
		.. Lifecycle,
		.. Palette,
		.. TextSizes,
		.. Spacing,
		.. Radii,
		.. Shadows,
		.. Durations,
		.. Controls,
		.. GlassRoles,
		.. Motion,
		.. Layouts,
		.. Rhythm,
		.. Fonts,
		.. Landing,
		new("--ease-standard", "Standard easing"),
		new("--ease-spring", "Spring easing")
	];
}
