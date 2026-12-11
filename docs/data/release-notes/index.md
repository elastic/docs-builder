---
navigation_title: Release notes
---

# Release notes

Release notes come from pull requests. Automation builds them, and people only correct what looks wrong.

This page lists the rules. The linked pages explain each one.

- **Every change ties to a pull request.** The title, labels, and description of the PR are the source of the release note. Refer to [](/data/release-notes/inferred-entries.md).
- **A changelog file is optional.** You may commit one with a PR, or in a later PR, and it always gets validated. A shared workflow can make it required, but that adds work for every contributor. Refer to [](/data/release-notes/changelog-files.md).
- **A file is uploaded when it merges.** After that, any PR can delete it from git. Bundles, notes, and amends work the same way.
- **Without a file, the release infers the entry from the PR.** It follows backports to the original PR. Refer to [](/data/release-notes/inferred-entries.md).
- **Preview the next release at [changelogs.elastic.dev](https://changelogs.elastic.dev).** If a note looks wrong, relabel or retitle the PR. Refer to [](/data/release-notes/preview.md).
- **Automation cuts every release.** Nobody builds release bundles by hand during normal operations. Refer to [](/data/release-notes/local-bundles.md) for the expert fallback.
- **Notes can be added at any time**, including for versions that haven't shipped. Refer to [](/data/release-notes/notes-and-amends.md).
- **A published bundle never changes.** To correct a release that shipped, add an amend. Refer to [](/data/release-notes/notes-and-amends.md#amends).

## Get started

1. Decide how your repository releases and add the shared workflows. Refer to [](/data/release-notes/onboarding.md).
1. Describe your labels, products, and rules in `docs/changelog.yml`. Refer to [](/data/release-notes/configure-ref.md).
1. Write good PR titles and descriptions. Refer to [](/data/release-notes/changelog-files.md#sections).
