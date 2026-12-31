---
navigation_title: Design system
---

# Design system

The design system gives Razor views, directive renderers, and client-side enhancements one set of tokens, components, and themes.
It ships behind the `NAVIGATION_PREVIEW` feature flag.
With the flag off, pages render exactly as before.

## Style guide

`docs-builder serve` hosts a living style guide at `http://localhost:3000/style-guide`.
It renders real design-system markup and reads every swatch, type size, and spacing value from the tokens, so it can't drift from the product.
The route doesn't depend on the feature flag.

The style guide is only served by `docs-builder serve`.

Besides the components, the guide lists the heroes and landing sections in every variant, and has page previews: whole pages of the isolated, assembler, Codex and API builds.
The previews are written by the real pipeline, not copied from it. A small sample documentation set, including a hub page and a page that uses every directive and role, is built by the real generator with the new design on. The Codex landing and group pages come from the real Codex navigation and views over a few sample sets, and the API pages from the real API Explorer over a made-up spec. The previews need no repository.
Each is also served on its own at `/style-guide/preview/<id>`.

### All states

The **All states** page, at `/style-guide/states`, lists every page and state the UI exposes: guide pages, every component example, layout samples and whole-page previews.
Each state has a stable id and its own address, `/style-guide/state/<id>`, which renders it alone, for example `/style-guide/state/component/actions/btn/primary` or `/style-guide/state/preview/api-operation`.
Add `?flags=off` to render a state without `NAVIGATION_PREVIEW`: the page then loads `styles.css` and `main.js` and is built by the legacy views.
The previews can be shown both ways, except for two that are built from design-system parts with no legacy counterpart (`assembler-article-island` and `codex-docs-group`); those answer `404` with `?flags=off`.
Component examples only have the design-system form for now.
The ids come from `UiStateCatalog`, which is also the list the tests walk, so a new example or preview shows up on the page and in the checks without being named anywhere else.
`/style-guide/preview/<id>` takes the same `?flags=off`.

Tests render each preview with the flag on and off, and a guard test fails when a flag-on preview uses a class that no design-system stylesheet defines.
The classes that are still undefined are pinned in `StyleGuidePreviewClassTests`; the test fails when a class gets a rule and is still listed, so the list only shrinks.
The routes are mapped by `StyleGuideEndpoints.MapStyleGuide`, which `docs-builder serve` calls and a test can call on its own.
`StyleGuideSweepTests` in `Documentation.Builder.Tests` starts a Kestrel in the test process on a free port, with no `docs` checkout and no child process, and requests every state with the flag on and off.
It fails on any status other than `200`, on a flag-on page that loads `styles.css`, and on a flag-off page that loads `ds.css`.
`StyleGuideStatesTests` in the journeys project opens every preview and layout from the states page in Chrome, with the flag on and off, at 375px and 1280px, and pins the states whose page is wider than the window.
That list is a set of known defects: fix the page and take its line out; a new line is a regression.
The exported zip leaves the states page out, because it links to routes only the dev server has.

The **Download** button in the guide header downloads a zip with every guide page and preview as static HTML, next to the design-system assets in `_static`.
The pages link to each other and to the assets with relative paths, so the folder opens from disk or can be shared.

## Enable the design system on site pages

Set the flag through the environment when you run the server:

```shell
FEATURE_NAVIGATION_PREVIEW=true dotnet run --project src/tooling/docs-builder -- serve
```

The assembler preview of a pull request builds with the `preview` environment of `config/assembler.yml`, which leaves `NAVIGATION_PREVIEW` off.
To see flag-gated work on the preview, add the label `preview:navigation-preview` to the pull request: the next preview build exports `FEATURE_NAVIGATION_PREVIEW=true`, and adding or removing the label starts that build.
Any flag that `FeatureFlags.KnownKeys` lists works the same way as `preview:<flag>`; a label naming another flag is reported in the job log and ignored.
The label has to exist in the repository before it can be applied.

