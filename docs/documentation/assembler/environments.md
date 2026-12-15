---
navigation_title: Environments
---

# Environments

Assembler builds support multiple **publish environments** (e.g. dev, edge, staging, production), each tied to a **content source** phase that maps to a specific git branch, tag, or ref. This enables publication workflows where documentation can be previewed internally before going live.

## Publish environments

Environments are defined in `assembler.yml`. Each environment specifies a URI, path prefix, and which content source phase it consumes:

```yaml
environments:
  prod:
    uri: https://www.elastic.co
    path_prefix: docs
    content_source: current
    allow_indexing: true
  staging:
    uri: https://staging-website.elastic.co
    path_prefix: docs
    content_source: current
  edge:
    uri: https://edge-website.elastic.co
    path_prefix: docs
    content_source: next
```

| Field | Description |
|-------|-------------|
| `uri` | The base URL for the environment |
| `path_prefix` | URL path prefix for all documentation |
| `content_source` | Which content source phase to use (`current` or `next`) |
| `allow_indexing` | Whether search engines should index this environment |

## Instances

An environment can have several **instances**: sites that build from the same `assembler.yml` environment and each keep their own search index. Use them for long-lived previews, so a new preview needs no change to `assembler.yml` and no release.

Set `DOCS_INSTANCE` to name the instance. Without it, nothing changes.

```shell
DOCS_INSTANCE=pr-a \
DOCS_INSTANCE_URI=https://pr-a.preview.example \
DOCS_INSTANCE_PATH_PREFIX=docs \
docs-builder assemble --environment preview -c embedded
```

| Variable | Read by | Description |
|----------|---------|-------------|
| `DOCS_INSTANCE` | `docs-builder` assembler commands, the API and the MCP server | The instance name |
| `DOCS_INSTANCE_URI` | `docs-builder` | The absolute `http` or `https` URI the instance is served from. Defaults to the `uri` of the environment |
| `DOCS_INSTANCE_PATH_PREFIX` | `docs-builder` | The path prefix of the instance. Defaults to the `path_prefix` of the environment |

The Elasticsearch resources of an instance are named after the environment and the instance, joined by an underscore. An instance `pr-a` of `preview` uses the index alias `docs-assembler.semantic-preview_pr-a-latest`, the synonym set `docs-assembler-preview_pr-a` and the query ruleset `docs-ruleset-assembler-preview_pr-a`. Without an instance the names are those of the environment, as before.

Set the same `DOCS_INSTANCE` for `assemble`, for `assembler index`, and for the API and the MCP server next to `ENVIRONMENT`. They then agree on the names. The API and the MCP server accept the environments `dev`, `edge`, `staging`, `prod`, `preview` and `demo`. Any other `ENVIRONMENT` falls back to `dev`, so name a new site with `DOCS_INSTANCE`, not with a new environment.

An instance takes its content source and feature flags from its environment. `FEATURE_<KEY>` variables still override the flags. Whatever its environment does, an instance asks search engines not to index it and sends no Google Tag Manager or Optimizely analytics. The API of an instance does not use the cache table or the feedback indices of its environment.

A name is valid when it has 1 to 40 lowercase letters, digits and hyphens, and starts and ends with a letter or digit. An invalid name is an error.

Removing an instance does not remove its Elasticsearch resources. Delete them yourself.

## Content sources

A **content source** defines which git ref (branch or tag) a repository publishes from. Each repository in `assembler.yml` declares its own phases:

| Phase | Description | Default |
|-------|-------------|---------|
| `current` | The actively published documentation. Used by production. | `main` |
| `next` | Upcoming documentation. Used by edge/preview environments. | `main` |

By default, both phases point to `main` — this is the [continuous deployment](#continuous-deployment-default) workflow. Repositories that need to publish from a version branch can override these individually:

```yaml
references:
  elasticsearch:
    current: "9.0"
    next: main
```

## Branching strategies

Each repository chooses a branching strategy that determines how its content maps to the `current` and `next` phases.

### Continuous deployment (default)

The repository's `main` branch is continuously deployed to production. This is the simplest strategy:

- `current` → `main`
- `next` → `main`

No special branch management is needed. Every merge to `main` is published within minutes.

**Best for:** repositories where `main` always reflects the latest released state, or where unreleased changes are gated behind `applies_to` version badges.

### Tagged

A specific branch is tagged as `current`, giving you control over when new documentation goes live:

- `current` → a version branch (e.g. `9.0`)
- `next` → `main` (or the next version branch)

```yaml
references:
  elasticsearch:
    current: "9.0"
    next: main
```

**Best for:** repositories where `main` contains unreleased documentation that should not be published yet.

### Choosing a strategy

You don't need tagged branching to gate unreleased content. With continuous deployment, you can use [cumulative documentation](https://www.elastic.co/docs/contribute-docs/how-to/cumulative-docs) and `applies_to` version badges to mark content as `Planned` until the associated version is released.

Choose tagged branching only when:
- `main` regularly contains documentation for unreleased features that cannot be adequately gated with version badges
- Your release cadence requires strict control over when documentation changes go live

## CI configuration for tagged branching

Repositories using the tagged strategy need branch triggers in their CI workflows so version branches build and publish link indexes:

```yaml
name: docs-build

on:
  pull_request:
    types: [opened, synchronize, reopened]
  push:
    branches:
      - main
      - '\d+.\d+'
  merge_group: ~

jobs:
  build:
    uses: elastic/docs-actions/.github/workflows/docs-build.yml@v1
    with:
      path-pattern: docs/**
      use-release-branches: true
```

The `use-release-branches: true` flag ensures version branch pushes still publish `links.json` when needed.

## Switching strategies

Changing a repository's branching strategy is a long-term decision that impacts all documentation in that repository. The process involves:

1. Update CI workflows to include version branch triggers
2. Open a PR to `assembler.yml` specifying `current` and `next` branches
3. Verify link indexes are publishing for the new branches
4. Merge and release

Coordinate with the documentation team before switching strategies.
