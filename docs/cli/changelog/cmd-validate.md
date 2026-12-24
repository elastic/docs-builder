## Description

Check a pull request for the release notes. One command runs these checks in order and stops at the first one that fails:

1. **Labels.** The labels must include a recognised changelog type label, and a product or area label when the configuration requires one (refer to [Required pivots](/data/release-notes/configure-ref.md#pivot-required)). The check needs no GitHub API call, so it is safe on `pull_request` events from forks. Skipped when the labels are unknown: pass `--pr-labels`, run in GitHub Actions, or set `GITHUB_TOKEN`.
2. **Entry, note and amend files.** Validates the files that the PR added or modified: YAML validity, required fields, config-value membership, PR-number existence, and entry hygiene. Exits non-zero on any error-level finding; warnings do not block.
3. **Changelog file and Impact/Action gates.** Only when you pass `--require-changelog-file` or `--require-impact-action`. Also covers bot-loop and manual-edit detection, so that an automated entry is not overwritten.

```sh
# Simplest local usage — owner/repo inferred from git remote, config from docs/changelog.yml
docs-builder changelog validate 4009
```

Pass `--require-changelog-file` to also fail when no entry file references this PR number. See [Changelog file and Impact/Action gates](#changelog-file-gates).

## GitHub Actions

Under GitHub Actions the command reads the pull request from the event payload (`GITHUB_EVENT_PATH`): labels, head branch and commit, fork status, whether maintainers can edit, and whether the title or body changed. A flag you pass wins over the payload, and the payload wins over the GitHub API, which needs `GITHUB_TOKEN`. When the event file is missing (a local run) the API is used without comment. When the file exists but cannot be used (it is not JSON, or it is an event that holds no pull request, such as `workflow_dispatch`), the API is used and a warning names the file and the reason. It writes decision metadata to `.artifacts/changelog-decision/metadata.json` for the downstream `changelog ci comment` step. See [Comment on success](#comment-on-success).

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
- **Amend files**: files directly in a bundle directory (`bundle.output_directory`, its product folders, or the folders from the profiles) whose name has the form `{name}.amend-{suffix}.yaml`. A file is either an amend or an entry, never both: when the bundle and changelog directories are the same, an amend is not checked against the entry rules. A suffix that is not a number, such as `9.3.0.amend-one.yaml`, is reported as a malformed amend name, unless the file is in the changelog directory and its name already follows the entry convention (`{PR number}[-{name}]`, for example `42-fix.amend-api.yaml`) or the note convention (`note-*`): such a file stays an entry or a note. Elsewhere those conventions mean nothing, so a bundle file such as `serverless/2026-07-07.amend-one.yaml` is an amend even though its date starts with digits. A well-formed `.amend-{N}` or `.amend-notes` name is always an amend. The configured directory `.` is the repository root.

## Notes and amends

A note is valid when it passes the same field checks as an entry (title, type, products, lifecycle) and lists the release `versions` for each product. A note is not tied to the PR that adds it, so the type label of the PR does not apply to it. For each version, the comment says whether that release is already published (the scrubber attaches the note after upload) or not yet (the note ships with that release). An unreadable bundle registry only changes that message; it does not fail the check. The registry of a product is read once, however many notes and versions the PR holds, and not at all when no note gives that product a version.

An amend is valid when:

- its name is `{parent}.amend-{N}` with N of 1 or more. The scrubber-owned `.amend-notes` sidecar is an error;
- its parent bundle is listed in the published bundle registry of at least one of its products. A bundle that is not released yet cannot be amended. The amend is uploaded to every product it declares, so the command reads each product's registry: one that cannot be read is an error, and a product that does not list the parent gives a warning. A product tree that lacks the parent can still hold an amend of the same name (an orphaned amend), which the upload would overwrite, so the next check covers it too;
- every added entry has a title, a type and a product that the amend declares, and every exclusion names a file;
- in each product tree that already holds an amend of the same name, with or without the parent, the published amend is the same amend. A published amend is immutable, so the error names the next free number. The two are compared by the products, the entries and exclusions they name (by file name and checksum), the fields of the added entries that the changelog scrubber keeps (type, title, subtype, areas, feature ID, highlight and products) and whether the amend sets the intro. Private references and the text of the descriptions, impact, action and intro are not compared, because the scrubber rewrites them in the published copy, so a change that is only in that text is not detected. The registry says whether an amend of that name exists, so an unrelated published amend that cannot be downloaded does not block the check;
- every exclusion names an entry that the bundle has when the amend applies, in every product tree that lists the parent: the parent, the published numbered amends before this one, and the lower-numbered amends that the same PR adds or changes, so an entry added in `amend-1` can be excluded in `amend-2`. An amend of the PR applies only to the products it declares: an `amend-1` for Elasticsearch alone does not add its entries to Kibana's bundle. Only those files are downloaded. An exclusion that names no entry in any tree gives a warning and counts as removing nothing; one that is a no-op in some trees warns for those trees, whatever the order of the products. The comment counts the distinct entries that the amend removes, so two exclusions of one entry count once. When a needed file cannot be read, the exclusions are not checked and the comment says what the file requests.

The comment lists each note and amend with its effect, and links to the files at the head commit of the PR, in the fork for a PR from a fork. A check that passes with warnings only is not reported as a failure: the comment says the files are valid, lists the warnings, and keeps the note and amend summary. With the opt-in release-note comment on (`--comment-on-success`), the summary goes below the release-note outcome. See [](/cli/release/amend.md) for creating amends and [](/cli/release/note.md) for notes.

:::{note}
`--require-changelog-file` counts only entry files. A PR that adds only a note or an amend still needs an entry file that references the PR when the check requires one.
:::

## Notes and amends need the skip label

The command validates every note and amend file that a PR touches, whatever labels the PR carries. A skip label never turns that validation off.

A PR whose changed files are only notes or numbered amends (at least one, and no other file) changes the release notes through those files, but it should not also get an entry of its own. That PR needs one of the skip labels that `rules.create.exclude` in `changelog.yml` configures. Without one, the command reports this error:

```text
This PR only adds notes or amends. To keep it out of the release notes as a change of its own, add one of these labels: `changelog:skip`.
```

The message lists every configured skip label. A type label such as `feature` does not satisfy the rule. The error shows in the PR comment like any other validation error. The rule applies to the full list of changed files, whether it comes from the GitHub API or from `--files`. From the API, a removed file and the old path of a renamed file are classified too: a PR that removes or renames something other than a note or a numbered amend is not a notes-only PR, and renaming a note still needs the label. Without `--pr-labels`, the command reads the labels of the PR from GitHub for this rule. It does not apply to a PR that adds an entry file or changes any other file, and it reports nothing when `changelog.yml` configures no skip label, because the PR could not meet it.

## Examples

```sh
# Local: everything inferred
docs-builder changelog validate 4009

# Local: also assert an entry file references this PR
docs-builder changelog validate 4009 --require-changelog-file

# Local: validate a specific file without a GitHub token
docs-builder changelog validate 4009 --files docs/changelog/4009.yaml

# CI: explicit owner/repo/labels (git remote not available in the runner)
docs-builder changelog validate "$PR_NUMBER" \
  --config "$CONFIG" \
  --owner "$REPO_OWNER" \
  --repo "$REPO_NAME" \
  --pr-labels "$PR_LABELS"
```

## Changelog file and Impact/Action gates [changelog-file-gates]

Pass `--require-changelog-file` to fail the PR (`missing-entry`) when no changelog entry file exists for the PR number. The entry file is looked up in `bundle.directory` (default `docs/changelog`). This flag is designed to be passed as a workflow input rather than hardcoded in `changelog.yml`.

## Unreadable entry files [unreadable-entry]

When a changelog entry file for the PR exists but cannot be parsed, `changelog validate` fails with `unreadable-entry`. It cannot tell whether the file is a breaking change, so it cannot apply the Impact and Action rules, and it does not fall back to the PR description. The error and the sticky PR comment name the file and the parsing error. Fix the YAML and push again.

If the decision metadata of an earlier check (`.artifacts/changelog-decision/metadata.json`) cannot be read, the later checks and the `changelog ci` comment and record steps fail with an error that names the file. They leave it as it is and record or post nothing. Re-run the checks from the start. A metadata file that does not exist keeps its current meaning: the step is skipped.

## Require Impact and Action for breaking changes [require-impact-action]

Impact and Action come from one source, in this order of precedence:

1. The changelog entry file for the PR, when there is one. Its `impact:` and `action:` fields win.
2. The PR description, when there is no entry file.

A breaking-change PR that has an entry file and also has `## Impact` or `## Action` in its description fails with `conflicting-impact-action` when a section does not match the file's field exactly, whether or not `--require-impact-action` is set. Leading and trailing whitespace and line-ending style are ignored. The comment asks the author to keep them in one place or make them match.

Pass `--require-impact-action` to fail the PR (`missing-impact-action`) when its resolved type is `breaking-change` and its source lacks an Impact and/or Action. With an entry file that means a missing `impact:` or `action:` field. Without one it means a missing `Impact` or `Action` section in the PR description. Recognized forms are a markdown heading of any level (`## Impact`, `### Action`) or a label (`Impact: ...`). Sections that contain only HTML comments, such as an unfilled PR template, count as missing. A section under a heading runs until the next heading of any level, so put notes that are not part of Impact or Action under their own heading. A label section ends at the first blank line. Like `--require-changelog-file`, this flag is designed to be passed as a workflow input.

The sticky PR comment lists the missing sections with a template to paste into the description. Once the sections are present, `changelog validate` sets the `impact` and `action` outputs. When Impact or Action is scraped from the PR description, the comment stays on the PR and echoes the scraped text in a collapsible block, so you can check it before bundling. Nothing is echoed when the values come from an entry file, since the file is already part of the PR. `changelog validate` records the captured sections in the decision metadata, so the echo works even when no entry file is generated in the same run.

## Comment on success [comment-on-success]

By default the sticky PR comment only appears when a check fails, or to echo a breaking change's Impact and Action. Pass `--comment-on-success` (the `comment-on-success` workflow input) to also comment when the check passes. The comment says whether the PR will be part of the release notes:

- **Included**: the resolved type, products and areas, taken from the PR labels through `pivot.types`, `pivot.products` and `pivot.areas`.
- **Not included**: the reason, such as the label that matches a `rules.create` exclusion.

This is the same sticky comment, not a second one. For a breaking change the captured Impact and Action are shown in the same comment. A failing check still shows its failure body instead. Without the flag nothing changes: the comment is removed on success.

`--comment-on-success` is one flag on `changelog validate`; it covers every check the command runs.

