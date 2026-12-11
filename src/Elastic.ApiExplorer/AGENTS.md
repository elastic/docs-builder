# Elastic.ApiExplorer

Renders API reference documentation (landing, authentication, servers, operation, and schema type pages) from OpenAPI
specifications, using Microsoft.OpenAPI's normalized object model as input and RazorSlices for HTML.

## Structure

Vertical slices (one folder per page feature) over MVVM-named horizontal layers:

```
OpenApiGenerator.cs      Entry point: reads specs, builds navigation, renders every page to disk.
_Layout.cshtml           Razor conventions — stay at the project root.
_ViewImports.cshtml

Model/                   The semantic layer over Microsoft.OpenAPI. Spec loading (OpenApiReader),
                         Elastic x-* extension parsing (OpenApiExtensionReader; x-state → applies_to in
                         XStateApplicability, shared by pages and the search export), schema
                         interpretation ($ref resolution, allOf flattening, type classification:
                         SchemaAnalyzer, TypeInfo, SchemaHelpers). No HTML, no URLs, no views.
Infrastructure/          Shared rendering plumbing every page needs: ApiRenderContext, ApiViewModel
                         (base layout view model), ApiMarkdown, ApiUrlBuilder (all URL monikers),
                         IApiModel ("model renders itself" contract), availability badges,
                         SectionHeader/ApiCodeBlockModel partial models.
Navigation/              Navigation tree assembly (ApiNavigationBuilder) and nav helpers.

Components/              Reusable View+ViewModel widgets embedded by more than one page.
  PropertyTree/          The collapsible property listing: ApiProperty view-model tree,
                         ApiPropertyTreeBuilder (maps Model → view models), TypeAnnotation.
    _Partials/           Its templates: _PropertyItem, _PropertyList, _UnionOptions, _SchemaType.

Landing/                 Slice: product landing, tag landing and intro/outro markdown pages.
Structural/              Slice: Bump.sh-compatible /authentication and /servers pages (generated for old links, hidden from nav).
Operations/              Slice: operation pages (ApiOperation/ApiEndpoint, page model, view).
Types/                   Slice: schema type pages under /api/{product}/types/.

_Partials/               Cross-slice partials only: _SectionHeader, _ApiCodeBlock;
                         Layout/_ApiToc. View-only — partial models live in Infrastructure/.

Export/                  OpenApiDocumentExporter: search-index export, independent of page rendering.
```

## Page layout

Every page the layout renders has the same two columns inside `#api-content-grid`: the article and a right rail
(`.api-page-grid` in `api-docs.css`). The layout puts Copy page at the top of the rail; a view adds the rest by
overriding `ExecuteSectionAsync` for `ApiPageSections.Rail`. Only add what helps someone use the API: examples on
operations, server URLs, license on the spec landing, the external docs link on groups, and
"On this page" on structural pages. Schema pages leave the rail empty on purpose. Below 1024px the rail's content stacks under the article and
Copy page moves up beside the menu button. The spec download lives in the Copy page menu, not in the rail.

## Rules

**MVVM mapping.** Each slice is a mini-MVVM stack: a model record (`ApiOperation`, `ApiSchema`,
`ApiTag`) that wraps and exposes the raw Microsoft.OpenAPI object, a page model built in
`RenderAsync` *before* the slice runs, and a view. `Model/` is the shared model semantics,
`Infrastructure/` the shared services, `Components/` shared View+ViewModel widgets.

**Layering.** `Model/` and `Infrastructure/` never reference components or slices.
`Components/*` may use both layers but no slice. Slices may use everything. Never backwards.

**Precompute decisions.** View models own *structure and decisions*: anything requiring $ref resolution,
classification, recursion detection, URL building or markdown rendering is precomputed at build time. The
property tree (`ApiProperty`) is format-neutral and carries no OpenAPI object: `ApiPropertyTreeBuilder` builds it
from OpenAPI, and the `{schema}` directive in `Elastic.Markdown` builds it from Arrow schemas, so both share the
views and styles.

**Views only iterate and print.** No `@{ }` decision blocks, no walking
`schema.Properties/OneOf/Items`, no JsonNode parsing, no StringBuilder HTML in `.cshtml`.
`@switch`/`@if` on precomputed view-model fields is fine.

**Partials.** `_Partials/` folders are strictly view-only. A partial used by a single slice lives in
that slice's `_Partials/`; only genuinely cross-slice partials live in the root `_Partials/`.

## Where do I put X?

| Change | Location |
|---|---|
| New page type | New slice folder: model record + nav item + page model + view |
| New `x-*` extension | `Model/OpenApiExtensionReader.cs` |
| Schema interpretation ($ref, allOf, type classification) | `Model/SchemaAnalyzer.cs` / `TypeInfo` |
| How property rows display (badges, collapse, unions) | `Components/PropertyTree/` |
| New shared widget used by 2+ pages | New folder under `Components/` |
| URL/moniker scheme | `Infrastructure/ApiUrlBuilder.cs` |
| Navigation tree shape | `Navigation/ApiNavigationBuilder.cs` |
| Search export | `Export/` |

## Testing

`tests/Elastic.ApiExplorer.Tests` exercises the view-model builders against a hand-written fixture
spec (`TestData/api-explorer-fixture.json`) covering unions, `X | X[]` simple unions, dictionaries,
recursion, enums, allOf and the Elastic `x-*` extensions; `ApiExplorerFixture` loads the spec and
builds its navigation tree once per test class.

During the MVVM refactor a byte-for-byte HTML snapshot harness guarded every change (render fixture
pages through the production path, diff against checked-in reference HTML). It was removed once the
refactor landed to avoid freezing the current markup; if you undertake another must-not-change-output
refactor, resurrect that approach first.
