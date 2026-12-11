## Description

Generate markdown or asciidoc files from changelog bundle files.

To create bundle files, use [](/cli/changelog/bundle.md).
For details and examples, go to [](/data/release-notes/index.md).

The `render` command automatically discovers and merges the amend files of each parent bundle: `{parent}.amend-{N}` and the scrubber-owned `{parent}.amend-notes`. Both must use the same `.yaml` or `.yml` extension as the parent, so for `bundle.yml` render loads `bundle.amend-1.yml` and `bundle.amend-notes.yml`, not the `.yaml` names. A file next to the parent that has another suffix, such as `{parent}.amend-draft.yaml`, is not merged. For more information, go to [](/cli/release/amend.md).

When you pass several bundles with `--input`, each bundle contributes its effective intro, including one set by a numbered amend. The release has one intro slot. When the bundles have more than one distinct intro, the command warns and renders none of them; identical intros render once without a warning.

The `changelog render` command does **not** use `rules.publish` for filtering. Filtering must be done at bundle time using `rules.bundle`. For how the directive differs, see the [{changelog} directive syntax reference](/syntax/changelog.md).

## Options

: `--dropdowns`
  Render separated types (breaking changes, deprecations, known issues, highlights) as MyST dropdowns. Defaults to false (flattened bulleted lists). When used, each entry in separated files is rendered as a collapsible dropdown section using MyST syntax (`::::{dropdown}`). When it's not used, entries are rendered as flattened bulleted lists with PR/issue links inline and `Impact` and `Action` sections indented. This flag affects only markdown output; AsciiDoc output always uses its standard format.

: `--no-descriptions`
  Hide changelog entry descriptions from output. Entry titles, PR/issue links, and `Impact` / `Action` sections remain visible. Bundle-level descriptions are unaffected. Applies to all output formats (markdown, asciidoc, gfm). Defaults to false.

: `--title`
  The title to use for section headers, directories, and anchors in output files. Defaults to the version in the first bundle. When omitted, ISO date targets are formatted for display the same way as the `{changelog}` directive (for example, `2026-05-04` becomes "May 4, 2026", `2026-05` becomes "May 2026"), while directory names and heading anchors continue to use the raw target slug. If the string contains spaces, they are replaced with dashes when used in directory names and anchors.

## Examples

```sh
# Render a single bundle
docs-builder changelog render \
  --input "./docs/changelog/bundles/9.3.0.yaml" \
  --output ./release-notes

# Render with an explicit repo (for PR/issue link generation)
docs-builder changelog render \
  --input "~/docs/changelog/bundles/9.3.0.yaml|elasticsearch" \
  --output ~/release-notes

# Merge multiple bundles
docs-builder changelog render \
  --input "./bundles/elasticsearch-9.3.0.yaml|elasticsearch,./bundles/kibana-9.3.0.yaml|kibana" \
  --output ./merged-release-notes

# Hide links from a private repository bundle
docs-builder changelog render \
  --input "./public-bundle.yaml|elasticsearch|keep-links,./private-bundle.yaml|internal-repo|hide-links" \
  --output ./release-notes

# Render with subsections and flattened format (default)
docs-builder changelog render \
  --input "./docs/changelog/bundles/9.3.0.yaml" \
  --output ./release-notes \
  --subsections

### Render with dropdown format
docs-builder changelog render \
  --input "./docs/changelog/bundles/9.3.0.yaml" \
  --output ./release-notes \
  --dropdowns

# Render as GitHub Flavored Markdown
docs-builder changelog render \
  --input "./docs/changelog/bundles/9.3.0.yaml" \
  --output ./release-notes \
  --file-type gfm

# Render without entry descriptions (titles, links, Impact/Action still shown)
docs-builder changelog render \
  --input "./docs/changelog/bundles/9.3.0.yaml" \
  --output ./release-notes \
  --no-descriptions
```
