## Description

Amend a bundle with additional or excluded changelog entries, or replace the bundle intro `description`, without modifying the parent bundle file.
Amend bundles follow a specific naming convention: `{parent-bundle-name}.amend-{N}` plus the same `.yaml` or `.yml` extension as the parent, where `{N}` is a sequence number.

:::{note}
The suffix `.amend-notes` (for example `9.3.0.amend-notes.yaml`) is reserved for use by the changelog scrubber Lambda. The Lambda generates and manages these files automatically; you must not create, edit, or delete them manually.
:::

Specify at least one of `--add`, `--remove`, `--description`, `--description-file`, or `--clear-description`.

## Validation

`release amend` only amends a **released** bundle. A bundle counts as released when it is listed in the product's published bundle registry (`bundle/{product}/registry.json` on the changelog CDN).

- **Unreleased bundle.** For a local parent, the command reads the registry of each product in the parent bundle and fails when none lists the parent's file name. When some products list it and others do not, the command warns: the amend is uploaded to every product of the parent, so the others receive it without a published parent. To change an unreleased version, add or edit its changelog files; the release bundle picks them up. A CDN locator parent already comes from the registry.
- **Registry unavailable.** The command fails when the registry cannot be read (a network error, an unsupported schema version, or a registry with a missing or invalid bundle list). It never assumes the bundle is released. A product that has no registry at all has no published bundles, so the bundle counts as unreleased. A sidecar download that times out is a failed download, and the command stops with a message that names the file.
- **Published amends.** For a local parent, the command also downloads the amends that are already published for the bundle, from the same registry response that proves the release, in every product tree the amend is uploaded to. They count as part of the effective bundle for the duplicate check and for the next amend number, so a checkout that holds only the parent cannot repeat an entry or reuse a number that another product's tree already has. The command fails when a product's registry cannot be read, and when two trees hold a different amend under the same name.
- **Local amends.** A local amend next to the parent must match the published amend of the same name. The comparison covers the products, the entries and exclusions (by file name and checksum) and whether the intro is set. It leaves out what the changelog scrubber rewrites in a published bundle, such as private PR and issue references and scrubbed text.
- **A history for each product.** Each product the release covers has its own published amends, so the command keeps them apart. An entry that one product's amend removed is still in another's, so the duplicate check and `--remove` look at every product: an identical addition is a duplicate if any product still has the entry, and `--remove` still removes an entry from the products that have it. The next amend number is higher than any number in any product, also in a product that lists amends for the release without the release notes file itself, because the amend is published there too. The `.amend-notes` sidecar is built for each product on its own, so the command does not compare it between products.
- **Dry run.** `--dry-run` runs the same checks.
- **Added entries.** Each `--add` file must list the parent bundle's product and must not repeat the content of an entry that is already in the effective bundle, even under another file name. An entry that the same command removes does not count, so `--remove old.yaml --add new.yaml` renames an entry, and passing the same file name to both updates that entry. It also passes the field checks that `changelog validate` applies, using the repository's `changelog.yml` when one is found. That includes the `pr:` field matching the PR number at the start of the file name, and every product being a known product. A `note-*` file is checked as a note: it lists at least one concrete release version in `versions` (a wildcard does not count) and has no PR number in its name.
- **Removing entries.** `--remove` cannot take out an entry that exists only in the `.amend-notes` sidecar. The renderer applies that sidecar after the numbered amends, so the entry would stay; the command fails and says so.

Add a note to a version that has not shipped, or to one that has, with [](/cli/release/note.md). Notes need no amend.

Release automation creates the bundles; to create one by hand, refer to [](/data/release-notes/local-bundles.md).
For details and examples, go to [](/data/release-notes/local-bundles.md).
For changelog notes (`note-*.yml`) after a bundle has shipped, go to [](/data/release-notes/notes-and-amends.md).

## Output

Amend bundles contain the parent bundle's `products` plus only the changes for that amend file, not a full repetition of the original bundle's entries. A description-only amend may omit `entries` and `exclude-entries`.

