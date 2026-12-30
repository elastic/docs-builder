---
name: pr
description: Create a GitHub pull request for the current branch with a focused why/what body, exactly one release-drafter label, and the docs-environment and feature:<name> labels when the change needs an end-to-end test. Use when the user asks to open a PR, create a pull request, or ship a branch.
---

# PR Skill

Read [`.claude/skills/writing-style.md`](../writing-style.md) and [`.claude/skills/surfaces.md`](../surfaces.md) before writing anything.

Creates a GitHub PR body that a newcomer can orient from in under a minute: front-loaded outcome, grounded Why, behaviour-led What, verifiable by the reviewer.

## Steps

### 1. Understand the branch

```bash
git status
git log main..HEAD --oneline
git diff main...HEAD --stat
```

### 2. Commit uncommitted work if needed

If the working tree has changes that belong in this PR, read and follow [commit](../commit/SKILL.md) first. Do not commit inline. Do not skip hooks.

### 3. Push (if needed)

```bash
git push -u origin HEAD
```

### 4. Write the PR title

- ≤70 characters, imperative mood, no trailing period
- States what changed at a human level — not a file list, not a symbol name
- No `[bug]` / `[feature]` / `[chore]` prefixes — the label carries the type

### 5. Write the PR body

Required structure:

```
<One or two sentences, no heading. What this changes and the effect.
 A newcomer reads only this and knows whether the PR concerns them.>

**Affects:** <one to three surfaces from surfaces.md, most affected first>

**Prompt summary:** <One paragraph, two to three sentences. What the author was asked
 to do in their own framing — the goal behind the branch, not the diff. Present tense,
 active voice. This is the ask; ## Why is the problem in the code. They are not
 interchangeable and neither restates the other. Omit only when the branch has no
 originating ask.>

## Why
<Two to four sentences. The concrete failure or gap. Active voice, present tense
 for current behaviour. Do not open with the history of a prior PR.>

## What

#### <Conceptual label — not a filename>
<Prose paragraph. Group by what changed conceptually, not by which files moved.
 Lead with behaviour. Name a symbol only when the reviewer needs it to find the code.
 Two to four sentences. Three to five sections total.>

## Verify
<How a reviewer confirms this locally. Use real commands they would run:
 `mise run test`, `dotnet test`, `mise run site:test`, `mise run serve`.
 If there is no clear local verification step, omit this section entirely.
 Do not list CI checks, YAML linting, or bash scripts an agent would run
 to prove their own work — those are not reviewer steps.>

## Check on the preview
<Only when the change shows on a built page. One bullet per page on this PR's preview,
 `https://docs-v3-preview.elastic.dev/elastic/docs-builder/docs/<PR number>/<path>`:
 the link, a dash, then the one thing to look at there. Pick pages that each show a
 different behaviour of the change, and one control page the change must leave alone.
 The preview does not exist yet when the PR is created, so the links cannot be opened
 then. Take each <path> from the page's own address instead: a Markdown page's docset
 path, or `api/doc/<api>/operation/operation-<operation id>` for an API operation.
 A local build (`.artifacts/docs/html/<path>/index.html`) confirms a path when one is
 already at hand; do not build the site only for this. The preview serves the paths
 once its workflow finishes. Omit when nothing renders differently.>
