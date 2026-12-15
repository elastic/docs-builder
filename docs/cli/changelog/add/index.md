## Description

Create a changelog file for each pull request you pass, for example `changelog add 1234` or `changelog add 1234,5678`.
The argument is a list of PR numbers or URLs, or a path to a file with one per line.
To create one for every pull request in a promotion report, use `changelog add report <path>`.
For details and examples, go to [](/data/release-notes/index.md).

For changelogs that don't need a PR link (for example, known issues or security advisories), use [`release note`](/cli/release/note.md) instead.

## Release note extraction

Turn off extraction of release notes from PR or issue descriptions with `--no-extract-release-notes`.
By default, the behavior is determined by the [extract.release_notes](/data/release-notes/configure-ref.md#extract) changelog configuration setting. Release notes are extracted for pull requests, including those from `add report`, and for issues when using `--issues`.

## Filenames

The command writes `<pr>.yaml`, for example `137431.yaml`. The `filename` setting in `changelog.yml` accepts only `pr`; `timestamp` and `issue` are no longer supported and the configuration fails to load with either value.

An entry always belongs to a pull request. Validation accepts `<pr>.yml` or `<pr>.yaml`, with an optional name after the number (`<pr>-<name>.yml`). The number doesn't have to be the number of the PR that adds the file, so you can add the entry in a follow-up PR. For items with no PR, use [`release note`](/cli/release/note.md).

Refer to [changelog.example.yml](https://github.com/elastic/docs-builder/blob/main/config/changelog.example.yml) or [](/data/release-notes/configure-ref.md).

The numbers are extracted from the URLs or identifiers you provide or from linked references in the issue or PR body when extraction is enabled.

## Product format and resolution

The `--products` option takes the format `"product [lifecycle], ..."` where:

- `product` is a product ID that exists in [products.yml](https://github.com/elastic/docs-builder/blob/main/config/products.yml) (required)
- `lifecycle` exists in [Lifecycle.cs](https://github.com/elastic/docs-builder/blob/main/src/Elastic.Documentation/Lifecycle.cs) (optional)

You can further limit the possible values with the [products](/data/release-notes/configure-ref.md#products) and [lifecycles](/data/release-notes/configure-ref.md#lifecycles) options in the changelog configuration file.

For example:

- `"kibana"`
- `"kibana ga"`
- `"cloud-serverless, kibana"`

The `changelog add` command resolves product values in the following order:

1. The `--products` CLI option always takes priority.
1. If `pivot.products` is defined in the changelog configuration file and the PR or issue has labels that match, those products are used. Multiple matching entries are all applied. Products listed in `products.implies` for a matched product are added.
1. If `products.default` is defined in the changelog configuration file, those default products are used. This does not apply when `pivot.required` lists `products`: a PR or issue with no matching label is then an error.
1. If `products.default` is not defined and `pivot.products` maps two or more distinct products, a PR or issue with no matching label is an error. The error names the PR or issue and lists the labels to add.
1. If `--repo` is specified (or `bundle.repo` is set in the changelog configuration file), the repository name is matched against known product IDs in `products.yml` and the derived value is used.

The same order applies to `changelog add report` (after PR URLs are resolved from the promotion report), and when you pass several pull requests.

If none of these steps yield at least one product, the command returns an error.

## Feature ID resolution

The optional `feature-id` field associates a changelog with a feature flag or project.
The `changelog add` command resolves it in the following order:

1. The `--feature-id` CLI option always takes priority.
1. If `pivot.features` is defined in the changelog configuration file and the PR or issue has labels that match, that feature ID is used.
   If the PR or issue has multiple labels that map to different feature IDs, the first match is used and a warning is emitted.

When you map unreleased features in `pivot.features`, also list those feature IDs under the relevant bundle profile's [`hide_features`](/data/release-notes/configure-ref.md#bundle-profiles) setting so the entries stay commented out until the feature is ready to publish.
For more information, refer to [](/data/release-notes/local-bundles.md).

## Configuration checks

By default, the command checks `docs/changelog.yml` for a configuration file. You can specify a different path with `--config`.

If a configuration file exists, the command validates its values before generating changelog files:

- If the configuration file contains `lifecycles`, `products`, `subtype`, or `type` values that don't match the known valid values, validation fails.
- If the configuration file contains `areas` values and they don't match what you specify in `--areas`, validation fails.
- If `pivot.required` lists `areas`, a PR or issue with no matching area label is an error unless you pass `--areas`.
- If the configuration file contains `lifecycles` or `products` values that are a subset of the available values and you try to create a changelog with values outside that subset, validation fails.

In each of these cases where validation fails, a changelog file is not created.

If the configuration file contains `rules.create` definitions and a PR or issue has a blocking label, that PR is skipped and no changelog file is created for it.
For more information, refer to [](/data/release-notes/index.md).

## Fetch failures

`rules.create` label filtering and automatic `title`/`type` derivation both depend on fetching each PR or issue from GitHub.
When a fetch fails (for example, a missing or unauthorized `GITHUB_TOKEN`, a private or cross-repository reference, or API rate limiting), the affected entry **bypasses `rules.create` filtering** and is written with its `title` and `type` commented out.
Such entries later fail bundling with `missing required field: title`.

A fetch failure is an error: the command exits non-zero, so a token or rate-limit problem fails the run instead of silently producing unfiltered changelogs with missing titles.
A single summary is emitted at the end of bulk creation (for example, `3 of 225 pull request(s) could not be fetched from GitHub`).
The generated files are still written so you can inspect them.

:::{tip}
If you hit this, verify that `GITHUB_TOKEN` is set and can access every repository referenced by your PRs or promotion report, then delete the generated changelog files and re-run.
:::

## CI auto-detection

`changelog ci changelog-file generate` evaluates the pull request and sets the following environment variables for `changelog add` in the same process. `changelog add` reads them to fill in arguments not provided on the command line. You can also set them yourself when you run `changelog add` in GitHub Actions:

| Environment variable | Fills | Value |
| --- | --- | --- |
| `CHANGELOG_PR_NUMBER` | the PR argument | the pull request number |
| `CHANGELOG_TITLE` | `--title` | the `title` result of the pull request evaluation |
| `CHANGELOG_DESCRIPTION` | `--description` | the `description` result of the pull request evaluation |
| `CHANGELOG_IMPACT` | `--impact` | the `impact` result of the pull request evaluation |
| `CHANGELOG_ACTION` | `--action` | the `action` result of the pull request evaluation |
| `CHANGELOG_ENTRY_IMPACT` | `--impact` | the `entry-impact` result of the pull request evaluation |
| `CHANGELOG_ENTRY_ACTION` | `--action` | the `entry-action` result of the pull request evaluation |
| `CHANGELOG_TYPE` | `--type` | the `type` result of the pull request evaluation |
| `CHANGELOG_PRODUCTS` | `--products` | the `products` result of the pull request evaluation |
| `CHANGELOG_OWNER` | `--owner` | the repository owner |
| `CHANGELOG_REPO` | `--repo` | the repository name |

Explicit CLI arguments always take priority over environment variables.

`CHANGELOG_DESCRIPTION` has additional precedence rules related to release note extraction:

- If `--description` is provided on the command line, it always wins.
- If `--no-extract-release-notes` is passed (or `extract.release_notes: false` is set in the changelog configuration), `CHANGELOG_DESCRIPTION` is ignored.
- Otherwise, `CHANGELOG_DESCRIPTION` fills `--description` when it is not set on the command line.

`CHANGELOG_IMPACT` and `CHANGELOG_ACTION` follow the same rules: explicit `--impact` and `--action` win, and both are ignored when release note extraction is disabled. `CHANGELOG_ENTRY_IMPACT` and `CHANGELOG_ENTRY_ACTION` carry what the PR's existing entry file already holds, so they apply even when extraction is disabled and fill `--impact` and `--action` only when the other sources are empty. When pull requests are used without them, `changelog add` also derives `impact` and `action` from the `## Impact` and `## Action` sections of the PR description. For a `breaking-change` entry with extraction enabled, it fetches the PR for this even when the title, type, and products are already set. Disabling extraction, on the command line or with `extract.release_notes: false`, also drops the CI-provided values.

This allows the CI action to invoke `changelog add` with a minimal command line:

```sh
docs-builder changelog add --config docs/changelog.yml --output /tmp/staging --concise --strip-title-prefix
```
