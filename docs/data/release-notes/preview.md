# Preview the next release

[changelogs.elastic.dev](https://changelogs.elastic.dev) shows what the next releases will say, before they ship. It covers the next unified release of the stack products and the serverless products.

An hourly automation in `elastic/docs-internal-workflows` builds the site. It bundles the commits that are in the next releases, builds the pages, and publishes them. Nobody has to trigger it.

## What the site shows

- A page for each upcoming version of every product that follows the unified release (`features.release-notes: dra`).
- For each serverless service, a `staging` page (what is on its way to production) and an `edge` page (the head of its base branch).
- A diagnostics page that lists the PRs that lack a label the repository requires, with the labels to add.

## Fix a note that looks wrong

Release notes come from the pull request, so fix the pull request:

1. Relabel the PR so that its type, product, and area are right.
1. Retitle the PR so that the title reads as a release note.
1. Edit the release note text and the `## Impact` and `## Action` sections of the description. Impact says what changes for users. Action says what they must do about it.

The next hourly build picks up the change. To keep a PR out of the release notes, give it a label that `rules.create` excludes, such as `changelog:skip`.
