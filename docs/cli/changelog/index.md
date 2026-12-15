The `changelog` commands manage a file-per-change workflow that produces release notes with a consistent layout across all your products. Each developer creates a small YAML file per pull request; the release notes workflow bundles those files for a release.

## Typical workflow

1. **Configure** — create `docs/changelog.yml` with label mappings and bundle profiles: `docs-builder changelog init`
2. **Create** — add a changelog YAML for each notable PR: `docs-builder changelog add`. For items not tied to a PR (known issues, advisories), use `docs-builder release note`.
3. **Check** — validate a pull request: `docs-builder changelog validate <pr-number>`. One command checks the labels, the entry, note and amend files, and, when you ask for them, the changelog-file and Impact/Action gates.
4. **Release** — create the bundle for a release from its GitHub release with `docs-builder release adhoc`. To change a release that has shipped, use `docs-builder release amend`.

The release notes workflows publish entries and bundles with [`changelog ci upload`](/cli/changelog/ci/upload.md). It needs S3 access and is not meant to be run by hand.

See [Changelog configuration and bundling](/data/release-notes/index.md) for the end-to-end guide.