The parent's complete `products` (including `target`, `repo`, and `owner`) are copied into every amend file so the amend is self-contained: upload destination discovery, the registry's per-product `target`, and `:version:`-filtered CDN consumption all derive from a bundle file's own products.

Like bundles, amend files embed the full changelog content of each entry: entries added with `--add` carry inline `title`, `type`, `products`, and so on, alongside a `file` block recording the source file name and checksum for provenance.

Additions:

```yaml
# 9.3.0.amend-1.yaml
products:
- product: elasticsearch
  target: 9.3.0
  repo: elasticsearch
  owner: elastic
entries:
- file:
    name: late-addition.yaml
    checksum: abc123def456
  type: bug-fix
  title: A late addition
  products:
  - product: elasticsearch
    target: 9.3.0
```

Removals:

```yaml
# 9.3.0.amend-2.yaml
products:
- product: elasticsearch
  target: 9.3.0
  repo: elasticsearch
  owner: elastic
exclude-entries:
- file:
    name: 138723.yaml
    checksum: def456abc123
```

An amend file can contain both `exclude-entries` and `entries`. Within each amend file, exclusions are applied before additions.

When the `{changelog}` directive loads bundles, amend files are **automatically merged** with their parent bundles in sequence (`amend-1`, `amend-2`, …, then `.amend-notes` when that sidecar is present).
The result is rendered as a single release.

A numbered amend may also set `description`. When that field is present, it **replaces** the parent bundle's intro (empty `description` clears it). Numbered amends that omit `description` leave the current intro unchanged. The `.amend-notes` sidecar never changes the intro.

:::{note}
Amend bundles created by older docs-builder versions may omit `products`; they are still accepted when loading and merge into their parent as before. `hide-features` is always inherited from the parent bundle. If an amend bundle is found without a matching parent bundle, it remains standalone.

`rules.bundle` filtering does not apply to `release amend`. The command is a direct-injection escape hatch: the files you specify with `--add` are always included regardless of any product, type, or area filter configuration.

`--add` and `--remove` use the same CDN-versus-local gate as the bundling commands, except `release amend` has no `--directory` or `--repo` flags: CDN by default when `bundle.repo` or the parent bundle's `repo` resolves; local disk when `--force-local` or `bundle.use_local_changelogs` is set, or when no authoring repo can be resolved. In CDN mode, only the file name is used (including CDN paths such as `/changelog/elastic/kibana/main/247279.yaml`). The GET uses the resolved authoring org/repo/branch from `changelog.yml` or the parent bundle, not the org/repo/branch segments in the path you pass. Use `--force-local` to read local changelogs from disk.

`--force-local` reads through `ChangelogFileSystem`, which only sees the git root of the working directory. An absolute path in another checkout, such as a different repository, fails with `File does not exist` even when the file is on disk. `--force` does not apply to `--add`. Copy the changelog YAML into the repository you run the command from, and pass that path. A missing `docs/changelog.yml` in that repository is a warning and the command continues with defaults.

The parent may be a local bundle file or a published CDN locator (`/bundle/{product}/{file}.yaml`, leading slash optional). A local parent writes `{parent}.amend-N` next to that file, using the parent's `.yaml` or `.yml` extension. A CDN parent fetches the published bundle and any existing `amend-N` sidecars, then writes only the new sidecar locally — it does not download-and-rewrite the parent, and it does not upload. `--output` (a directory, or the exact `{parent}.amend-N` name with the same extension as the parent for the next unused N) selects the write location for a CDN parent; when omitted, the command uses `bundle.output_directory` from `changelog.yml`, then the current directory. `--output` is ignored for a local parent.

Locator syntax is checked before local file existence, so a relative path such as `bundle/{product}/{file}.yaml` always resolves as a CDN locator even if a local file happens to exist at that same relative path. Prefix a local path with `./` to force local resolution in that case.
:::

## Examples

### Amend a published CDN bundle

Pass a CDN locator as the parent. `--add` can be a CDN entry path (matched by file name) when entry sourcing uses the CDN:

```sh
docs-builder release amend \
  /bundle/kibana/9.3.0.yaml \
  --add /changelog/elastic/kibana/main/138723.yaml \
  --output ./docs/releases
```

