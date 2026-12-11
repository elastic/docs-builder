# Inferred entries

When a release is bundled and a pull request has no uploaded changelog file, the release creates the entry from the PR. You don't have to do anything for this to work. A file marked `ignore: true` counts as no file, so its PR is inferred too. Refer to [](/data/release-notes/changelog-files.md#ignore).

## What the release reads

The entry takes its values from the PR:

- The PR title becomes the entry title.
- The labels map to the type, products, areas, and feature ID. The `pivot` settings in `docs/changelog.yml` define the mapping.
- The release note text and the `## Impact` and `## Action` sections of the description fill the description, impact, and action.

The `rules.create` and `rules.bundle` settings decide which PRs and entries are left out. Refer to [](/data/release-notes/configure-ref.md).

If an uploaded file exists for the PR, the release uses the file and doesn't read the PR for that entry.

## Backports

A release branch contains backports. The change was written, labeled, and documented in the original PR, not in the backport. Every release path finds the original PR and uses it instead: `release adhoc`, and the unified, preview, and serverless bundles. You don't have to configure anything.

The release looks at a PR when its title says `backport`, or ends with the original's number, as in `(backport #N)` or `(#N)`. A title that only mentions a PR, such as `Follow up on #10`, doesn't count.

If your backports have titles without such a hint, list the labels that mark them in `bundle.backports.labels`. A PR with one of these labels is traced as well:

```yaml
bundle:
  backports:
    labels:
      - backport
```

For each PR it looks at, the release looks for the original in these places:

- A `cherry picked from commit` trailer in the commits.
- The `(#N)` that GitHub appends to a squashed commit subject.
- A reference in the PR title, such as `(backport #N)`.
- A statement such as `backport of #N` in the body.

It accepts a number only when it's a merged PR on the default branch of the same repository. It ignores issue numbers and PRs from other repositories. If it can't find an original, the backport stays in the bundle as it is, and the run report lists it. If GitHub can't be queried, the release warns and lists the backports as they are. It doesn't fail.

Use the exact label names. A pattern such as `backport*` would also match opt-out labels like `backport-skip`.