When the flag is on, the page head loads `ds-layers.css`, `ds.css` and `ds.js` and nothing else: not `styles.css`, `main.js` or the build-type stylesheets.
`ds.js` carries its own runtime in `Assets/ds/runtime.ts`, the framework-free parts of `main.ts`: htmx navigation, telemetry, code highlighting, math, diagrams and tables.
`Assets/ds/bundle.test.ts` fails when anything in the `ds.ts` import graph pulls in React, EUI or Emotion.

Every page, with the flag on or off, says how it was built in two meta tags in its head:

```html
<meta name="docs:features" content="assembler-api-explorer navigation-preview page-feedback">
<meta name="docs:build-type" content="assembler">
```

`docs:features` lists the enabled feature flags in kebab-case, sorted, with environment overrides applied. The attribute is left out when no flag is on. `docs:build-type` is `isolated`, `assembler` or `codex`. Browser journey tests and monitors read them to decide which steps apply to the site they are running against.

## Tokens

All design-system CSS lives in `src/Elastic.Documentation.Site/Assets/ds/` and is bundled from `Assets/ds.css`.
Tokens come in three tiers:

| Tier | File | Contents |
|---|---|---|
| Palette | `ds/tokens/primitives.css` | Raw brand colours, named for what they are, such as `--palette-elastic-blue` |
| Scales | `ds/tokens/scales.css` | Type, spacing, radius, z-index, motion, and font stacks |
| Roles | `ds/themes/bold-minimal.css` | Colour roles, such as `--color-text` and `--color-accent`, and the slab shadows |

Components read roles and scales and never raw colour values.
A test fails the build when component CSS contains a hex colour, a colour function, or `!important`.

## Components

Each component is a Razor slice in its own folder under `src/Elastic.Documentation.Site/Components/<Group>/<Name>/`, where the group is Primitives, Forms, Navigation, Chrome, Overlays, Cards or Pages:

| File | Purpose |
|---|---|
| `_<Name>.cshtml` | The markup. Views only print the model; decisions such as class names live in the model |
| `<Name>Model.cs` | A record with typed parameters, using enums instead of strings for variants |
| `<name>.css` | Styles in the `ds.components` layer, imported from `Assets/ds.css` |
| `<Name>Examples.cs` | The canonical examples, shared by the style guide and the tests |

The components that render Markdown output, such as admonitions, tabs and code blocks, live in `src/Elastic.Markdown/Components/<Name>/` instead, and keep their stylesheets in the site bundle under `Components/Markdown/<Name>/`.

Call a component from another view with `@await RenderPartialAsync(_Button.Create(new ButtonModel { ... }))`.
The style guide renders every example live and shows the model call and the exact HTML next to it.

Tests render every example and check that:

- no icon name is unknown,
- every class in the markup is defined in the design-system CSS,
- every link and button has an accessible name and every input has a label,
- ids are unique on a page, and
- every component stylesheet is imported by the bundle.

## Directives

With the flag on, these directives render with design-system components instead of their legacy views: admonitions, dropdowns, tabs, steppers, buttons, button groups and fenced code blocks.
`DirectiveHtmlRenderer` asks `DesignSystemDirectives` first; when it handles the block, the legacy view is skipped, and otherwise rendering continues as before.
Parsing, nested Markdown and cross-references are unchanged, so only the markup differs.
Tabs that share a `sync` group stay in step through `Assets/ds/tabs.ts`, which binds to `data-tab-sync-*` attributes and not to the legacy tab classes.
Code blocks keep `pre code`, so the existing client-side highlighter still finds them, and `Assets/ds/copy.ts` reveals the copy button, which is hidden in the HTML because it cannot work without JavaScript.

Flag-on tests live in `tests/Elastic.Authoring.Tests/DesignSystem/`.
Set `NavigationPreview = true` in the `SetupOptions` of an authoring test to render a document with the flag on.

## Content directives

Directives whose legacy markup already used semantic classes keep that markup and gain design-system CSS: agent skills, contributors, related learning, CLI modifiers, applies-to switches, hub pages, tables and mermaid diagrams.
Directives that depended on utility classes or inline handlers are rebuilt as components:

