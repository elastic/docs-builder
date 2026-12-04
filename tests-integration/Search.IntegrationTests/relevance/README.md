# Search relevance sets

Each `*.judgements.yaml` is a judged query set: which pages answer each query, and the gates a search path (`full`, `navigation`, `api`, `mcp`) must hold. [judy](https://judy.nullean.net/) scores a run, and the verified snapshots in `../.snapshots/relevance/` keep the rank of each query's first good page.

## Check the gates

```
dotnet test --project tests-integration/Search.IntegrationTests --treenode-filter "/*/*/SearchRelevanceSetTests/*"
```

A gate that does not hold fails the test. A move within noise passes and writes a received file for `snap review`; a significant drop, a changed query list or a failed search fails. The cluster comes from the `docs-builder` user-secrets (`Parameters:ElasticsearchUrl`, `Parameters:ElasticsearchApiKey`) or the `DOCUMENTATION_ELASTIC_*` variables.

## Have a model grade the pages nobody rated

A set lists only a few pages per query, so a good page that is not listed counts as a miss. `SearchRelevanceJudgingTests` has a model on EIS grade the unrated top-10 pages 0 to 3, using the same search code as the gates and the cluster the tests already search.

```
# 1. count first; nothing is sent
JUDY_SET=api-first-hits JUDY_PATH=api \
  dotnet test --project tests-integration/Search.IntegrationTests --treenode-filter "/*/*/SearchRelevanceJudgingTests/*"

# 2. judge, within a budget of model calls (five pages per call)
JUDY_JUDGE=1 JUDY_MAX_CALLS=50 JUDY_SET=api-first-hits JUDY_PATH=api \
  dotnet test --project tests-integration/Search.IntegrationTests --treenode-filter "/*/*/SearchRelevanceJudgingTests/*"

# 3. read the grades; approve or reject each one
dotnet judy review tests-integration/Search.IntegrationTests/relevance/api-first-hits.judgements.yaml
```

| Variable | Meaning |
|---|---|
| `JUDY_JUDGE=1` | Send the pages. Without it the test only counts. |
| `JUDY_MAX_CALLS` | Calls to make for this set and path. Default 50. The count of unrated pages is in the first run's output. |
| `JUDY_SET`, `JUDY_PATH` | Only this set, only this search path. |
| `JUDY_INFERENCE_ID` | The EIS `chat_completion` endpoint. Default `.anthropic-claude-5.5-haiku-chat_completion`; `GET _inference/_all` lists the others. |

The grades go to `{set}.llm.yaml` next to the set, each with the model's reason. The set is never edited. A grade is kept by query, page text, model and prompt version, so a second run asks only for what changed, and the three search paths share their grades.

**Nothing counts until you approve it.** The gates read `RelevanceLabels.Approved`: an approved grade counts like a rating in the set, a pending or rejected one does not. The first approved label changes the snapshot header to `labels: human+llm` and adds `scorecard_human` beside the scores, so the snapshot fails until you accept it again (`snap review`).

Read the grades before you approve them. In a first run on `api-first-hits`, the model gave 2s to other products' bulk operations for the query `bulk`, and a 3 to the ML reset API for `flush ML job`. For a set that names the one page that must come first, a grade of 1 or 2 should not count as a hit: either reject it, or set `threshold: 3` in the set so only a 3 counts for `success@k` (nDCG still uses every grade).
