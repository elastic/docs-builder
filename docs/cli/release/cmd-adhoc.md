## Description

Create changelog files and a bundle from a GitHub release. The command resolves the pull requests merged between the previous release tag and the requested tag through the GitHub commit-range API, creates one changelog file per pull request, and bundles them in a single step. It does not read the release notes text, so a pull request left out of hand-written release notes is still included, and the notes need no particular format.

:::{important}
The commit range needs a previous release tag. For the first release in a line, pass the tag to start from, or the range runs from the repository's initial commit.
:::

For general information about changelogs, go to [](/data/release-notes/index.md).

## Output

The command creates two types of output in the directory specified by `--output`:

- One YAML changelog file per pull request in the commit range.
- A bundle file at `{output}/bundles/{version}-{product}-bundle.yml` that references all created changelog files.

The product ID (and optional lifecycle) are inferred from the release tag and the repository name (via [products.yml](https://github.com/elastic/docs-builder/blob/main/config/products.yml)). For example, a tag of `v9.2.0` on `elastic/elasticsearch` creates PR-linked changelogs with `product: elasticsearch` and `lifecycle: ga`. The files do not include a version field; which product release they belong to is determined by the origin branch.

## Backports

Before it reads any entry, the command replaces each backport in the commit range by the pull request it was made from. A pull request counts as a backport when its title says `backport` or ends with the original's `(#N)`, or when it carries a label from `bundle.backports.labels`. If GitHub can't be queried, the command warns and uses the backports as they are. For the rules, refer to [](/data/release-notes/inferred-entries.md#backports).

## Entry sourcing precedence

For each pull request in the commit range, the command follows the same fidelity ladder as commit-range bundling:

1. **A checked-in changelog entry wins.** If an entry for the PR already exists in the repository's entry pool (uploaded with `changelog ci upload`), it is used verbatim — matched by file-name-derived PR numbers (file names survive scrubbing) or by its `prs` references.
2. **Otherwise an entry is synthesized from PR metadata**: release-note text from the PR body becomes the description (the same extraction path `changelog add` uses, controlled by `extract.release_notes`), and linked issues are carried over (`extract.issues`).
3. **Title/link-only** is the last resort when the PR body carries no release-note text.

When the entry pool cannot be reached, the command warns and falls back to synthesis, so repositories that never upload individual entries keep working.

## Configuration

The `rules.bundle` section of your `changelog.yml` applies to bundles created by this command.
For details, refer to [](/data/release-notes/configure-ref.md#rules-bundle).

## Examples

```sh
# Latest release
docs-builder release adhoc elastic/elasticsearch

# Specific version tag
docs-builder release adhoc elastic/elasticsearch v9.2.0

# Short repository name (defaults to elastic/ owner)
docs-builder release adhoc elasticsearch v9.2.0

# Custom output directory
docs-builder release adhoc elasticsearch v9.2.0 \
  --output ./docs/changelog \
  --config ./docs/changelog.yml

# Description with placeholders
docs-builder release adhoc elasticsearch v9.2.0 \
  --description "Elasticsearch {version} release. Download: https://github.com/{owner}/{repo}/releases/tag/v{version}"
```