| Directive | Component | Notes |
|---|---|---|
| Image, figure | `Image` | A link to the image that opens a native `dialog` lightbox; without script the link opens the image |
| Image carousel | `Image` | A scroll-snap row; script reveals the previous, next and dot controls |
| Page card | `PageCard` | One whole-row link with one arrow |
| Listing | `Listing` | Page cards with a filter bar that script reveals |
| Diagnostics console | `DiagnosticsPanel` | The developer console on `docs-builder serve`; script polls the build state |

## Pages and layouts

With the flag on, these layouts also use design-system markup:

| Layout | Notes |
|---|---|
| Full-page search | The `SearchPage` component: a form, facets and results drawn by script from the same search API as the dialog. Questions also get a streamed AI answer above the results, from the same endpoint as Ask AI |
| Codex | The same shell as documentation pages, with the inline docs search in the header and landing pages built from `codex-card` markup |
| API reference | The documentation shell with the API switchers above the tree as link menus, a jump field that filters the tree, and `api-reference.css`, the previous API styles ported onto tokens. The pieces of an API page are components under `Components/Pages/ApiReference/`, such as the base URL and version facts. They write the same markup with the flag on or off: `api-docs.css` styles it with the flag off and the component's stylesheet with the flag on |
| Hub | A full-bleed hero band on the gradient with the cluster art, a pastel page wash behind the sections, no sidebar, and a Get started slab built from `GetStartedDesignView.cshtml`. Compare against the Hub board in the design zip |
| Landing, archive, 404, Codex landing, search | Built to the Landing, Archive, NotFound, Codex and Search boards. The footer is light by default and dark on archive and Codex pages, and the Codex header is a dark band |

`Elastic.Markdown/Layout/_DesignSystemShellStart.cshtml` and `_DesignSystemShellEnd.cshtml` are the one place that composes the shell, so documentation and Codex pages share it. They are two partials because a layout writes its body in place, so the body is rendered between them.

## Layouts and grid

Every page is one of a few named layouts, defined in `Assets/ds/patterns/layout.css`. A new page picks one and fills its slots; it does not set its own widths, gutters or breakpoints.

| Layout | Columns | Used by |
|---|---|---|
| `layout layout--single` | One column inside the page box | Archive, search, 404, Codex sections |
| `layout layout--bands` (+ `layout--wash`) | A stack of full-width `band`s, each with its content in `band__content`, which takes the same box as the header's content; `band--hero` for a hero | Hub pages and the landing page |
| `layout layout--two` | Sidebar, content | Pages that need no rail |
| `layout layout--three` | Sidebar, content, right-hand rail | Documentation articles, Codex documentation, API pages |

A page whose rail holds what it cannot do without, such as the API pages' request and response examples, adds `layout--rail-after`. On narrow screens the rail then sits under the content, instead of above it or hidden.

There are two width modes. **Contained** is the default: the page box is `--layout-max` (84.5rem, 1352px) wide, centred, with a `--layout-gutter` (1rem) on each side, and it is the width of the elastic.co header, which follows the token; the assembler has to be contained. **Full width** is a mode of the page, not of one layout: `FullWidth` on the layout model adds `layout-full` to the body. The header bar is always the whole window, and its content shares `--layout-max` with the page, so in full width both widen together and the sidebar stays under the header's left edge. The sidebar anchors there and the content and rail are centred in the rest, up to `--layout-max-wide` (120rem), so a 4K window is not sparse. API reference pages (not the API catalog) are full width with the new design, so the injected masthead widens with them.

The content is optimised for `--layout-measure` (90ch; `--layout-measure-wide`, 110ch, in full width). The sidebar and rail take what is left of the box after the content and `--layout-gap`: 55% to the sidebar and 45% to the rail, each clamped between its `--layout-nav-min`/`--layout-nav-max` or `--layout-rail-min`/`--layout-rail-max`. Beyond the maxima the content grows (contained) or the group is centred (full width). The parts are `layout__nav`, `layout__main`, `layout__content` and `layout__rail`.

Sizes are in `rem`, so they follow the reader's font size, and the content measure is in `ch`; `px` is only for borders and the three breakpoints. The breakpoints are 1100px (the rail drops above the content), 860px (the sidebar becomes a drawer) and 760px (grids become one column); media queries cannot read custom properties, so they are written out in the CSS.