This writes `9.3.0.amend-1.yaml` (or the next unused N) under `./docs/releases` and says so:

```text
Created 9.3.0.amend-1.yaml (adds 1, removes 0). Commit it in a pull request. With the release notes workflow it's published when the PR merges; otherwise upload it with the changelog ci upload command.
```

Commit the file in a pull request. With the release notes workflow, the amend is validated on the PR and published when the PR merges. Without it, upload the file like any other bundle YAML:

```sh
docs-builder changelog ci upload bundle \
  --directory ./docs/releases \
  --target s3 \
  --s3-bucket-name my-changelog-bundles
```

### Add a changelog from the CDN

The first argument is the local parent bundle. `--add` can be a CDN path (matched by file name) when entry sourcing uses the CDN:

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --add /changelog/elastic/kibana/main/138723.yaml
```

### Add a single local changelog to a bundle [release-amend-local]

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --add ./docs/changelog/138723.yaml \
  --force-local
```

The path has to be inside the git root of the working directory. An absolute path in another checkout fails with `File does not exist` even when the file is on disk. Copy the changelog YAML into the repository you run the command from, and pass that path. `--force` does not apply to `--add`. A missing `docs/changelog.yml` in that repository is a warning and the command continues with defaults. That warning is not the failure.

### Remove a changelog from a bundle

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --remove /changelog/elastic/kibana/main/138723.yaml
```

The CLI computes the checksum of the sourced YAML and matches it against the effective bundle (parent plus any existing amend files).
If the bundle contains the file with a different checksum, or no YAML can be sourced (for example a git-ref entry that exists only in the bundle), the command fails unless you pass `--force` to remove by file name only. The same applies when products hold different versions of the file and the one you give is only one of them: pass `--force` to remove every version, so none stays in a product's release notes. A local `.amend-notes` copy next to the parent is not read when the published release notes list the sidecar of each product.

`--remove` works the same for a changelog note (`note-*.yml`). That does not unpublish the pool file. For late notes and the scrubber-owned `.amend-notes` sidecar, refer to [](/data/release-notes/notes-and-amends.md).

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --remove /changelog/elastic/kibana/main/note-known-issue-aggregations.yml
```

### Add multiple changelogs to a bundle

Comma-separated list:

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --add "./docs/changelog/138723.yaml,./docs/changelog/1770424335.yaml" \
  --force-local
```

Or repeat `--add`:

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --add ./docs/changelog/138723.yaml \
  --add ./docs/changelog/1770424335.yaml \
  --force-local
```

### Remove multiple changelogs from a bundle

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --remove "./docs/changelog/old-a.yaml,./docs/changelog/old-b.yaml" \
  --force-local
```

### Replace an entry in one amend file

Pass a different file name to rename an entry:

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --remove ./docs/changelog/old-entry.yaml \
  --add ./docs/changelog/new-entry.yaml \
  --force-local
```

Pass the same file name to `--remove` and `--add` to update the text of an entry that already shipped. One amend file is enough: exclusions apply before additions, so the entry you remove is not a duplicate of the one you add. Pass `--force` when the new file's checksum differs from the published one. `--force` removes by file name, and it does not apply to `--add`.

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --remove ./docs/changelog/309770.yaml \
  --add ./docs/changelog/309770.yaml \
  --force \
  --force-local
```

### Preview without writing an amend file

```sh
docs-builder release amend \
  ./docs/changelog/bundles/9.3.0.yaml \
  --remove /changelog/elastic/kibana/main/138723.yaml \
  --dry-run
```

### Replace the bundle intro description

Use this when the release intro (upstream dependency lists, blog links, and similar Markdown) is ready after the bundle already exists. You do not need `--add` or `--remove`.

```sh
docs-builder release amend \
  ./docs/releases/1.12.0.yaml \
  --description-file .ci/changelog-bundle-description.md
```

Placeholders `{version}`, `{lifecycle}`, `{owner}`, and `{repo}` are substituted from the parent bundle's products.

`--description` passes the Markdown inline. `--clear-description` removes the effective intro. The three options are mutually exclusive.

After upload, `{changelog}` uses the last numbered amend that sets `description`.
