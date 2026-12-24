---
navigation_title: Configuration reference
---
# Changelog configuration reference

The changelog configuration file contains settings to make the creation of changelog files and bundles more consistent and repeatable.  
By default, it's named `docs/changelog.yml`.

For the most up-to-date changelog configuration options and examples, refer to [changelog.example.yml](https://github.com/elastic/docs-builder/blob/main/config/changelog.example.yml).

These are the main configuration sections:

:::{table}
:widths: description

| Section                   | Purpose                                                                           |
| ------------------------- | --------------------------------------------------------------------------------- |
| [bundle](#bundle)         | Sets directory paths, GitHub defaults, and named profiles for bundling.           |
| [extract](#extract)       | Configures automatic extraction of release notes and issues from PR descriptions. |
| [filename](#filename)     | Controls how `changelog add` names generated files.                               |
| [lifecycles](#lifecycles) | Specifies allowed lifecycle values.                                               |
| [pivot](#pivot)           | Maps GitHub labels to changelog types, areas, and products.                       |
| [products](#products)     | Defines available products and defaults.                                          |
| [rules](#rules)           | Filters which PRs create changelogs and which changelogs appear in bundles.       |

:::

## Bundle

Configures directory paths, GitHub repository defaults, and named profiles for bundle operations.
These settings are separate from `rules.bundle` filtering.

Refer to:

- [Basic bundle settings](#bundle-basic)
- [Bundle descriptions](#bundle-descriptions)
- [Bundle profiles](#bundle-profiles)

### Basic settings [bundle-basic]

Controls bundle-level behavior.
These settings are relevant to one or all of the `changelog bundle`, `release adhoc`, and `changelog remove` commands.

:::{table}
:widths: description

| Setting                   | Description |
| ------------------------- | ----------- |
| `bundle.branch`           | Branch whose CDN changelog pool (`changelog/{org}/{repo}/{branch}/...`) entries are sourced from when bundling (default: `main`). Refer to [Entry sourcing](#bundle-entry-sourcing). |
| `bundle.directory`        | Input directory containing changelog YAML files (default: `docs/changelog`). |
| `bundle.backports.labels` | Exact label names that mark a pull request as a backport, for example `[backport]`. Backports are traced without this setting when their title says `backport` or ends with the original's `(#N)`. The labels add support for backports whose title gives no hint. A traced pull request is replaced by the original pull request it was backported from, so the entry and the links come from the original. Not a pattern: `backport*` would also match opt-out labels such as `backport-skip`. |
| `bundle.link_allow_repos` | No longer read by `changelog bundle`. Remove it from `changelog.yml`. Links in published bundles are scrubbed by the changelog scrubber Lambda, which builds its allowlist from the public repositories in `assembler.yml`. The loader still rejects an entry that is not exactly `owner/repo`. |
| `bundle.output_directory` | Output directory for bundled files (default: `docs/releases`). Conventional `{repo}-{product}-{version}.yaml` names are written to a `{product}/` folder here, for example `docs/releases/elasticsearch/`, in profile mode (unless the profile sets `output_directory`) and in option mode when `--output` is omitted. This matches the `bundle/{product}/` layout on the CDN. Passing `--output` as a directory, or setting a profile `output_directory`, writes that same file name in the directory you specify instead, with no `{product}/` folder. When `bundle.output_directory` is not set, the `{product}/` folder is created under `bundle.directory`. |
| `bundle.owner`            | Deprecated for bundle file names, where the owner is derived automatically. Still read for CDN entry sourcing: it is the org segment of the changelog-entry keys (`changelog/{org}/{repo}/{branch}/...`) and defaults to `elastic` when unset. Keep it when your organization is not `elastic`. |
| `bundle.release_dates`    | When `true`, bundles include a `release-date` field (default: true). |
| `bundle.repo`             | Deprecated for bundle file names: the `{repo}` segment of `{repo}-{product}-{version}.yaml` is derived from `GITHUB_REPOSITORY` or the git `origin`, and a `bundle.repo` that differs from the repository the command runs in is a hard error. Still read for CDN entry sourcing and for `products[].repo`, which `{changelog}` uses to resolve bare PR and issue numbers: `changelog bundle` has no git fallback there, so without `bundle.repo` or `--repo` an option-mode bundle built from PR lists or reports reads local entries instead of the CDN pool. Keep it until entry sourcing derives the repository too. |
| `bundle.use_local_changelogs` | When `true`, always source entries from the local folder and never from the CDN (default: `false`). Refer to [Entry sourcing](#bundle-entry-sourcing). |

:::

:::{note}
`bundle.link_allow_repos` is no longer read. Remove it from `changelog.yml`. Links in published bundles are scrubbed by the changelog scrubber Lambda from the `assembler.yml` allowlist, not at bundle time.
:::

### Entry sourcing [bundle-entry-sourcing]

`changelog bundle` reads the individual changelog entries it aggregates either from the local folder or from the public CDN. Entries are stored on the CDN per **authoring org/repo/branch** (`changelog/{org}/{repo}/{branch}/...`), not per product, so CDN sourcing keys off the resolvable authoring org/repo/branch rather than the bundle's target products.

The authoring repo is resolved from `--repo` > `bundle.repo` in `changelog.yml`. There is no git fallback for entry sourcing: without both, entries are read locally. The owner is resolved from `--owner` > `bundle.owner` (default `elastic`), and the branch from `--branch` > `bundle.branch` (default `main`).

Sourcing is decided per run:

- **Local folder.** Used when `bundle.use_local_changelogs: true`, when `--force-local` is passed, when `--directory` is passed, or when the authoring repo cannot be resolved. The folder must contain the changelog files.
- **CDN (default when a repo resolves).** Used when the authoring repo resolves, local sourcing is not forced, and a CDN base URL is configured (`DOCS_BUILDER_CHANGELOG_CDN`, defaulting to the public distribution). PR filters (`--prs`, `--report`, `--release-version`) probe one `{pr}.yaml` key per PR number in `changelog/{org}/{repo}/{branch}/`; a 404 means no entry for that PR. These filters do not enumerate the pool, so `--all`, `--input-products`, and `--issues` are not supported when sourcing from the CDN; pass `--force-local` or `--directory` for those. Path-list / `--files` and `release amend --add` / `--remove` GET each requested file by name from that same org/repo/branch pool, so the listed paths do not need to exist locally.

Use `--force-local` for uncommon ad hoc runs that need the local folder without editing `changelog.yml` — including path-list / `--files` runs and `release amend --add` / `--remove` that should read freshly authored files from disk instead of the CDN.

Because entries are org/repo/branch-scoped, one repository can produce a bundle for a shared product (for example, `cloud-serverless`) while sourcing its own entries from `changelog/{org}/{repo}/{branch}/`, without that product appearing in the repository's `docset.yml`. The `{changelog}` directive's `:cdn:` mode still consumes product-scoped *bundles*, so a repository that also renders its own release notes declares each product under `release_notes` as before.

### Bundle descriptions [bundle-descriptions]

You can add introductory text to bundles using the `description` field. This text appears at the top of rendered changelogs, after the release heading but before the entry sections.

When using profiles, you can provide this information in:

- `bundle.description`: Default description for all profiles
- `bundle.profiles.<name>.description`: Profile-specific description (overrides the default)

Bundle descriptions support these `{version}`, `{lifecycle}`, `{owner}`, and `{repo}` substitution variables.
When using `{version}` or `{lifecycle}`, you must provide the necessary version argument in the command (for example, `bundle profile 9.2.0`) or set `product` (or the deprecated `output_products`) on the profile.

For complex descriptions with multiple paragraphs, lists, and links, use YAML literal block scalars with the `|` (pipe) syntax:

```yaml
bundle:
  description: |
    This release includes significant improvements:
    
    - Enhanced performance
    - Bug fixes and stability improvements
    - New features for better user experience
    
    For security updates, go to [security announcements](https://example.com/docs).
    
    Download the release binaries: https://github.com/{owner}/{repo}/releases/tag/v{version}
```

The `|` (pipe) preserves line breaks and is ideal for Markdown-formatted text. Avoid using `>` (greater than) for descriptions as it folds line breaks into spaces, making lists and paragraphs difficult to format correctly.

Generated bundle YAML from `changelog bundle` and `release amend` writes multiline `description` values as `|` literals.

To change the intro of an already-created bundle without re-running `changelog bundle`, use [](/cli/release/amend.md) with `--description` or `--description-file`.

### Bundle profiles [bundle-profiles]

Named profiles enable you to run commands repeatedly with consistent options.
They work with both `changelog bundle` and `changelog remove` commands.

These settings are located in the `bundle.profiles.<name>` section of the configuration file:

`description`
:   Overrides the global [bundle.description](#bundle-descriptions).

`hide_features`
:   Feature IDs to mark as hidden in the bundle.
:   When the bundle is rendered, entries with matching `feature-id` values are commented out.

`output`
:   Deprecated. Bundle output names are derived by convention as `{repo}-{product}-{version}.yaml` from the authoring repository (`--repo`, then the profile's `repo`, then `bundle.repo`, then the git `origin`), the profile's primary output product (`product`, or the first product in the deprecated `output_products` or in `products`), and the version argument. If no repository can be resolved, the command warns and falls back to `{product}-{version}.yaml`. Setting `output` on a profile emits a warning at config load; the value is ignored. Remove the field.
:   When no primary product or version resolves (for example, a promotion-report invocation without a version argument), the output path falls back in order to: the profile's [`output_directory`](#bundle-profiles) (if set), then `bundle.output_directory/changelog-bundle.yaml` (if `bundle.output_directory` is configured), then `changelog-bundle.yaml` in the input directory.
:   No two profiles in the same configuration may share a primary output product — they would resolve to the same `{repo}-{product}-{version}.yaml` target for any given version, which is also a hard error.

`output_directory`
:   Deprecated. Omit it: the bundle is written to the `{product}/` folder under [`bundle.output_directory`](#bundle-basic), for example `docs/releases/cloud-serverless/`. Setting it emits a warning at config load. Remove the field.
:   When set, the value is still used as written (repo-relative), the same way option-mode `--output` does when it is a directory: the conventional `{repo}-{product}-{version}.yaml` name is written in the folder you specify, with no `{product}/` subfolder. A `.yml` or `.yaml` file path is a hard error.

`output_products`
:   Deprecated. Use `product: <id>` instead. Setting `output_products` emits a warning at config load; the value is still applied.
:   The bundle's `products` metadata, which affects the bundle rules that are applied and the product and version titles that ultimately appear in documentation.
:   Supports `{version}` and `{lifecycle}` placeholders.
:   When not set, the products array is derived from the individual changelog files matched by the filter. This often produces multiple product entries (one per unique product/target/lifecycle combination across all matched files), which may not reflect a single clean release identity.
:   When set, the products array in the bundle is exactly the value you specify, replacing anything that would be derived from the matched changelogs. Use this to publish a single, authoritative product entry with a specific version and lifecycle.
:   The `{lifecycle}` placeholder is substituted at runtime with the lifecycle inferred from the version argument. Refer to [](/cli/changelog/bundle.md#lifecycle-inference).
:   If you omit lifecycle from the pattern (for example, `"elasticsearch {version}"`), the lifecycle field is omitted from the products array entirely.
:   Example: `"elasticsearch {version} {lifecycle}"` or `"elasticsearch {version} ga"` to hardcode GA regardless of tag. The same omit, derive, and hardcode patterns apply to date-based targets (for example, `"cloud-serverless {version}"`, `"cloud-serverless {version} {lifecycle}"`, or `"cloud-serverless {version} preview"` for exceptional non-GA date releases).
:   Refer to [](/cli/changelog/bundle.md#product-format).

`owner`
:   Deprecated. The owner is derived automatically; remove it from the profile. When set, overrides [bundle.owner](#bundle-basic).

`product`
:   The product ID this profile bundles for, validated against `products.yml`. Replaces `output_products`.
:   The bundle's `products` metadata becomes this product with the version argument and the lifecycle inferred from it (refer to [](/cli/changelog/bundle.md#lifecycle-inference)). The bundle is written to the `{product}/` folder under [`bundle.output_directory`](#bundle-basic).
:   When `products` is not set, the input filter is derived as `"<product> {version} {lifecycle}"`, for `changelog bundle` and for `changelog remove` alike. A product-only profile therefore removes the matching files when you run `changelog remove` with it.
:   Example: `product: cloud-serverless`

`products`
:   Derive the list of changelogs by matching their `products` values (equivalent to the `--input-products` command option).
:   Not used when the source of truth for the release is a promotion report or URL list file; in those cases this setting is ignored.
:   Supports `{version}` and `{lifecycle}` placeholders that are substituted at runtime.
:   The value `"* * *"` is equivalent to the `--all` command option.
:   Example: `"elasticsearch {version} {lifecycle}"`
:   Refer to [](/cli/changelog/bundle.md#product-format).

`release_dates`
:   Overrides [bundle.release_dates](#bundle-basic).

`repo`
:   Deprecated. The repository is derived from `GITHUB_REPOSITORY` or the git `origin` when omitted; remove it from the profile. When set, overrides [bundle.repo](#bundle-basic).
:   Also the `{repo}` segment of the conventional bundle file name and the `products[].repo` value in the bundle YAML.
:   This is the GitHub repository you ran the command in, not `products.yml` `repository:`.

`source`
:   Removed. `source: github_release` emits a deprecation warning at config load, and `changelog bundle` stops with an error when it runs a profile that sets it. Remove the field.
:   To bundle the pull requests of a GitHub release, use [`release adhoc`](/cli/release/adhoc.md). The runtime error also names `bundle.releases.github`, a map of release tag globs to profile names that the loader validates against `bundle.profiles`.

Example profile configuration:

```yaml
bundle:
  output_directory: docs/releases
  profiles:
    elasticsearch-release:
      product: elasticsearch
    serverless-release:
      product: cloud-serverless
```

Example profile usage:

```bash
docs-builder changelog bundle elasticsearch-release 9.2.0
docs-builder changelog remove elasticsearch-release 9.2.0
```

Each profile produces its own bundle, named `{repo}-{product}-{version}.yaml` from the profile's primary product: `product`, or the first product of the deprecated `output_products` or `products` pattern. Two profiles with the same primary product would write the same file and overwrite each other, so the configuration is invalid and every command that reads it fails with an error that names the profiles. A profile's `output_directory`, and `bundle.output_directory`, that ends in `.yml` or `.yaml` is also an error: it must be a folder, because the file name comes from the convention.

## Extract [extract]

Controls how the `changelog add` command extracts information from PR descriptions and titles.

:::{table}
:widths: description


| Setting                      | Description                                                         |
| ---------------------------- | ------------------------------------------------------------------- |
| `extract.issues`             | Auto-extract linked issues/PRs from descriptions (default: `true`). |
| `extract.release_notes`      | Auto-extract descriptions from GitHub (default: `true`). |
| `extract.strip_title_prefix` | Remove square-bracket prefixes and conventional-commit prefixes (such as `fix:` or `feat(scope):`) from PR titles, strip a single hyphen separator or colon after a bracket prefix when it is followed by whitespace, and capitalize the first letter of the result (default: `false`). |

When `extract.issues` is `true`, the system looks for patterns like "Fixes #123" in PR bodies (when you're creating changelogs from PRs) or "Fixed by #123" in issue bodies (when you're creating changelogs from issues).

When `extract.release_notes` is `true`, the system looks for content like this in the PR or issue description:

- `Release Notes: ...`
- `Release-Notes: ...`
- `release notes: ...`
- `Release Note: ...`
- `Release Notes - ...`
- `## Release Note` (as a markdown header)

The extracted release note text is used in the changelog `description`.

When `extract.strip_title_prefix` is `true`:

- Conventional-commit prefixes (`feat`, `fix`, `docs`, `chore`, `refactor`, `perf`, `test`, `style`, `build`, `ci`, `revert`, with an optional scope and `!`) are removed only when text follows them. For example, `fix(apm): apply filter` becomes `Apply filter`.
- The first letter is capitalized unless the first word looks like code (it contains digits, underscores, dots, backticks, or inner capitals).
- The separator hyphen is removed only when at least one bracket prefix was stripped; PR titles that intentionally start with `-` followed by whitespace and have no bracket prefix are left unchanged.
- Titles that still begin with `-`, `*`, `+`, an en dash (U+2013), or an em dash (U+2014) are surrounded in quotes so they're not parsed as list markers.
- The title cleanup only occurs when the title is derived from GitHub. If you specify `--title` explicitly, that title is used as-is without any prefix stripping.

## Filename [filename]

Controls how the `changelog add` command generates changelog file names.

:::{table}
:widths: description

| Value          | Description                                   |
| -------------- | --------------------------------------------- |
| `pr` (default) | Use the PR number (for example, `12345.yaml`) |

:::

`pr` is the only supported value. `timestamp` and `issue` are no longer supported: the configuration fails to load with either value. Changelog entries are keyed by PR number. For items with no PR, use [`release note`](/cli/release/note.md).

## Lifecycles [lifecycles]

Specifies the allowed lifecycle values for your changelogs.

:::{table}
:widths: description

| Value          | Description                       |
| -------------- | --------------------------------- |
| `preview`      | Tech previews are time-boxed evaluations to help us gather early feedback from customers on key upcoming features. |
| `beta`         | Beta features are no longer supported but some products might have beta releases. |
| `ga`           | General availability features are stable, scalable, and production-ready. |
| `experimental` | The experimental phase exists to enable rapid iteration on new features. |

:::

:::{note}
The full list of possible values is defined in [Lifecycle.cs](https://github.com/elastic/docs-builder/blob/main/src/Elastic.Documentation/Lifecycle.cs).
:::

You can specify lifecycles as a comma-separated string (`"preview, beta, ga"`) or as a YAML list.

## Pivot [pivot]

Specifies the allowed area, type, and subtype values for your changelogs.
Also controls how the `changelog add` command maps GitHub labels to various changelog fields.

:::{table}
:widths: description

| Setting           | Description                                |
| ----------------- | ------------------------------------------ |
| `pivot.areas`     | Lists the valid area values. Optionally maps area names to GitHub labels (for example, `"Search Relevance": ":Search Relevance/Search"`). |
| `pivot.features`  | Maps `feature-id` values to GitHub labels. When a PR or issue has a matching label, `changelog add` sets `feature-id` unless you pass `--feature-id`. If there are multiple feature labels, the first match is used and a warning is emitted. |
| `pivot.highlight` | Defines labels that set the `highlight` flag on changelogs. |
| `pivot.products`  | Maps product IDs (and optionally version and lifecycle) to GitHub labels. |
| `pivot.required`  | Lists the pivots, besides the type, that every pull request must set a label for: `areas`, `products`, or both. Refer to [Required pivots](#pivot-required). |
| `pivot.types`     | Lists the valid type values (at a minimum, `feature`, `bug-fix`, and `breaking-change`). Optionally maps types to GitHub labels (for example, `bug-fix: ">bug"`). You can also optionally define breaking change subtypes. |

:::

:::{note}
Type and subtype values must match the available values defined in [ChangelogEntryType.cs](https://github.com/elastic/docs-builder/blob/main/src/Elastic.Documentation/ReleaseNotes/ChangelogEntryType.cs) and [ChangelogEntrySubtype.cs](https://github.com/elastic/docs-builder/blob/main/src/Elastic.Documentation/ReleaseNotes/ChangelogEntrySubtype.cs).
:::

The following example demonstrates some GitHub label mappings in the `pivot` section of the changelog configuration file:
```yaml
pivot:
  types:
    # Example mappings - customize based on your label naming conventions
    breaking-change:
      labels: ">breaking, >bc"
    bug-fix: ">bug"
    enhancement: ">enhancement"
  areas:
    # Example mappings - customize based on your label naming conventions
    Autoscaling: ":Distributed Coordination/Autoscaling"
    "ES|QL": ":Search Relevance/ES|QL"
  products:
    'elasticsearch':
      - ":product/elasticsearch"
    'cloud-serverless':
      - ":product/serverless"
  features:
    'feature:new-search-api':
      - "feature-flag:new-search-api"
      - ":Feature/NewSearchApi"
```

A label maps to one type, one product and one feature. When the same label is listed under two keys of `pivot.types`, `pivot.products` or `pivot.features`, the loader uses the last mapping, and the configuration check warns and names the label, the section and the keys. To map one label to several areas, list it under each area in `pivot.areas`; that is not reported.

## Products [products]

Specifies the allowed product values, the default products, and the products that a label-derived product implies.

:::{note}
The product values must exist in [products.yml](https://github.com/elastic/docs-builder/blob/main/config/products.yml). All products in the catalog are valid for changelogs, including those that have `public-reference` disabled.
:::

:::{important}
An invalid `products` block fails the configuration load, so every changelog command that reads `changelog.yml` stops with the error and none falls back to the default configuration. This covers a `products.default` entry without a `product`, and a product ID in `products.available`, `products.default`, or `products.implies` that is not in `products.yml`. A repository without a `changelog.yml` still uses the defaults.
:::

:::{table}
:widths: description

| Setting              | Description                                                                                           |
| -------------------- | ----------------------------------------------------------------------------------------------------- |
| `products.available` | List of allowed product IDs. Empty list or omitted means all products from `products.yml` are allowed |
| `products.default`   | List of default products when `--products` is not specified and no label maps to a product.          |
| `products.implies`   | Products that a label-derived product implies, keyed by product ID. Optional.                         |

:::

Example:

```yaml
products:
  available: ["elasticsearch", "cloud-serverless"]
  default:
    - product: elasticsearch
      lifecycle: ga
```

### Required pivots [pivot-required]

Every pull request needs a type label. Set `pivot.required` to also require an area label, a product label, or both:

```yaml
pivot:
  required: [areas, products]
  areas:
    Search: ":Search"
  products:
    'elasticsearch':
      - ":stack/elasticsearch"
    'kibana':
      - ":stack/kibana"
```

When a listed pivot has no matching label on a pull request, `changelog validate` fails the check, and the sticky pull request comment lists the labels to add. The comment names every missing pivot, so one comment covers the type, product, and area labels. `changelog add` with `--prs` or `--issues` and bundles built from a git range report the same error.

- `areas` and `products` each need labels in `pivot.areas` or `pivot.products`. Otherwise the configuration is invalid, because no pull request could satisfy it.
- Listing `types` is allowed and changes nothing.
- For `changelog add`, passing `--areas` or `--products` satisfies the requirement.
- A required product label also applies when `products.default` is set or `pivot.products` maps a single product. The defaults and the single-product shortcut do not replace the label.
- Without `products` in `pivot.required`, a product label is required only when `pivot.products` maps two or more distinct products and `products.default` is not set. That rule is unchanged.
- Skip labels from `rules.create` still exclude a pull request from the checks.

### Product resolution order [products-resolution]

`changelog add`, the PR evaluation, and bundles built from a git range resolve the products of an entry in the same order:

1. The `--products` option, when given. An explicit list is taken as given: `products.implies` does not apply to it.
2. The products that the labels map to in `pivot.products`, plus the products that `products.implies` lists for each of them.
3. `products.default`, with its lifecycle. This step does not apply when `pivot.required` lists `products`.
4. Without a default, when `pivot.products` maps two or more distinct products: an error that names the pull request or issue and lists the labels to add. Otherwise, for `changelog add`, the product inferred from the repository name; for a git range bundle, the profile's output products.

When `pivot.required` lists `products`, a pull request without a product label is always an error, so steps 3 and 4 never apply. A team that wants every pull request to name its product can set `pivot.required` or omit `products.default`.

### Implied products [products-implies]

A label in `pivot.products` maps to one product. With `products.implies`, an entry that gets a product from a label also gets the products listed for it. Use it when a label names a solution rather than a deployment target, so the entry still reaches the release notes of the products it ships in.

```yaml
products:
  default:
    - product: kibana
    - product: cloud-serverless
  implies:
    observability: [kibana, cloud-serverless]
    security: [kibana, cloud-serverless]

pivot:
  products:
    observability: ['Team:obs-ux-logs']
    security: ['Team:SecuritySolution']
```

With this configuration, a pull request labelled `Team:obs-ux-logs` gets the products `observability`, `kibana`, and `cloud-serverless`. A pull request with no product label gets the defaults. An implied product carries the product ID only, and `implies` applies one level: a product that `observability` implies does not imply further products. `implies` applies to label-derived products only, not to `--products`, `products.default`, or checked-in entries.

Per-product `rules.create` blockers see the implied products. A blocker for `cloud-serverless` applies to every pull request whose label maps to a product that implies `cloud-serverless`.

The loader warns about an `implies` key that no `pivot.products` label maps to, because it never applies.

## Rules

Provides two key ways to customize the changelog workflow:

- `rules.create` defines GitHub labels that turn changelog creation on or off
- `rules.bundle` defines changelog types, areas, or product combinations that are included or excluded from release bundles

Understanding these rules is essential for managing large-scale changelog workflows with multiple products and release patterns.

### `rules.match` [rules-match]

Defines global default match behavior for all rules.

| Value           | Description |
| --------------- | -------------------------------------- |
| `any` (default) | Match if ANY item in the relevant changelog field matches an item in the configured list |
| `all`           | Match only if ALL items in the relevant changelog field match items in the configured list (subset semantics; see product/area tables) |
| `conjunction`   | Match only if every item in the configured list appears in the relevant changelog field (logical AND over the list) |

If a lower-level `match` or `match_areas` is specified (for example, `rules.create.match` or `rules.bundle.match_areas`), it overrides the inherited value.

### `rules.create` [rules-create]

Defines the PR or issue labels that affect the creation of changelogs.
These rules affect the `docs-builder changelog add` command when it's pulling information from GitHub (for example when you pass pull requests or use the `--issues` option).

These settings are located in the `rules.create` section of the configuration file:

| Setting    | Type   | Description               |
| ---------- | ------ | ------------------------- |
| `exclude`  | string | Comma-separated list of labels that prevent changelog creation. |
| `include`  | string | Comma-separated list of labels that enable changelog creation. |
| `match`    | string | Override `rules.match` for create rules. Values: `any`, `all`, `conjunction`. |
| `products` | map    | Product-specific create rules. |

:::{important}
You cannot specify both `exclude` and `include`.
:::

Product keys in `rules.create.products` can be a single product ID or a comma-separated list of product IDs (for example, `'elasticsearch, kibana'`).
Product-specific rules **override** the global create rules entirely. They apply to the product they name: a pull request that resolves to no product, for example one without a product label and without `products.default`, uses the global rules.

```yaml
rules:
  create:
    exclude: ">non-issue"
    products:
      'elasticsearch, kibana':
        exclude: ">test"
      cloud-serverless:
        exclude: ">non-issue, ILM"
```

For more context, go to [](/data/release-notes/index.md).

### `rules.bundle` [rules-bundle]

Controls which changelogs are included in bundles.
These rules are applied by the `docs-builder changelog bundle` and `docs-builder release adhoc` commands **after** the primary filter (`--prs`, `--issues`, `--all`, or `--input-products`) has identified the relevant changelogs and **before** the bundle is written.
:::{tip}
The input stage (gathering entries) and bundle filtering stage (filtering for output) are conceptually separate.
:::

These settings are located in the `rules.bundle` section of the configuration file:

| Setting            | Type           | Description |
| ------------------ | -------------- | ----------- |
| `exclude_areas`    | string or list | Changelog areas to exclude from the bundle. |
| `exclude_products` | string or list | Changelog products to exclude from the bundle. |
| `exclude_types`    | string or list | Changelog types to exclude from the bundle. |
| `include_areas`    | string or list | Changelog areas to include in the bundle. |
| `include_products` | string or list | Changelog products to include in the bundle. |
| `include_types`    | string or list | Changelog types to include in the bundle. |
| `match_areas`      | string         | Override `rules.match` for area matching. Values: `any`, `all`, `conjunction`. |
| `match_products`   | string         | Override `rules.match` for product matching. Values: `any`, `all`, `conjunction`. |
| `products`         | map            | Per-product type/area filter overrides. Refer to [](#rules-bundle-products).|

:::{important}
You cannot specify both `exclude_products` and `include_products`, both `exclude_types` and `include_types`, or both `exclude_areas` and `include_areas`. You can mix exclude and include across different fields (for example, `exclude_types` with `include_areas`).
:::

:::{note}
A type in `exclude_types` or `include_types` must be a changelog entry type, for example `bug-fix` or `other`. It does not need to be listed in `pivot.types`, because entries created from a GitHub release can carry any type. When `pivot.areas` lists areas, an area in `exclude_areas` or `include_areas` must be one of them. A value that never matches an entry reports a warning and does not stop the command.
:::

For examples, go to [](#example-product-matching).

The way bundle rules are applied can be broken down into three "modes":

1 — No filtering
:   This mode applies when there is no effective bundle rule.
:   No changelogs are filtered out of the bundle based on their product, type, or area.  

2 — Global rules
:   This mode applies when there's at least one global bundle rule set and the `rules.bundle.products` section is absent or empty (`products: {}`).
:   Global rules are evaluated against each changelog's own `products`, `type`, and `areas`.
:   There is no single product used for the rule context and no disjoint exclusion.
:   For changelogs with missing or empty `products`, global product "include" or "exclude" lists are skipped with a warning (global type and area rules still apply). Note that such changelogs still fail bundle validation, which requires `products` on every entry.

3 — Product-specific rules
:   This mode applies when the `rules.bundle.products` section is not absent or empty.
:   The bundle uses a single product for its rule context.
:   Disjoint changelogs are excluded and changelogs with missing or empty `products` are excluded with a warning.
:   Global `rules.bundle` are not used for filtering.
:   Refer to [](#rules-bundle-products).

:::{important}
In **Mode 2** (global-only `rules.bundle`), `match_products: any` with `include_products` is meaningful: each changelog is evaluated on its own, so OR-style inclusion (for example, elasticsearch **or** kibana) works without per-product rules.

In **Mode 3** (non-empty `rules.bundle.products`), `include_products` can **only** affect changelogs that already contain the rule context product.
It cannot pull in changelogs that are disjoint from that context.
Refer to [](#rules-bundle-products).
:::

Changelog commands emit a hint when both global bundle fields and a non-empty `products` map are present because global keys are ignored in Mode 3.
The `changelog bundle` and `release adhoc` commands also emit informational messages when rules cause changelogs to be omitted from the bundle.

## Advanced rule examples

The following sections provide details and examples for some of the more complicated bundle rule scenarios.

### Area matching behavior

The following table demonstates the impact of area-related bundle rules:

| Config | Changelog `areas` | `match_areas` | Result |
|--------|------------|-------------|--------|
| `exclude_areas: [Internal]` | `[Search, Internal]` | `any` | **Excluded** ("Internal" matches) |
| `exclude_areas: [Internal]` | `[Search, Internal]` | `all` | **Included** (not all areas are in the exclude list) |
| `exclude_areas: [Search, Internal]` | `[Search]` | `conjunction` | **Included** ("Internal" is not in the changelog) |
| `exclude_areas: [Search, Internal]` | `[Search, Internal, Monitoring]` | `conjunction` | **Excluded** (every listed exclude area is in the changelog) |
| `include_areas: [Search]` | `[Search, Internal]` | `any` | **Included** ("Search" matches) |
| `include_areas: [Search]` | `[Search, Internal]` | `all` | **Excluded** ("Internal" is not in the include list) |
| `include_areas: [Search, Internal]` | `[Search, Internal]` | `conjunction` | **Included** (every listed include area is in the changelog) |
| `include_areas: [Search, Internal]` | `[Search]` | `conjunction` | **Excluded** ("Internal" is missing from the changelog) |

As described in [match settings](#rules-match), the `conjunction` value means every area in the config list must appear in the changelog.

:::{tip}
There is one difference between how these rules are applied in global rules ("mode 2") and product-specific rules ("mode 3"). In the latter case, there's an exceptional "pass-through" scenario that skips per-product "type" and "area" rules and does not fall back to global rules. Refer to [](#rules-bundle-products).
:::

### Product matching behavior [example-product-matching]

The following table demonstates the impact of global ("Mode 2") bundle rule [match settings](#rules-match):

| `rules.bundle` setting | Changelog `products` | `match_products` value | Result |
|--------|----------------|----------------|--------|
| `exclude_products: [cloud-enterprise]` | `[cloud-enterprise, kibana]` | `any` | **Excluded** ("cloud-enterprise" matches) |
| `exclude_products: [cloud-enterprise]` | `[cloud-enterprise, kibana]` | `all` | **Included** (not all products are in the exclude list) |
| `exclude_products: [kibana, observability]` | `[kibana]` | `conjunction` | **Included** (not every exclude list item is in the changelog) |
| `exclude_products: [kibana, observability]` | `[kibana, observability]` | `conjunction` | **Excluded** (every exclude list item is in the changelog) |
| `include_products: [elasticsearch]` | `[elasticsearch, kibana]` | `any` | **Included** ("elasticsearch" matches) |
| `include_products: [elasticsearch]` | `[elasticsearch, kibana]` | `all` | **Excluded** ("kibana" is not in the include list) |
| `include_products: [elasticsearch, security]` | `[elasticsearch, security, kibana]` | `conjunction` | **Included** (every listed include ID is on the changelog) |
| `include_products: [elasticsearch, security]` | `[elasticsearch]` | `conjunction` | **Excluded** ("security" is missing from the changelog) |

The impact of the `match_products` setting differs depending on the mode.
For product-specific ("Mode 3") details, refer to [](#rules-bundle-products).

In practice, most changelogs have a single product, so `any` (the default) and `all` behave identically for them.
The difference only matters for changelogs with multiple products.

### Product-specific bundle rules [rules-bundle-products]

This section provides more detailed information about "mode 3" product-specific bundle rules.

Product keys in `rules.bundle.products` can be a single product ID or a comma-separated list of product IDs (for example, `'elasticsearch, kibana'`) if you want an identical set of rules for multiple products.

When you create a bundle, only a single product-specific bundle rule can apply (we cannot combine multiple products' rules).
A single _rule-context product_ must therefore be determined for each bundle.
In cases where a bundle is associated with multiple products, a single rule-context product is automatically determined as follows:

- If the `--output-products` (CLI) or `output_products` (profile) option is specified, it's the first product alphabetically from that list
- Otherwise, it's the first product alphabetically from all products aggregated from changelogs that passed the primary filter (`--all`, `--prs`, `--issues`, or `--input-products`) to be candidates for inclusion in the bundle.

The bundle's rule-context product affects how rules are applied to each changelog, as follows:

- If a changelog contains the rule-context product in its `products` list and product-specific rules exist for that product, the rules are applied and the changelog is included or excluded accordingly.
- If a changelog does not contain the rule-context product in its `products` list it is _disjoint_ from the rule context and **excluded** from the bundle.
- If there are no `products` in the changelog or it's empty, a warning occurs and it's **excluded** the changelog.

:::{warning}
There is another possible scenario where a changelog contains the rule-context product in its `products` but there is no product-specific rule for that product in the changelog configuration file. In that case the changelog is **included** without applying global `rules.bundle` filters. This is referred to as a "pass-through" scenario.
It is recommended that you avoid this situation by:

- Creating bundles with only a single product ID in `--output-products` (CLI) or `output_products` (profile) and ensuring that you have an appropriate product-specific bundle rule, or
- Ensuring that you have product-specific bundle rules for all the possible product values in your changelogs.
:::

For example, if you create a bundle with `--output-products "kibana 9.3.0, security 9.3.0"` the derived rule-context product is `kibana` and it affects the changelogs as follows:

| Changelog `products` | Contains `kibana`? | Result (Mode 3)            |
| -------------------- | ------------------ | -------------------------- |
| `[kibana]`           | Yes                | Use `kibana` per-product rules if defined; otherwise pass-through |
| `[security]`         | No                 | **Excluded** (disjoint) |
| `[kibana, security]` | Yes                | Use `kibana` per-product rules if defined; otherwise pass-through |
| `[elasticsearch]`    | No                 | **Excluded** (disjoint) |
| `[]` (empty/missing) | No                 | **Excluded** with warning |

For release notes that need different rule behavior per product, run separate `changelog bundle` invocations with a single product in `--output-products` (or a profile whose `output_products` resolves to one product).
Alternatively, use **Mode 2** (global-only `rules.bundle`) when you need OR-style product inclusion without disjoint exclusion.

You can define all the same area, product, and type rules (such as `include_products`, `exclude_types`, `include_areas`, and `match_areas`) as described in [](#rules-bundle).
However, in this context, `include_products` can **only** affect changelogs that already contain the rule context product.
It cannot pull in changelogs that are disjoint from that context.

:::{important}
Product-specific rules override the global bundle rules entirely.
You must repeat global constraints in the product-specific bundle rules section if you still need them in that context.
:::

The following example demonstrates how per-product rules replace global rules:

```yaml
rules:
  bundle:
    exclude_types: [docs]
    exclude_areas: [Internal]
    products:
      kibana:
        include_areas: [UI]
```

The result when the rule context product is `kibana` is as follows:

- Changelogs that have only `elasticsearch` product IDs are excluded as disjoint.
- Changelogs that have `kibana` product IDs have the appropriate product-specific rules applied. Global `exclude_types` and `exclude_areas` rules are not applied. Add `exclude_types` under `kibana` if you still need to exclude `docs` types.