Gaps between things come from six rhythm steps named for what they separate: `--rhythm-tight` (8px, inside a component), `--rhythm-stack` (16px, running content), `--rhythm-block` (24px, a heading and its content, and between components), `--rhythm-group` (32px), `--rhythm-section` (48px, between sections and the padding of a band) and `--rhythm-band` (72px, the top of a hero and the foot of the last band). `stack` spaces its children with them and `section` and `section--band` pad a band. Pages read these tokens, not raw `--space` steps.

All stylesheets use three breakpoints only, 760, 860 and 1100 pixels; a test fails on any other `@media` width (container queries are exempt).

Repeating blocks inside the content use the content grid: `grid grid--2`, `grid--3` or `grid--4` step down by themselves, and `grid--auto` fits as many columns as `--grid-min` allows. The style guide shows the layouts, drawn to scale in both width modes, at `/style-guide/layouts`, and the grid and rhythm at `/style-guide/grid`.

## Page layout

With the flag on, pages use a design-system shell: header, sidebar, article, right-hand rail and footer.
The article uses the `prose` class, so plain Markdown output is styled by tag from the design-system tokens, and dark mode applies to prose as well.
On narrow screens the sidebar becomes a drawer that opens from a checkbox, so it needs no JavaScript.

The sidebar tree is rendered once per section and shared by every page in it, so `NavigationCurrentMarker` stamps the current page into it for each page, adding `aria-current="page"` and opening the folders above it.
Folders expand with native checkboxes, and `Assets/ds/nav.ts` only restores what the reader opened.
The outline in the rail marks the heading in view through `Assets/ds/toc.ts`.

## Interactive pieces

These replace React components built on EUI. Each renders complete markup on the server and uses a small script only to add behaviour.

| Piece | Replaces | How it works |
|---|---|---|
| Applies-to badge | `applies-to-popover` | A button and a panel. `Assets/ds/applies-popover.ts` gives the panel an id and makes it a popover the button opens, in the browser's top layer, so no ancestor can clip it. Unbound, the panel shows while the button has focus |
| Search | The inline docs search (`Finder`, source `site`) in the docs bar, the header and the landing heroes | No search of ours is modal. `/` focuses the field. On an assembled site `Ctrl+K` and the 404 page's search button hand off to the elastic.co masthead's site search; elsewhere they focus the field. Isolated builds query the Pagefind index and assembled builds query the search API. Results are drawn from a template, and highlights are built from text nodes |
| Page feedback | `page-feedback` | The server renders the whole widget, hidden. Script reveals it, keeps a draft in `sessionStorage` and sends the same payload as before |
| Version and section pickers | `version-dropdown` | A link menu: a button that opens a popover of plain links |
| Vector sizing calculator | `vector-sizing-calculator` | The server renders the whole form, hidden, with native inputs, `datalist` presets and a `details` for advanced settings. `Assets/ds/vector-sizing.ts` reveals it and reuses the existing calculation modules for the arithmetic |
| Ask AI | The React assistant | A button and a native `dialog` side panel. `Assets/ds/ask-ai.ts` streams the answer from the same endpoint as before and renders it as sanitized Markdown. Shown on assembler and Codex pages. Suggestions come from the existing assistant configuration, the conversation is kept in session storage, rate limits are explained, answers list their references, and thumbs feedback is sent to the existing endpoint |
| Overlays | EUI tooltips, toasts and flyouts | `Tooltip` marks a word with `data-tooltip`, which the site's one tooltip script shows. `Toast` and `Flyout` reveal their dismiss and open buttons from script. `Flyout` and Ask AI are docked, non-modal panels. `Banner`, `Skeleton` and `EmptyState` are plain markup |
| Section bar | The secondary navigation | A server-rendered docs bar. The elastic.co header on assembled sites is still loaded by script from elastic.co |

The server renders each of these without the legacy custom elements, so a flag-on page loads no EUI components.