```

A **Check on the preview** entry reads like this:

```
- [Cloud Connect: Get subscription](https://docs-v3-preview.elastic.dev/elastic/docs-builder/docs/4446/api/doc/cloud-connect/operation/operation-getsubscription) — path filled from the spec example, `Authorization: ApiKey ${API_KEY}`, no Console card.
- [Elasticsearch: Delete async search](https://docs-v3-preview.elastic.dev/elastic/docs-builder/docs/4446/api/doc/elasticsearch/operation/operation-async-search-delete) — control page: spec-written samples, unchanged.
```

Conditional add-ons — each is one or two sentences with a bold lead-in, no heading:

- **Breaking** — what a consumer must change and when it bites them. Pairs with the `breaking` label.
- **Out of scope** — a gap this PR deliberately leaves, so a reviewer does not raise it as a finding.
- **Risk** — shared or production state this touches. Required when the change reaches anything in `CLAUDE.md`'s "Boundaries: never touch / human-gated" list, or leaves state that a code revert will not undo.
- **Stack** — position and links: `3 of 5, on top of` [#3855](https://github.com/elastic/docs-builder/pull/3855). A bare `Stack: 3/5` with no links is not enough.

**Do not** include bullet lists of changed files. Do not summarize what the diff already states plainly.

### 6. Choose exactly ONE label

`release-notes / validate` fails CI when a PR has no type label or more than one. A skip label such as `chore` passes it even next to another label, so the gate does not catch every mistake. Pick exactly one label, the single best fit.

| Label | Use when |
|---|---|
| `breaking` | An existing config, invocation, or documented behaviour stops working |
| `feature` | A capability that did not exist before |
| `enhancement` | An existing capability got better |
| `bug` | A defect in existing behaviour is fixed |
| `documentation` | Docs-only change (`docs/` pages, not incidental doc updates in the same PR) |
| `chore` | Cleanup, refactor, internal restructure — no user-visible change |
| `dependencies` | Dependency version bumps |
| `automation` | CI/CD, GitHub Actions, build tooling |
| `redesign` | Frontend visual or structural redesign |
| `changelog:skip` | Nothing worth a changelog line |

Never use `fix` (use `bug`) or `ci` (use `automation`) — both are release-drafter aliases that split the same changelog category.

**`feature` vs `enhancement`:** `feature` = didn't exist; `enhancement` = existed but got better.

**`breaking` guidance:** use it when an older `docs-builder` invocation or an existing repo config stops working. The canonical trigger is `Configuration` in the `**Affects:**` line plus a rename or removal — [#3856](https://github.com/elastic/docs-builder/pull/3856) removed `output:` from `changelog.yml` profiles and shipped as `feature`; it should have been `breaking`. Internal C# type renames and private method signature changes are not breaking.

### 6b. Decide on a docs environment

`docs-environment` and `feature:<name>` are not type labels. They do not count toward the one label from step 6.

The `docs-environment` label builds this PR's images (`preview-images.yml`) and Argo CD runs them as a full docs site at `https://pr-<number>.preview.docs-eng.elastic.dev`, with its own search index. Use it to test a change end to end when the static preview is not enough. The environment requests 2 CPU, 3 GiB and 24 GiB of disk, so label only a PR that needs one. Details live in [`docs/pull-request-environments.md`](https://github.com/elastic/docs-environments/blob/main/docs/pull-request-environments.md) in `elastic/docs-environments`.

**Add `docs-environment`** when the change needs the frontend, the API or MCP backend, and the Elasticsearch mapping or index working together. Search is the typical case. A ranking change that touches the site, the search API and the mapping cannot be judged from rendered pages alone.

**Skip it** for docs-only, Markdown-rendering-only, CLI-only, test-only and CI-only changes. The preview pages and local tests cover those. Skip it for a PR from a fork too: a fork cannot push images, so the environment waits forever.

**Add `feature:<name>`** for each feature flag the change needs on. `<name>` is the `FEATURE_*` variable lowercased with `_` turned into `-`: `FEATURE_NAVIGATION_PREVIEW` becomes `feature:navigation-preview`.

- Add it only next to `docs-environment`. Alone it does nothing.
- The environment builds with the flags of the `preview` environment in `config/assembler.yml`. Read that block first and skip a flag it already turns on. A label can only turn a flag on, never off.
- The label must exist in the repo before it can be added. When it does not, create it:

```bash
gh label list --search "feature:<name>"
gh label create "feature:<name>" --color C0B931 --description "Turn on FEATURE_<NAME> in the docs-environment of this pull request"
```

The first build takes about 10 minutes. Every push rebuilds the images, and adding or removing a `feature:` label rebuilds the site. Removing `docs-environment` or closing the PR deletes the environment and its search index.

### 7. Check whether a PR already exists

```bash
gh pr view --json number,url,state,baseRefName --jq '{number,url,state,baseRefName}' 2>/dev/null
```

**Check `state` before doing anything.** If `state` is `"MERGED"` or `"CLOSED"`, the branch already landed; treat it as no PR and proceed to step 8 to create a new one. Never edit a merged or closed PR.

**If `state` is `"OPEN"` — update it.**

Rebuild the body from the cumulative diff against the PR's own base branch (not a hardcoded `main`):

```bash
git diff origin/<baseRefName>...HEAD --stat
git diff origin/<baseRefName>...HEAD
```

Write the description of **the current diff against the base** — never a log of the commits on the branch and never an "update" or "addendum" appended to the old body. Any section of the old body that no longer matches the diff is wrong, not history. Replace it.

- Preserve the original `**Prompt summary:**` verbatim unless the ask itself changed; extend it rather than replace it when scope was added.
- Reassess `**Affects:**` and the label — added commits can shift a `chore` to a `bug`, or bring in a new surface.
- Apply in one call:

```bash
gh pr edit --title "<title>" --body "$(cat <<'EOF'
<new body>
EOF
)"
```

Add or remove the label only if it changed:

```bash
gh pr edit --add-label "<new-label>" --remove-label "<old-label>"
```

Reassess the step 6b labels against the new diff the same way. Remove `docs-environment` only when the change no longer needs it, since that deletes the environment. Remove any `feature:<name>` whose flag the change no longer needs.

**If no PR exists — create it.** Proceed to step 8.

### 8. Create the PR

One call — title, labels, and body together. Repeat `--label` for each step 6b label (`--label "docs-environment" --label "feature:<name>"`). When the PR gets `docs-environment`, add a **Check on the environment** section to the body: one bullet per thing to try on `https://pr-<number>.preview.docs-eng.elastic.dev` (a search query, an API page), and one line that the first build takes about 10 minutes. The number is only known after creation, so fill it in with the same `gh pr edit` that adds **Check on the preview**. When the change renders differently, one `gh pr edit` follows right away to add **Check on the preview**: the section needs the PR number, which exists only after creation, so read it from the URL `gh pr create` prints and build the links from it. Do not wait for the preview workflow and do not build the site for this; the paths come from the pages' own addresses, and the preview serves them once it has run.

```bash
gh pr create --title "<title>" --label "<label>" --body "$(cat <<'EOF'
<lead sentence(s)>

**Affects:** <surfaces>

## Why

...

## What

- ...
- ...
- ...

## Verify

```bash
<command>
```
EOF
)"
```

### 9. Return the PR URL

Always print the URL so the user can open it directly. When the PR has `docs-environment`, print the environment URL next to it and say it is ready about 10 minutes after the images build.
