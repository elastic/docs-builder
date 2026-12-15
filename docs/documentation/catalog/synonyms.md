---
navigation_title: search.yml
---

# search.yml

The [`search.yml`](https://github.com/elastic/docs-builder/blob/main/config/search.yml) file configures search synonyms and query rules used by the [Elasticsearch exporter](../../data/exporters/elasticsearch.md) across all build modes.

## Diagnostics

The assembler build checks `search.yml` once, when it reads the configuration, and reports what it finds in the build's diagnostics. Isolated builds report nothing about it: they use the configuration embedded in docs-builder, which a test checks for warnings and errors in CI. Warnings fail a `--strict` build; hints are only shown when the build shows hints.

| Severity | Finding |
|---|---|
| Warning | The tuning was read from the legacy `synonyms.yml` because there is no `search.yml`. Rename the file. |
| Warning | A query rule or a criteria has a `type` that is not `pinned` or `exclude` (rules), or not `exact`, `fuzzy` or `prefix` (criteria). It is read as `pinned` or `exact`. |
| Warning | A query rule id is used more than once, or a rule has no `rule_id`, no `actions.ids`, no criteria, or a criteria without `metadata` or `values`. |
| Hint | A synonym group has only multi-word terms. A term with a space is not a lookup key of the bidirectional synonym map used for the query-time title lookup, so the group does not affect it. The group is still published in the Elasticsearch synonym set. A group with at least one single-word term, and a term of a `=>` mapping, are not reported. |
