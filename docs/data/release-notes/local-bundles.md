# Create a bundle locally

:::{important}
This page is for experts. Automation cuts every release bundle, and you don't need to run these commands in day-to-day work.
:::

Use a local bundle only when the automation fails and you must publish a release, or to test your configuration before you rely on it.

## Create a bundle for a GitHub release

[`release adhoc`](/cli/release/adhoc.md) fetches a release from GitHub, resolves the PRs merged between the previous tag and this one, and writes the bundle. It needs `GITHUB_TOKEN` or an active `gh` login.

```sh
docs-builder release adhoc elastic/apm-agent-dotnet v1.34.1
```

Use `latest` instead of a tag to bundle the most recent release. The product and lifecycle come from the repository name and the tag.

## Publish the bundle

A bundle is published when it's uploaded. The workflows upload bundles for you. If you must upload one yourself, refer to [`changelog ci upload`](/cli/changelog/ci/upload.md). It needs S3 access.

## Test your configuration

To see what a release would contain, write the bundle to a temporary directory with `--output` and read the files. Nothing is uploaded unless you upload it.

## Backfill old releases

[`changelog admin backfill`](/cli/changelog/admin/backfill.md) creates changelog files for releases that shipped before you onboarded. Maintainers use it during migration.
