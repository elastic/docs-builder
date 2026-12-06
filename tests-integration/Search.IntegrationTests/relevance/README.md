# Search relevance: measure, judge, diagnose, improve

This folder holds the judged query sets for the docs search and the configuration for [judy](https://judy.nullean.net/), the tool that scores them and puts a model to work on the misses. The tests hold the search to its numbers. The judy commands help you find out why a query misses and try a fix.

```mermaid
flowchart LR
    Sets["Judged sets<br/>*.judgements.yaml"] --> Run["Measure<br/>tests and judy run"]
    Run --> Judge["Judge<br/>model grades unrated pages"]
    Judge --> Review["Review<br/>a person approves grades"]
    Review --> Run
    Run --> Diagnose["Diagnose<br/>why does a query miss?"]
    Diagnose --> Suggest["Suggest<br/>variants, measured on held-out queries"]
    Suggest --> Change["Change the search code"]
    Change --> Run
```

## What is here

| File | What it is |
|---|---|
| `*.judgements.yaml` | A judged query set: the queries, the pages that answer each one, and the gates a search path must hold. |
| `*.llm.yaml` | Grades a model wrote for pages nobody rated. Pending until a person approves them. |
| `judy.yaml` | judy's configuration: the cluster, the model, and the targets (`full`, `navigation` and `api`, all builders). |
| `../.snapshots/relevance/` | The verified rank of each query's first good page, per set and search path. |

A **search path** is `full` (the site's search page), `navigation` (the search box) or `api` (the search box, API type). A **gate** is the lowest score a path may have on a set.

## Setup

The tests read the cluster from the `docs-builder` user-secrets (`Parameters:ElasticsearchUrl`, `Parameters:ElasticsearchApiKey`) or the `DOCUMENTATION_ELASTIC_*` variables. The judy commands read these two variables:

```bash
export DOCUMENTATION_ELASTIC_URL=...
export DOCUMENTATION_ELASTIC_APIKEY=...
dotnet tool restore
dotnet build src/tooling/essc -c release
```

All commands below run from the repository root. `judy.yaml` is in this folder, so every judy command passes `--config`. The examples use `$R` for this folder:

```bash
R=tests-integration/Search.IntegrationTests/relevance
```

## 1. Measure

```bash
dotnet test --project tests-integration/Search.IntegrationTests --treenode-filter "/*/*/SearchRelevanceSetTests/*"
```

A gate that does not hold fails the test. A move within noise passes and writes a received file for `snap review`. A significant drop, a changed query list or a failed search fails.

To see the scorecard of one set and path, with the queries that missed:

```bash
dotnet judy run $R/blind-questions.judgements.yaml --target full --config $R/judy.yaml
```

The targets `full`, `navigation` and `api` are **builders**: `essc search build-request` builds the request the product sends, and judy runs it against the cluster. The numbers match the tests.

## 2. Judge: grade the pages nobody rated

A set lists only a few pages per query, so a good page that is not listed counts as a miss. `judy judge` has a model on EIS grade the unrated top-10 pages 0 to 3.

```bash
# count first; nothing is sent. `:text=true` has the builder return each page's description and body
dotnet judy judge $R/api-first-hits.judgements.yaml --target api:text=true --config $R/judy.yaml --dry-run

# judge, within a budget of model calls (five pages per call)
dotnet judy judge $R/api-first-hits.judgements.yaml --target api:text=true --config $R/judy.yaml --max-calls 20
```

The grades go to `{set}.llm.yaml` next to the set, each with the model's reason. A grade is kept by query, page text, model and prompt version, so a second run asks only for what changed, and the three search paths share their grades. `GET _inference/_all` lists the chat-completion endpoints; set `inference_id` in `judy.yaml` to use another.

## 3. Review: a person decides what counts

**Nothing counts until it is approved.** The tests read `RelevanceLabels.Approved`: an approved grade counts like a rating in the set, a pending or rejected one does not.

```bash
dotnet judy review $R/api-first-hits.judgements.yaml
```

Read each grade against what the set is for. The model gets near-misses wrong: in a first run it gave 2s to other products' bulk operations for the query `bulk`, and a 3 to the ML reset API for `flush ML job`. For a set that names the one page that must come first, set `threshold: 3` so only a grade of 3 counts as a hit (nDCG still uses every grade). The sets `api-first-hits` and `navigation-first-hits` do.

The first approved grade changes the snapshot header to `labels: human+llm` and adds `scorecard_human`, the human-only scores, beside the scores. The snapshot then fails until you accept it (`snap review`, or `SNAPSHOT_ACCEPT=1` for the run), and the diff shows which queries moved.

## 4. Diagnose: why does a query miss?

```bash
dotnet judy diagnose $R/navigation-first-hits.judgements.yaml --target full --config $R/judy.yaml \
  --query "Output plugins for Logstash" --max-queries 1
```

The model sees the request, what came back and the judged pages that did not, and writes a markdown report next to the set. It names the clauses of the request that likely cause the miss and what to check. It spends one model call per query. Treat the report as a lead: check its claims against the mapping and the code before you act on them.

## 5. Suggest: try variants of the request

`judy suggest` asks the model for variants of the request, runs every one against the whole set, and measures each on queries the model did not see.

```bash
dotnet judy suggest $R/blind-questions.judgements.yaml --target full --config $R/judy.yaml --variants 3 --dry-run
dotnet judy suggest $R/blind-questions.judgements.yaml --target full --config $R/judy.yaml --variants 3
```

It writes each variant as a JSON file next to the set and prints a verdict per variant: *better on both*, *better on holdout only*, *no gain* or *likely overfit*. Delete the files you do not keep; they are not for commit.

`suggest` runs on a builder target when its request makes a faithful template. judy asks the builder for its request twice, for two different queries, turns the first into a template and keeps it only if it gives the second. `full` passes, so a variant tunes the shape the product gives a query of three words. `navigation` is refused because it retries a typo as a second request, and `api` because it splits the query into words; judy says so, and `suggest` does not run on them.

A variant is a proposal, not a change. The product builds its request in code (`HybridSearchQueryBuilder`, `DocsSearchWeights`). To adopt a variant, make the change there, then run the gate tests and `judy run` on the other sets, because a variant that helps one set can hurt another.

## 6. Synthesize: a first set for a thin area

When an area has no set, `judy synthesize` has a model write queries for its pages. Each page is the answer to the queries written for it.

```bash
dotnet judy synthesize corpus.ndjson --id path --title title --text text --max-docs 12 --name my-area \
  --output $R/my-area.judgements.yaml --config $R/judy.yaml --dry-run
```

`corpus.ndjson` is one JSON object per line with the page's `path`, `title` and text. Export it with a read-only search of the index. A synthetic set flatters search, because the queries come from the pages' own words. Use it to smoke-test an area and to find queries worth a closer look, and put people's judgement into a set before you gate on it.

## Costs and limits

- **Model calls cost money.** `judge` sends five pages per call, `diagnose` one call per query, `suggest` one call, `synthesize` one call per page. Every command has `--dry-run`, which counts and sends nothing. `judge` has `--max-calls`.
- **Secrets.** Keys come from variables or user-secrets and never go into files. judy does not print them.
- **Retries.** The navigation path retries with typo tolerance when a page comes back empty. The builder returns the retry as `retries`, and judy 0.5.0 or later follows it.
- **Suggest** runs on `full` only: the navigation paths retry and the api path splits the query, so judy refuses to derive a template from them.
- **The `mcp` gate** of a set is held by the MCP project's own test, which has the tool to call.
