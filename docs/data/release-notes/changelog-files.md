# Changelog files

A changelog file is a small YAML file that describes one change. It's optional: when a PR has no file, the release notes are [inferred from the PR](/data/release-notes/inferred-entries.md).

Most repositories don't need changelog files. A file adds work for every contributor, so don't require them unless you have a reason.

## Add a file

Create the file for a pull request with [`changelog add`](/cli/changelog/add/index.md):

```sh
docs-builder changelog add 1234
```

You can commit the file in the same PR, or in a follow-up PR. The workflow validates every file that a PR adds or changes, whether or not files are required.

## File names

A changelog file is named `{pr}.yaml` or `{pr}-{name}.yaml`, for example `1234.yaml` or `1234-fix-timeout.yaml`. The `.yml` extension works too. The number is the PR that the entry describes. It doesn't have to be the PR that adds the file, so a later PR can add the file for an earlier one. The number must be a pull request that exists in the repository.

A pull request has one file. If two files in the changelog directory start with the same number, such as `1234-a.yaml` and `1234-b.yml`, validation fails and names both files. Merge them into one file or delete all but one.

`changelog add` writes `{pr}.yaml`. The check for a file, and the require-changelog-file gate, find a file in either spelling, including one with a name suffix.

For changes that have no PR, such as known issues, use [a note](/data/release-notes/notes-and-amends.md#notes).

## When a file is uploaded

When a PR that adds a file merges to the default branch, the workflow uploads the file to the changelog store. It's stored under the first PR in its `prs` list, as `{pr}.yaml`. After that upload, any later commit may delete the file from git. Deleting it from git doesn't change the uploaded copy or any bundle that already has the entry. To drop the entry from future release notes, [ignore it](#ignore).

## Drop an entry from the release notes [ignore]

Deleting a file from git doesn't change the uploaded copy, so it doesn't remove an entry from the release notes. To drop an entry, add `ignore: true` to its file, or replace the file with this line, and merge the PR:

```yaml
ignore: true
```

The file is uploaded like any other, so it replaces the uploaded copy. Bundles, previews and the changelog store skip an ignored entry. The pull request it's for isn't inferred from its title and description either, so the release notes don't mention it. Notes can be ignored the same way. An ignored file needs no title, type or products. A bundle that already includes the entry keeps it. To correct a published release, use [an amend](/data/release-notes/notes-and-amends.md#amends).

## Require a file

To fail PRs that have no file, add the `release-notes-changelog-file.yml` workflow and enable `require-changelog-file`. The workflow then generates the file and commits it to the PR branch for you. Refer to [](/data/release-notes/onboarding.md).

For a single PR, you can run the same check locally:

```sh
docs-builder changelog validate 1234 --require-changelog-file
```

## Sections

The release note text comes from the PR description. The release reads these parts:

- A `Release note:` line or a `## Release Note` heading fills the description of the entry. Refer to [](/data/release-notes/configure-ref.md#extract) for the accepted forms.
- `## Impact` says what changes for the people who upgrade. Breaking changes need it.
- `## Action` says what those people must do. Breaking changes need it.

You can set `require-impact-action` on the workflow to fail breaking-change PRs that lack the last two. If a note looks wrong, change the PR title, the labels, and these parts of the description. Refer to [](/data/release-notes/preview.md).
