## Description

Validate changelog entry files that a PR added or modified. Checks YAML validity, required fields, config-value membership, PR-number existence, and entry hygiene. Exits non-zero on any error-level finding; warnings do not block.

```sh
# Simplest local usage — owner/repo inferred from git remote, config from docs/changelog.yml
docs-builder changelog validate 4009
```

Pass `--require` to also fail when no entry file references this PR number, combining file-presence and content validation in a single command.

When running under GitHub Actions and `--head-sha` is provided, writes decision metadata to `.artifacts/changelog-decision/metadata.json` for the downstream `changelog github-comment` step. Pass `--comment-on-success` as well, so the release-note outcome recorded by `validate-labels` is kept. See [Comment on success](/cli/changelog/evaluate-pr.md#comment-on-success).

## Owner, repo, and config resolution

| Value | Precedence |
|---|---|
| `--owner` | CLI flag → git remote origin |
| `--repo` | CLI flag → git remote origin |
| `--config` | CLI flag → `docs/changelog.yml` in the git root |

For local use you rarely need to supply any of these. For CI the runner's checkout has no git remote, so pass them explicitly.

## File discovery

Without `--files`, the command calls the GitHub API (`GET /repos/{owner}/{repo}/pulls/{pr}/files`) to list changed files. A file that the PR renames or copies is listed under its new path, so a file renamed into an entry, note or amend name is validated. A removed file is not listed. A `GITHUB_TOKEN` is needed for this. Supply `--files` to bypass API discovery entirely. Three kinds of file are validated:

- **Entry files**: top-level `.yaml`/`.yml` files under the changelog directory. The file name must start with the PR number.
- **Note files**: `note-*.yml` files in the same directory. A note has no PR number in its name, and every product must list `versions`.
- **Amend files**: files directly in a bundle directory (`bundle.output_directory`, its product folders, or the folders from the profiles) whose name has the form `{name}.amend-{suffix}.yaml`. A file is either an amend or an entry, never both: when the bundle and changelog directories are the same, an amend is not checked against the entry rules. A suffix that is not a number, such as `9.3.0.amend-one.yaml`, is reported as a malformed amend name. The configured directory `.` is the repository root.

## Notes and amends

A note is valid when it passes the same field checks as an entry (title, type, products, lifecycle) and lists the release `versions` for each product. A note is not tied to the PR that adds it, so the type label of the PR does not apply to it. For each version, the comment says whether that release is already published (the scrubber attaches the note after upload) or not yet (the note ships with that release). An unreadable bundle registry only changes that message; it does not fail the check. The registry of a product is read once, however many notes and versions the PR holds, and not at all when no note gives that product a version.

An amend is valid when:

- its name is `{parent}.amend-{N}` with N of 1 or more. The scrubber-owned `.amend-notes` sidecar is an error;
- its parent bundle is listed in the published bundle registry of at least one of its products. A bundle that is not released yet cannot be amended. The amend is uploaded to every product it declares, so the command reads each product's registry: one that cannot be read is an error, and a product that does not list the parent gives a warning;
- every added entry has a title, a type and a product that the amend declares, and every exclusion names a file;
- in each product tree that already holds an amend of the same name, the published amend is the same amend. A published amend is immutable, so the error names the next free number. The two are compared by the products, the entries and exclusions they name (by file name and checksum) and whether the amend sets the intro. Private references and text are not compared, because the changelog scrubber rewrites them in the published copy. The registry says whether an amend of that name exists, so an unrelated published amend that cannot be downloaded does not block the check;
- every exclusion names an entry that the bundle has when the amend applies (the parent plus the numbered amends before it). One that does not gives a warning and counts as removing nothing. When the published bundle cannot be read, the exclusions are not checked and the comment says what the file requests.

The comment lists each note and amend with its effect, and links to the files at the head commit of the PR, in the fork for a PR from a fork. A check that passes with warnings only is not reported as a failure: the comment says the files are valid, lists the warnings, and keeps the note and amend summary. With the opt-in release-note comment on (`--comment-on-success`), the summary goes below the release-note outcome. See [](/cli/changelog/bundle-amend.md) for creating amends and [](/cli/changelog/note.md) for notes.

:::{note}
`--require` counts only entry files. A PR that adds only a note or an amend still needs an entry file that references the PR when the check requires one.
:::

## Examples

```sh
# Local: everything inferred
docs-builder changelog validate 4009

# Local: also assert an entry file references this PR
docs-builder changelog validate 4009 --require

# Local: validate a specific file without a GitHub token
docs-builder changelog validate 4009 --files docs/changelog/4009.yaml

# CI: explicit owner/repo/labels (git remote not available in the runner)
docs-builder changelog validate "$PR_NUMBER" \
  --config "$CONFIG" \
  --owner "$REPO_OWNER" \
  --repo "$REPO_NAME" \
  --pr-labels "$PR_LABELS"
```
