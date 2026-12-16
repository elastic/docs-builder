## Description

Remove changelog YAML files from a directory.

Two mutually exclusive modes are available:

- **Profile-based**: `docs-builder changelog remove <profile> <version|promotion-report>` — uses the same `bundle.profiles` configuration as the bundling commands to determine which changelogs to remove.
- **Option-based**: `docs-builder changelog remove --products "..."` (or `--prs`, `--issues`, `--all`, `--release-version`, `--report`, `--files`) — specify the filter directly.

Bundles are self-contained (every entry is embedded inline), so removing changelog source files never affects existing bundles or the `{changelog}` directive. The command deletes matching files without any bundle dependency check. That includes changelog notes (`note-*.yml`): local delete never drops a note from a published bundle or from a `.amend-notes` sidecar. Refer to [](/data/release-notes/notes-and-amends.md).

For more context, go to [](/data/release-notes/local-bundles.md).

## Directory resolution

Both modes use the same ordered fallback to locate changelog YAML files.

| Priority | Profile-based | Option-based |
|----------|---------------|--------------|
| 1 | `bundle.directory` in `changelog.yml` | `--directory` CLI option |
| 2 | Current working directory | `bundle.directory` in `changelog.yml` |
| 3 | — | Current working directory |

Setting `bundle.directory` in `changelog.yml` is recommended so you don't need to rely on running the command from a specific directory.

`--all` requires an explicit directory: pass `--directory`, or set `bundle.directory` in `changelog.yml`. When neither is set, the command reports an error that names the current directory it would have used, and removes nothing. The error also applies with `--dry-run`, so a preview never hides the missing directory. The other filters (`--products`, `--prs`, `--issues`, `--release-version`, `--files`) still use the current directory when none is set, and only entry files in it can match.

## What is deleted, and what is protected

`changelog remove` deletes only changelog entry files under the resolved directory. Subdirectories of that directory are allowed, so entries can be organized in folders. With `--all` and the filters that scan the directory (`--products`, `--prs`, `--issues`), only the YAML files directly in the directory are considered.

- **Not an entry.** A YAML file that is readable but has no `title`, or no recognised `type`, is not a changelog entry. The command reports an error naming the file, says why it was skipped, and leaves it in place. The other matching entries are still removed. A marker (`link:`) file and a file with `ignore: true` are never removed.
- **Outside the directory.** With `--files`, or with a profile that lists files, every file must be inside the resolved directory. A path that leads out of it, through `..` or through a symbolic link, is an error. When any file is outside, nothing is removed, and the command names every file that is.
- **The configuration file.** `changelog.yml`, and the file you pass with `--config`, are never removed. If one is selected, for example because the directory holds a `changelog.yml`, the command reports an error and removes nothing.
- **Dry run.** `--dry-run` lists the same files and reports the same errors, and removes nothing.

## Option-based examples

Exactly one filter must be specified: `--all`, `--products`, `--prs`, `--issues`, `--release-version`, `--report`, or `--files`.

```sh
# Preview what would be removed (dry run)
docs-builder changelog remove --products "elasticsearch 9.3.0 *" --dry-run

# Remove by GitHub release tag
docs-builder changelog remove \
  --release-version v1.34.0 \
  --repo apm-agent-dotnet --owner elastic

# Preview using the latest release
docs-builder changelog remove --release-version latest --dry-run

# Remove an explicit list of changelog files
docs-builder changelog remove --files "./docs/changelog/a.yaml,./docs/changelog/b.yaml" --dry-run
```

:::{note}
`--release-version` requires a `GITHUB_TOKEN` or `GH_TOKEN` environment variable (or an active `gh` login) to fetch release details from the GitHub API.
:::

The `--products` filter supports wildcards:

- `"elasticsearch 9.3.0 ga"` — exact match
- `"elasticsearch * *"` — all elasticsearch changelogs
- `"* 9.3.* *"` — any product with a target starting with `9.3.`
- `"* * *"` — all changelogs (equivalent to `--all`)

## Profile-based examples

When `changelog.yml` defines `bundle.profiles`, use those same profiles with `changelog remove` to remove exactly the changelogs that would be included in a matching bundle.

Profile-based commands discover the changelog configuration automatically: they look for `changelog.yml` in the current directory, then `docs/changelog.yml`.

Refer to [](/data/release-notes/local-bundles.md) for examples.