Every menu, in both layouts, is a `button[popovertarget]` that opens a `[popover]`. The browser draws it in the top layer and closes it on Escape and a click outside. `Assets/floating.ts` places it beside its button with Floating UI, flips and shifts it to stay on screen, and closes it on a page swap or after a link in it is chosen. `data-placement` picks the side, `data-anchor` names another anchor, and `data-hover` also opens the menu while a mouse rests on it. A menu rendered more than once on a page takes its id from its model.

## Layers

The design system declares its cascade layers under a `ds` namespace so they never merge with other stylesheets' layers. The order lives in `Assets/ds-layers.css`, which must load before `ds.css`:

```css
@layer theme, base, components, ds.tokens, ds.theme, ds.reset, ds.base, ds.components, ds.patterns, ds.pages, ds.utilities, utilities;
```

Later layers win over earlier ones, so a theme in `ds.theme` overrides tokens without `!important`.
The order also names the `theme`, `base`, `components` and `utilities` layers that Tailwind used, so a stylesheet written for them still sorts around the design system.

## Themes

The look is a **family** (`data-family`: `labs`, `bold` or `calm`) and a mode (`data-theme`). Labs, after the Observability Labs pages, is the default; Bold is the original Bold Minimal look; Calm is a quiet reading look after docs.docker.com. `bold-minimal.css` declares every role, and `labs.css` and `calm.css` declare the same roles again under `[data-family]`, so a component never knows which family it is in. A test checks that each family redeclares the core roles for light, dark and true black. A theme can also set `--radius-*`, the shadow tokens and `--label-transform`, which sets whether eyebrow labels are upper case.

The default theme, Bold Minimal, writes each colour role once, with the light and dark values side by side: `var(--ds-l, light) var(--ds-d, dark)`.
`--ds-l` and `--ds-d` are a toggle pair. The one for the active mode is `initial` and the other is empty, so only the active value survives. This is what the native `light-dark()` does, written out so it works in browsers that predate it.
The mode follows the system.
Setting `data-theme="light"` or `data-theme="dark"` on any element, usually `<html>`, pins the mode for that element and its descendants.
The theme declares the roles again on every `[data-theme]` element, so a dark section can sit on a light page.
There are three themes: `light`, `dark` and `black`, a true black for OLED screens. `data-contrast="more"` pushes text and borders further from their surfaces, and `data-motion="reduce"` calms large movement.
The theme switch, in the second navigation bar and in the style guide header, picks light or dark directly and keeps style, theme, contrast and motion, each with a "match system" choice, in a menu.
The choices persist in `localStorage` under `docs-family`, `docs-theme`, `docs-contrast` and `docs-motion`, and a script in `<head>` applies them before first paint.
Without JavaScript the page follows the system settings.

### The injected elastic.co header

On assembler builds the masthead is injected by `elastic-nav.js`. It has a dark mode of its own, keyed on `data-theme="dark"`, that turns its text light but leaves its bars and menus white, and it does not know `black`. In dark and true black only, `ds/elastic-nav.ts` marks `#elastic-nav` as dark, and `ds/patterns/elastic-nav.css` paints its bars, menus and links from the page's roles. Colours only: no font, size or spacing changes, and in light themes the masthead is exactly what elastic.co ships. That file is unlayered because the masthead's own CSS is, and it uses `!important` in the one place the masthead does. The masthead's class names are hashed, so the rules use tags, `data-state` and `data-component`; check them against the live header when elastic.co changes it. The style guide's *Assembler documentation page* preview loads the real script, so it is the page to check against.

### Checking every state

`/style-guide/states` links every page and state. `?family=`, `?theme=` and `?open=drawer|theme-menu` on any style guide address pin the look and show a control open. With a site up (`FEATURE_NAVIGATION_PREVIEW=true docs-builder serve`), `OVERFLOW_BASE_URL=http://localhost:3000 npm run visual:overflow` loads every preview and a set of real pages in every family and mode and fails when anything leaves the window or its column. `OVERFLOW_FULL=1` runs the whole width and mode matrix, and `OVERFLOW_SHOTS=1` saves screenshots to `.artifacts/visual/themes/`.

To write your own theme, load a stylesheet after `ds.css` that overrides roles. A theme that doesn't need a dark mode can write plain values:

```css
@layer ds.theme {
    :root {
        --color-accent: oklch(55% 0.2 300);
        --radius-md: 0;
        --shadow-slab: none;
    }
}
```

The design-system stylesheets target Chrome and Edge 111, Firefox 113 and Safari 16.2 or later.
The bundle sets this floor in the `ds-css` and `ds-guide-css` targets in `package.json`.
The floor is set by `color-mix()`, which has no fallback.
`:has()` and container queries enhance the page where the browser has them and fall back to a simpler layout where it doesn't.
Menus need the Popover API, which Safari has from version 17. Without it a menu stays closed, the link menu shows its links inline, and the applies-to panel shows while its badge has focus.

## Heroes, backgrounds and the call to action

A `hero-block` carries a variant class (`spotlight`, `mesh`, `grain`, `dusk`, `halftone`, `blueprint`, `paper`, `split`, `stripe` or `compact`) and its own dark colour scope, so what sits in it reads on it.
Each variant has a dimmed counterpart in dark and in true black. The style guide's Hero variants page shows all of them.

Sections get a background from a `band` modifier: `soft`, `tint`, `dots`, `grid`, `hatch`, `halftone`, `wash`, `wash-a`, `wash-b`, `wash-c`, `ink`, `blue`, `lagoon`, `dusk`, `aurora`, `plain` or `edge-diag`.
Landing pages alternate these instead of leaving sections white. The Backgrounds page lists them, and `cta-band` closes a page with a gradient, a title and one or two actions.

The teal `btn--cta` button is for heroes and bands only, once per hero. A second action in a hero is a secondary button.
The version picker, when a page has one, sits at the top of the left navigation.

## Code blocks

After the client-side highlighter runs, each line of a code block is wrapped in a `code-block__line` element.
Closing and reopening any token that spans lines keeps the text, and so the copy button, unchanged.
A block of six or more lines gets a numbered gutter, a one-line shell block gets a `$` prompt, and a `diff` block tints its added and removed lines.

## Motion

Motion confirms a change and never decorates.
Under `prefers-reduced-motion: reduce`, small colour, focus, and fade feedback stays.
Large movement, springs, staggered entrances, shimmer, and flashing colour go away.
Components declare their large movement inside `@media (prefers-reduced-motion: no-preference)`.

## JavaScript

Pages are complete HTML without JavaScript.
Enhancements live in `Assets/ds.ts` and its modules, and they bind to `data-*` attributes and ARIA state, never to styling classes.
A theme can therefore change class-based CSS freely without breaking behaviour.

## Visual regression checks

The visual runner in `src/Elastic.Documentation.Site/visual/` is a Playwright suite.
It serves `docs-builder serve` and `assembler serve` on fixed local ports, and compares full-page screenshots and server-rendered HTML for a set of pages against saved baselines.
Each run starts the servers with all `FEATURE_*` variables removed, and it refuses to run the assembler site when `config/assembler.yml` enables `NAVIGATION_PREVIEW` for `dev`.
A passing run therefore shows that a branch with the flag off renders the same as the baselines.

The baselines are the flag-off output of `main`.
They are written to `visual/__snapshots__/`, which Git ignores, and they depend on your operating system.

```bash
npm run visual:seed    # build origin/main in a temporary worktree and save what it renders as the baselines
npm run visual:check   # build the assembler site from this branch and compare it with the baselines
```

`visual:check` serves the isolated site's `docs/` from the commit that was seeded, so a docs change in your branch isn't mistaken for a rendering change.
`visual:seed` accepts `--ref <ref>` to seed from another ref, and a list of hosts, for example `npm run visual:seed -- isolated`.
The seed removes its temporary worktree when it finishes, and refuses to run when the snapshot folder isn't ignored by Git.
To compare against a server you already started, set `VISUAL_REUSE=1`.

The Codex site is not part of the default run, because Codex content can be private and its baselines must not leave your machine.
To include it, set `VISUAL_CODEX_CONFIG` to a Codex config you can clone, and `VISUAL_CODEX_PAGES` to the paths to compare, separated by commas.
