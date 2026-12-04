# Search relevance sets

Each `*.judgements.yaml` is a judged query set: which pages answer each query, and the gates a search path (`full`, `navigation`, `api`, `mcp`) must hold. [judy](https://judy.nullean.net/) scores a run, and the verified snapshots in `../.snapshots/relevance/` keep the rank of each query's first good page.

## Check the gates

```
dotnet test --project tests-integration/Search.IntegrationTests --treenode-filter "/*/*/SearchRelevanceSetTests/*"
```

A gate that does not hold fails the test. A move within noise passes and writes a received file for `snap review`; a significant drop, a changed query list or a failed search fails. The cluster comes from the `docs-builder` user-secrets (`Parameters:ElasticsearchUrl`, `Parameters:ElasticsearchApiKey`) or the `DOCUMENTATION_ELASTIC_*` variables.

## Have a model grade the pages nobody rated

A set lists only a few pages per query, so a good page that is not listed counts as a miss. `judy judge` has a model on EIS grade the unrated top-10 pages 0 to 3, and `judy diagnose` has it say why a query ranks badly. Both run the search through `judy.yaml`, where each search path is a `builder` target: `essc search build-request` builds the request the product sends, and judy runs it against the cluster. The model runs on the same cluster, through EIS.

```
# 0. build the request builder, and point at the cluster (the test project's secrets are not read by judy)
dotnet build src/tooling/essc -c release
export DOCUMENTATION_ELASTIC_URL=... DOCUMENTATION_ELASTIC_APIKEY=...

# 1. count first; nothing is sent. `:text=true` has the builder return each page's description and body for the model
dotnet judy judge tests-integration/Search.IntegrationTests/relevance/api-first-hits.judgements.yaml \
  --target api:text=true --config tests-integration/Search.IntegrationTests/relevance/judy.yaml --dry-run

# 2. judge, within a budget of model calls (five pages per call)
dotnet judy judge ... --target api:text=true --config ... --max-calls 50

# 3. read the grades; approve or reject each one
dotnet judy review tests-integration/Search.IntegrationTests/relevance/api-first-hits.judgements.yaml

# why do the worst queries miss? one model call per query; writes a markdown report beside the set
dotnet judy diagnose tests-integration/Search.IntegrationTests/relevance/navigation-first-hits.judgements.yaml \
  --target navigation --config ... --max-queries 3
```

The grades go to `{set}.llm.yaml` next to the set, each with the model's reason. The set is never edited. A grade is kept by query, page text, model and prompt version, so a second run asks only for what changed, and the three search paths share their grades. `GET _inference/_all` lists the chat-completion endpoints; set `inference_id` in `judy.yaml` to use another.

**Nothing counts until you approve it.** The gates read `RelevanceLabels.Approved`: an approved grade counts like a rating in the set, a pending or rejected one does not. The first approved label changes the snapshot header to `labels: human+llm` and adds `scorecard_human` beside the scores, so the snapshot fails until you accept it again (`snap review`).

Read the grades before you approve them. In a first run on `api-first-hits`, the model gave 2s to other products' bulk operations for the query `bulk`, and a 3 to the ML reset API for `flush ML job`. For a set that names the one page that must come first, a grade of 1 or 2 should not count as a hit: either reject it, or set `threshold: 3` in the set so only a 3 counts for `success@k` (nDCG still uses every grade).

`essc` returns the first request of a search path and, as `retries`, the requests the product sends when a page comes back empty (the navigation path's typo retry). Until judy follows `retries`, a `judy run` of a navigation typo set scores lower than the snapshot; the tests here do not use the builder, so the gates are unaffected.
