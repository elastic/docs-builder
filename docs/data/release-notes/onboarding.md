# Onboard a repository

Pick the release flavour that matches how your product ships, then add the shared workflows from [`elastic/docs-actions`](https://github.com/elastic/docs-actions/tree/main/release-notes).

## Choose a flavour

| Flavour | Use it when | `features.release-notes` in `products.yml` | What cuts the bundle |
| --- | --- | --- | --- |
| Ad hoc | The repository tags a release and the release notes come from the commits since the previous tag. | omitted, `true`, or `on-release` | The `release-notes` workflow runs [`release adhoc`](/cli/release/adhoc.md) when a GitHub release is published. |
| Unified release | The product ships on the stack release train, and its release notes are built from the Daily Releasable Artifacts (DRA) build manifests. | `dra` (`prestage` is an older name for the same value) | The release automation in `elastic/docs-internal-workflows` runs `release unified bundle` for every product at once. |
| Serverless | A service promotes continuously and has no version number. | not applicable | The serverless promotion automation runs `release serverless` for each promotion. |

Nobody runs these commands by hand in normal operations. Refer to [](/data/release-notes/local-bundles.md).

## Add the shared workflows

Copy the caller workflows to `.github/workflows/` and pin them to `@v1`.

| File | Purpose | Required |
| --- | --- | --- |
| `release-notes.yml` | Validates pull requests. On a push to the default branch, uploads changelog files, notes, and amends. On a published release, builds the bundle when `bundle-on-release` is set. | Yes |
| `release-notes-comments.yml` | Explains validation results in a PR comment. | No |
| `release-notes-changelog-file.yml` | Generates and commits a changelog file for each PR. Add it only when you require changelog files. | No |

```bash
mkdir -p .github/workflows
curl -sSL https://raw.githubusercontent.com/elastic/docs-actions/v1/release-notes/release-notes.yml \
  -o .github/workflows/release-notes.yml
```

A repository that creates the tag first and publishes the GitHub release later calls `release-notes-bundle.yml` from its own release workflow, after the tag exists. Don't combine it with `bundle-on-release`. The [docs-actions README](https://github.com/elastic/docs-actions/blob/main/release-notes/README.md) has the YAML and the other options, such as `skip-drafts` and `require-impact-action`.

## Create the configuration

Run this in the repository to create `docs/changelog.yml` and the folders for changelogs and bundles:

```sh
docs-builder changelog init
```

The file maps your labels to types, products, and areas. Refer to [](/data/release-notes/configure-ref.md).

## Check the onboarding

Maintainers can check that every product that declares `dra` or `on-release` has the required workflow and configuration file in its repository:

```sh
docs-builder changelog admin validate-onboarding --products elasticsearch
```

Without `--products`, it checks every such product. It reads the repositories through the GitHub API, so set `GITHUB_TOKEN`.
