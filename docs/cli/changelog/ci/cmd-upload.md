## Description

:::{note}
This command is intended for CI automation: the release notes workflows call it with the S3 role they assume. It is not meant to be run by hand.
:::

Upload changelog entries or bundle artifacts to S3 or Elasticsearch. The command discovers `.yaml` and `.yml` files in a local directory and uploads only files whose content hash changed since the last run. Changelog entries are uploaded once under `changelog/{org}/{repo}/{branch}/{file}`, keyed by the authoring owner, repository, and branch; bundles are uploaded under `bundle/{product}/{file}`, product-scoped from the bundle YAML.

A downstream scrubber copies published objects to the public bucket and removes pull request and issue links that are not on the allowlist (unlike bundle-time `# PRIVATE:` sentinels on the private side). Those public bundles are less likely to work with [`changelog unpack`](/cli/changelog/unpack.md).

Uploading a `note-*.yml` file can cause the scrubber to create or update `{parent}.amend-notes.yaml` on the **public** bucket. This command does not write that sidecar. The command does not delete objects. There is no `changelog` subcommand that unpublishes a pool file. Refer to [](/data/release-notes/bundle.md#changelog-bundle-notes-after-ship).

To create bundles first, use [](/cli/changelog/bundle.md).
For the end-to-end workflow, see [](/data/release-notes/bundle.md).

## Requirements

### S3 uploads

When `--target s3`, you must pass `--s3-bucket-name`. The bucket must already exist in the AWS region your credentials target, and your principal must be authorized to write the object keys described in [S3 bucket structure](#s3-bucket-structure).

The command uses the **AWS SDK for .NET** (`AmazonS3Client`), not the `aws` CLI. You do not need the AWS CLI installed. Running `aws configure` is optional — it can populate `~/.aws/credentials`, but the upload command never invokes the `aws` binary.

#### AWS credentials

The SDK resolves credentials through the standard credential chain. Any of these sources work:

- Environment variables — `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, and optionally `AWS_SESSION_TOKEN`
- Shared config — `~/.aws/credentials` and `AWS_PROFILE`
- IAM instance or task role — when running on EC2, ECS, or Lambda
- OIDC-assumed role — typical in GitHub Actions CI

Missing or invalid credentials cause authentication errors when the command tries to read or write S3 objects.

#### AWS region

Set `AWS_REGION` or `AWS_DEFAULT_REGION` to the region where your bucket lives. If the region does not match the bucket, uploads fail with SDK errors.

#### IAM permissions

Your IAM policy must allow these S3 actions on the target bucket:

| Permission | Purpose |
| ---------- | ------- |
| `s3:PutObject` | Upload changelog and bundle YAML files and `registry.json` manifests |
| `s3:GetObject` | Read existing objects for ETag comparison, and with `--no-overwrite` print the remote YAML body |
| `s3:GetObject` (metadata) | HeadObject used to skip unchanged files and classify new versus replaced |

`s3:ListBucket` is not required. The command uploads to known keys derived from local file names and product IDs — it does not enumerate the bucket.

You can scope object-level permissions to the key prefixes the command writes:

- `bundle/*` (bundle YAML and `bundle/{product}/registry.json`)
- `changelog/*` (entry YAML and `changelog/{org}/{repo}/{branch}/registry.json`)

#### Local development

Export credentials and region before running the command:

```sh
export AWS_ACCESS_KEY_ID=...
export AWS_SECRET_ACCESS_KEY=...
export AWS_REGION=us-east-1

docs-builder changelog ci upload bundle \
  --target s3 \
  --s3-bucket-name my-changelog-bundles
```

#### CI

In Elastic's documentation pipeline, CI assumes an IAM role via GitHub Actions OIDC and uploads to a private S3 bucket. A scrubber Lambda then copies sanitized artifacts to the public CDN bucket. See [Changelog bundle registry and CDN delivery](/development/changelog-bundle-registry.md) for that architecture.

### Elasticsearch uploads

`--target elasticsearch` has no additional authentication setup today. The target is not yet implemented — the command logs a warning and exits successfully without uploading.

## Artifact types

Pass the artifact type as the first argument to choose what to upload:

| Value | Uploads | Default directory |
| ----- | ------- | ----------------- |
| `bundle` | Consolidated bundle YAML files | `bundle.output_directory` from `changelog.yml` and its `{product}/` folders, each profile's `output_directory` when set, or `docs/releases` |
| `changelog` | Individual changelog entry YAML files | `bundle.directory` from `changelog.yml`, or `docs/changelog` |

Keying differs by artifact type:

- **Changelog entries** are uploaded once under the authoring owner/repo/branch, regardless of how many products they list (or none). The owner is resolved from `--owner`, then `bundle.owner` in `changelog.yml`, then the git remote origin; the repo from `--repo`, then `bundle.repo`, then the git remote origin; the branch from `--branch`, then the current checkout's branch. The branch is stored verbatim, so a branch name containing `/` (for example `feature/foo`) becomes additional key segments.
- **Bundles** are uploaded once per product listed in the bundle's `products[].product` field (a bundle that declares multiple products is written under each product prefix). Amend sidecars produced from a CDN parent (`release amend /bundle/{product}/{file}.yaml`) are uploaded like any other bundle YAML.

## Upload targets

Use `--target` to choose the destination:

| Value | Status |
| ----- | ------ |
| `s3` | Supported. Requires `--s3-bucket-name`. |
| `elasticsearch` | Not yet implemented. The command logs a warning and exits successfully without uploading. |

## S3 bucket structure

For each discovered file, the command writes to:

```text
s3://{bucket}/changelog/{org}/{repo}/{branch}/{filename}   # changelog
s3://{bucket}/bundle/{product}/{filename}                  # bundle
```

Changelog entries are written once under the authoring org/repo/branch. A bundle that applies to multiple products is uploaded to multiple keys — one per product.

The command writes YAML objects only — it never writes a `registry.json`. The public
`bundle/{product}/registry.json` manifests are produced exclusively by the scrubber Lambda,
reconciled from public bucket state on the S3 events each upload emits; the
`changelog/{org}/{repo}/{branch}/registry.json` pool manifests are legacy client-authored
objects that only older CLI versions still write. See
[Changelog bundle registry](/development/changelog-bundle-registry.md).

Profile-mode and option-mode bundle files are named `{repo}-{product}-{version}.yaml` (for example `kibana-cloud-serverless-2026-08-27.yaml` and `elasticsearch-cloud-serverless-2026-08-27.yaml`) so several repositories can publish the same product and version without overwriting each other under `bundle/{product}/`. In option mode, an explicit `--output` file path (a path ending in `.yml` or `.yaml`) is used as-is. When `--output` is omitted, that `{repo}-{product}-{version}.yaml` name is written to `{bundle.output_directory}/{product}/`. When `--output` is a directory (any path that does not end in `.yml` or `.yaml`), the file is written in that directory. If the authoring repo cannot be resolved, the command warns and falls back to `{product}-{version}.yaml`, which can collide. If product or version cannot be resolved, the command warns and writes `changelog-bundle.yaml`.

:::{note}
Upload uses content-hash–based incremental transfer. Unchanged files and unchanged PR-alias markers are skipped. Re-running the same command is safe and idempotent.
If it's necessary to re-trigger downstream scrubbers without changing file content, pass `--skip-etag-check` to upload every discovered file even when its content hash matches the remote object.
The completion log reports how many objects were **new** versus **replaced**. Pass `--no-overwrite` to refuse replacements: the command skips those Puts, warns with the existing remote YAML, and exits non-zero. New objects are written with `If-None-Match: *` so a concurrent upload cannot overwrite a key that appears between HeadObject and PutObject. `--no-overwrite` cannot be combined with `--skip-etag-check`.
:::

## Options

| Option | Purpose |
| ------ | ------- |
| `--skip-etag-check` | Upload every discovered file even when its content hash matches the remote object. Each upload emits `s3:ObjectCreated`, which re-triggers the scrubber Lambda on the private bucket. Default behavior (without this flag) skips unchanged files. Mutually exclusive with `--no-overwrite`. |
| `--no-overwrite` | When a remote object already exists with different content, do not replace it. New keys are still uploaded, using a create-only S3 precondition (`If-None-Match: *`). The command warns with the existing remote YAML, reports `not overwritten` in the summary, and exits non-zero. Unchanged (ETag match) files and PR-alias markers are still skipped. A changelog that lists more than one PR also writes PR-alias markers (`link:` pointers at the extra PR numbers); `--no-overwrite` only refuses those markers when their bytes differ from the remote object, and the warning says they are pointers rather than full changelogs. Mutually exclusive with `--skip-etag-check`. |

## Configuration

Directory resolution order:

1. `--directory` — explicit override for this run (that folder only)
2. `changelog.yml` — for bundles, `bundle.output_directory`, its `{product}/` folders, and each profile `output_directory` (without `bundle.output_directory`, `bundle.directory` and its `{product}/` folders); for changelog entries, `bundle.directory`
3. Built-in default — `docs/releases` (bundles) or `docs/changelog` (changelog entries)

Each bundle directory is scanned non-recursively. The `{product}/` folders one level below the bundle output directory are added as directories of their own, because bundling writes there by default. Deeper folders are not walked, and a `{product}/` folder that is a symlink or hidden is skipped. A profile that writes under another folder is included because that path is listed as the profile's `output_directory`.

While you move to the `{product}/` layout, an old bundle at the top of the output directory and its new copy in the `{product}/` folder map to the same upload key. The upload keeps the `{product}/` copy and warns about the other one. Delete the old file.

Use `--config` to point at a `changelog.yml` file other than `docs/changelog.yml`.

## Examples

### Upload bundle artifacts to S3

Upload every bundle YAML in the default output directory (`docs/releases`):

```sh
docs-builder changelog ci upload bundle \
  --target s3 \
  --s3-bucket-name my-changelog-bundles
```

### Upload changelog entries to S3

Upload individual changelog YAML files from the default changelog directory (`docs/changelog`). Entries are written to `changelog/{org}/{repo}/{branch}/...`; pass `--owner`, `--repo`, and `--branch` when the authoring owner/repo can't be inferred from `bundle.owner`/`bundle.repo` or the git remote, or to override the current checkout's branch:

```sh
docs-builder changelog ci upload changelog \
  --target s3 \
  --s3-bucket-name my-changelog-bundles \
  --owner elastic \
  --repo my-repo \
  --branch main
```

### Override the source directory

Upload bundles from a custom folder instead of reading the path from `changelog.yml`:

```sh
docs-builder changelog ci upload bundle \
  --target s3 \
  --s3-bucket-name my-changelog-bundles \
  --directory ./docs/changelog/bundles
```

### Use a custom changelog configuration

Read `bundle.directory` and `bundle.output_directory` from a non-default config file:

```sh
docs-builder changelog ci upload bundle \
  --target s3 \
  --s3-bucket-name my-changelog-bundles \
  --config ./config/changelog.yml
```

### Refuse overwrites of existing objects

Skip PutObject when the remote key already exists with different content (for example a `{pr}.yaml` that already lists `elasticsearch` while you are uploading a `cloud-serverless` variant). New keys still upload. The command prints the existing remote YAML and exits non-zero:

```sh
docs-builder changelog ci upload changelog \
  --target s3 \
  --s3-bucket-name my-changelog-bundles \
  --no-overwrite
```
