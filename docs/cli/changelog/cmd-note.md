## Description

Create a changelog YAML for content that is not tied to a pull request.
Typical uses are known issues and security advisories.
For details and examples, go to [](/data/release-notes/index.md).

Files are named `note-{slug}.yml`. Each product lists `products[].versions` — the release versions the change applies to.

## Options

: `--products`
  Products and versions in the format `"product versions [lifecycle], ..."` where `versions` is a `|`-separated list of release versions (for example, `"elasticsearch 9.3.0|9.4.0 ga"`).
  Unlike `changelog add`, the middle slot is required and is a version list, not omitted.
  The valid product identifiers are listed in [products.yml](https://github.com/elastic/docs-builder/blob/main/config/products.yml).

: `--title`
  A short, user-facing headline (max 80 characters). Required.

: `--type`
  The type of change. For valid values, see [ChangelogEntryType.cs](https://github.com/elastic/docs-builder/blob/main/src/Elastic.Documentation/ReleaseNotes/ChangelogEntryType.cs). Required.

: `--description`
  Additional information (max 600 characters). Optional.

: `--issues`
  URLs of related issues. Optional citation field; listing issues does not attach the file to a release.

## Product and version format

The `--products` option uses the same positional slots as `changelog add`, but the middle slot is a `|`-separated version list and is required:

- `"elasticsearch 9.3.0 ga"` — one version
- `"elasticsearch 9.3.0|9.4.0|9.5.0 ga"` — multiple versions
- `"cloud-serverless 2025-08-05"` — date-based release, one version

A changelog that spans products can declare each product separately:

```sh
docs-builder changelog note \
  --title "Known issue with aggregations" \
  --type known-issue \
  --products "elasticsearch 9.3.0|9.4.0 ga" \
  --products "kibana 9.3.0|9.4.0 ga"
```

## Output

The command writes a `note-{slug}.yml` file to the configured output directory:

```yaml
title: Known issue with aggregations
type: known-issue
products:
  - product: elasticsearch
    versions: [9.3.0, 9.4.0]
    lifecycle: ga
```

## After creation

When the command writes the note, it checks whether each version you listed is released and prints one hint per version:

- `9.3.0 is already released. Once this note is uploaded it's added to the published 9.3.0 release notes, unless those were written by hand.`
- `9.4.0 isn't released yet. The note will be included in its release notes.`
- `Couldn't check whether 9.3.0 is released because the release notes service didn't respond. This doesn't stop the note from being created.` The hint also covers unexpected data from the service. When `DOCS_BUILDER_CHANGELOG_CDN` is not a valid URL, the hint says to unset it or set it to a full `https://` address.

The note is always written; a check that cannot run never fails the command. The version is named without the product, unless the note lists more than one product.

The first hint is a promise with one exception. After upload, the changelog scrubber adds the note to the published release notes of a version that has already shipped. It skips a release whose entries have no `file` annotations (a legacy or hand-authored release notes file), because it cannot tell which entries are already included. The check cannot see that, so it cannot promise attachment for such a release.

The registry is read once per product, however many versions the note lists and however many `--products` arguments name the product, and each release gets one hint.

Upload is the same as for other changelog YAML files.
The scrubber writes two indexes per note:

- `changelog/{org}/{repo}/notes-{product}-{version}.json` — notes for that product and version. `changelog bundle` reads this key first.
- `changelog/{org}/{repo}/notes-{version}.json` — the union of notes for that version across products, kept for older CLI pins.

`{changelog}` does not read these indexes. It loads published bundle YAML (and amend sidecars listed in `bundle/{product}/registry.json`).

If the release bundle for that product and version or date has already shipped when you upload, the scrubber generates a `{parent}.amend-notes.yaml` sidecar so the changelog reaches published docs without a manual rerun. Don't run `changelog bundle-amend --add` for that file. Refer to [](/data/release-notes/bundle.md#changelog-bundle-notes-after-ship).

If there is no existing or planned bundle for that product and version or date, you can create a bundle from a path list that contains all the relevant changelogs. Refer to [Bundle by file paths](/cli/changelog/bundle.md#changelog-bundle-files).

## Remove a note from a published bundle [changelog-note-remove]

`changelog remove` only deletes local YAML. It does not change a published bundle or the changelog pool.

- If the note is already in the parent bundle or a numbered `amend-N` sidecar, use `changelog bundle-amend --remove` and upload `{parent}.amend-N.yaml` with `changelog upload --artifact-type bundle`. Refer to [](/data/release-notes/bundle.md#changelog-bundle-notes-after-ship).
- If the note exists only in `.amend-notes` (uploaded after the bundle shipped), no `changelog` command unpublishes it from the pool. Don't create, edit, or delete `.amend-notes` files.

## Configuration checks

The same configuration-file checks that apply to `changelog add` apply here:
valid `products`, `lifecycles`, and `type` values are validated against `docs/changelog.yml` when it exists.

A version in `--products` for `changelog add` is an error; use `changelog note` instead.
