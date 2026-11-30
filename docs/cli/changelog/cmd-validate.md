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

Without `--files`, the command calls the GitHub API (`GET /repos/{owner}/{repo}/pulls/{pr}/files`) to list changed files. A `GITHUB_TOKEN` is needed for this. Supply `--files` to bypass API discovery entirely. Three kinds of file are validated:

- **Entry files**: top-level `.yaml`/`.yml` files under the changelog directory. The file name must start with the PR number.
- **Note files**: `note-*.yml` files in the same directory. A note has no PR number in its name, and every product must list `versions`.
- **Amend files**: `{parent}.amend-{N}.yaml` files directly in a bundle directory (`bundle.output_directory`, its product folders, or the folders from the profiles).

## Notes and amends

A note is valid when it passes the same field checks as an entry (title, type, products, lifecycle) and lists the release `versions` for each product. For each version, the comment says whether that release is already published (the scrubber attaches the note after upload) or not yet (the note ships with that release). An unreadable bundle registry only changes that message; it does not fail the check.

An amend is valid when:

- its name is `{parent}.amend-{N}` with N of 1 or more. The scrubber-owned `.amend-notes` sidecar is an error;
- its parent bundle is listed in the published bundle registry. A bundle that is not released yet cannot be amended, and an unreadable registry is an error;
- every added entry has a title, a type and a product that the amend declares, and every exclusion names a file;
- a published amend of the same name has the same content. A published amend is immutable, so the error names the next free number.

The comment lists each note and amend with its effect. See [](/cli/changelog/cmd-bundle-amend.md) for creating amends and [](/cli/changelog/cmd-note.md) for notes.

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
