# Docs search relevance

This folder answers two questions about the documentation search: **is it any good?** and **what would make it better?** It
holds 19 judged query sets and the configuration for [judy](https://judy.nullean.net/), the tool that scores them and puts a
model to work on the misses.

The tests hold the search to its numbers. The judy commands help you find out why a query misses and whether a change helped.
If you read one page about judy first, read its [improvement story](https://judy.nullean.net/workflow/improving-search.html).

```mermaid
flowchart LR
    Run["1. Measure<br/>judy run"] --> Triage["2. Triage<br/>judy triage"]
    Triage -->|"unrated pages"| Judge["3. Judge, then a person reviews"]
    Judge --> Triage
    Triage -->|"real misses"| Diagnose["4. Diagnose<br/>judy diagnose"]
    Diagnose --> Change["5. Change the search code"]
    Change --> Compare["6. Compare<br/>judy compare, then the gate tests"]
    Compare -->|"nothing worse"| Run
```

New to judy, or want to be walked through it? Run `judy guide $R` from the repository root, after the set up below. It asks one
question at a time, says what the answer buys you, asks before every model call, and can be run again at any time because it reads the files
to see where you are.

Every judy command ends with a `next:` line that says what to run after it. Follow them. If you do not know where to start, run
`judy improve`: it reads every set and prints the steps in order, marking the ones that spend model calls or need a person.
Add `--run` to run the free steps at the start of that plan (searches only, no model call): it stops at the first step that spends
model calls or needs a person, so it runs nothing while the plan starts with a `judy review` of waiting grades.

## Set up

```bash
export DOCUMENTATION_ELASTIC_URL=...      # the docs cluster
export DOCUMENTATION_ELASTIC_APIKEY=...
dotnet tool restore                        # judy
dotnet build src/tooling/essc -c release   # builds the search request for judy
R=tests-integration/Search.IntegrationTests/relevance
```

The tests read the cluster from the `docs-builder` user-secrets (`Parameters:ElasticsearchUrl`,
`Parameters:ElasticsearchApiKey`) or from the same two variables. Run all commands from the repository root. Every judy command
passes `--config $R/judy.yaml`.

The three **targets** in `judy.yaml` are `full` (the site's search page), `navigation` (the search box) and `api` (the search
box, API type). Each is a *builder*: `essc search build-request` runs the real search code and prints the request the product
would send, and judy sends it. So the numbers match the tests, and a change to the search code shows up after you rebuild essc.

## What do you want to do?

### Find out what is wrong

Not sure which set to look at? `status` runs all of them, each against the paths its gates name, and prints one matrix with
health lines (a set whose results are mostly unjudged, a failed gate, grades waiting for review), each with the command that
fixes it. It calls no model.

```bash
dotnet judy status $R --config $R/judy.yaml
```

`judy improve` goes one step further and prints the order to work in. `judy issues` groups the real misses of every set and
path by cause and by the kind of query (names, questions, one word...), costliest first, with the `diagnose` command for each.
Both run every set and take about two minutes. Neither calls a model. Then pick a set:

```bash
dotnet judy run $R/author-written-questions.judgements.yaml --target full --config $R/judy.yaml
dotnet judy triage $R/author-written-questions.judgements.yaml --target full --config $R/judy.yaml
```

`triage` sorts every miss: **stale** (the page is gone from the index), **pending review**, **unjudged above**, **not
retrieved** (a matching problem) or **ranked low** (a ranking problem). It calls no model. Read the line about unjudged results
first. Then follow its `next:` lines.

On `blind-questions` it says 552 of 600 returned top-10 pages are unjudged (92%), and all 39 misses are **unjudged above**: the
set does not know most of what the search returns, so those misses are not yet real. Judge before you tune.

### The score looks wrong

The sets list only the few pages someone rated. A different page that also answers the question counts as a miss until someone
says so.

```bash
dotnet judy judge $R/api-first-hits.judgements.yaml --target api:text=true --config $R/judy.yaml --dry-run   # count the calls
dotnet judy judge $R/api-first-hits.judgements.yaml --target api:text=true --config $R/judy.yaml --max-calls 20
dotnet judy review $R/api-first-hits.judgements.yaml                                                          # a person approves
dotnet judy triage $R/api-first-hits.judgements.yaml --target api --config $R/judy.yaml
```

To judge several paths at once, pool them: `--target full --target api` (or `--pool` for every path in `judy.yaml`) labels the union of their
results once, so no path is scored only on pages it found itself. Pooling `full` and `api` on `author-written-questions` needs 896 labels, where
judging them separately needs 887 and 795 (`--dry-run` counts, no model call).

`:text=true` makes the builder return each page's description and body, which the model needs. Grades go to `{set}.llm.yaml`
with the model's reason, kept by query, page text, model and prompt version, so a second run asks only about what changed.

**Nothing counts until it is approved.** The tests read `RelevanceLabels.Approved`. Read each grade against what the set is
for: in a first run the model gave 2s to other products' bulk operations for the query `bulk`, and a 3 to the ML reset API for
`flush ML job`. For a set that names the one page that must come first, `threshold: 3` makes only a grade of 3 a hit
(`api-first-hits` and `navigation-first-hits` do). The first approved grade changes the snapshot header to `labels: human+llm`
and adds `scorecard_human`, the human-only scores. The snapshot then fails until you accept it (`snap review`, or
`SNAPSHOT_ACCEPT=1` for the run); read the diff, which shows which queries moved.

With hundreds of grades, find out where the model can be trusted before you read them all:

```bash
dotnet judy review $R/api-first-hits.judgements.yaml --calibrate       # review a sample, see agreement per grade
dotnet judy review $R/api-first-hits.judgements.yaml --approve-grade 0 # only once judy says that grade is safe
```

A grade is safe once you reviewed 10 of it and agreed with 95%. Expect 0s to qualify first and 2s and 3s not to: read those.

### One query ranks the right page too low, or misses it

```bash
dotnet judy diagnose $R/navigation-first-hits.judgements.yaml --target navigation --config $R/judy.yaml \
  --query "Output plugins for Logstash" --max-queries 1 --dry-run
```

Drop `--dry-run` to send it (one model call). The model sees the request, what came back and the judged pages that did not,
and writes `{set}.{target}.diagnosis.md`. It names clauses that likely decide the order. **Treat it as a lead:** check each
claim against the request (`{set}.{target}.requests.jsonl` has the one judy sent) and the code (`HybridSearchQueryBuilder`,
`DocsSearchWeights`, both in `src/services/search/Elastic.Documentation.Search.Queries`) before you act.

### I changed the search. Did it help everywhere?

`judy experiment` does the steps below for every set and path at once and keeps the reasons in a journal:

```bash
dotnet judy experiment start "what you are about to change" $R --config $R/judy.yaml
# change src/services/search, then: dotnet build src/tooling/essc -c release
dotnet judy experiment check $R --config $R/judy.yaml
dotnet judy experiment adopt $R --config $R/judy.yaml --note "why"     # or reject --note "why it failed"
```

`check` pairs every query with itself and blocks on a significant drop (p < 0.05), a gate that now fails, or a search that
failed. `adopt` makes the new results the baselines. Both write `$R/.judy/journal.md`, the record of what was tried: read it
before you try an idea. `.judy/experiment/` holds the runs while one is open, and git ignores it. The manual way, set by set:


1. Before the change: `dotnet judy run $R/<set>.judgements.yaml --target <path> --config $R/judy.yaml`. The results file it
   writes is the baseline.
2. Change one thing in `src/services/search`, then rebuild: `dotnet build src/tooling/essc -c release`.
3. `dotnet judy compare $R/<set>.<path>.results.yaml <path> --set $R/<set>.judgements.yaml --config $R/judy.yaml`. Read better,
   same and worse, then `most regressed`. A better mean can hide queries that got worse.
4. Do it for every set and path: a fix for one often hurts another.
5. Run the gate tests:

```bash
dotnet test --project tests-integration/Search.IntegrationTests --treenode-filter "/*/*/SearchRelevanceSetTests/*"
```

A gate that does not hold fails the test. A move within noise passes and writes a received file for `snap review`. A
significant drop, a changed query list or a failed search fails.

**Which set to tune on.** The weights were chosen on `author-written-questions`. `blind-questions` was never used to choose a
weight, so it is the honest check: tune on the first, confirm on the second, and never tune on the second.

### Try variants of the full search request

```bash
dotnet judy suggest $R/author-written-questions.judgements.yaml --target full --config $R/judy.yaml --variants 3 --dry-run
```

judy derives a template from the `full` builder, asks a model for variants, runs each on the whole set and measures it on
queries the model did not see. It prints a verdict per variant: *better on both*, *better on holdout only*, *no gain* or *likely
overfit*, and writes each as a JSON file next to the set (delete the ones you do not keep). `navigation` and `api` are refused
with a reason: `navigation` builds a different request for a one-word query, and `api` splits the query into words. For those,
use `diagnose` and `compare`.

A variant is a proposal. Make the change in the product code, then follow the steps above.

### Try other weights

```bash
dotnet judy tune $R/author-written-questions.judgements.yaml --target full --config $R/judy.yaml
```

Each path declares the weights of its own query as `knobs:` in `judy.yaml`, and the code that reads them is in the project
`Elastic.Documentation.Search.Queries` (`src/services/search/`). `tune` tries each listed value, one knob at a time, on 70% of the
queries, and takes one only when its gain is clearly more than noise (paired test p below 0.10) and it also holds on the 30% it did
not see. No model call, and it changes nothing: the output is a proposal, to be tried with `judy experiment`. Tune on
`author-written-questions`, confirm on `blind-questions`.

| Target | Weights (record, defaults) | Knobs listed | Also settable |
|---|---|---|---|
| `full` | `SearchWeights`, `DocsSearchWeights` | `lexical`, `title_boost`, `title_prefix`, `tie_breaker` | `title_semantic`, `summary_semantic`, `exact_title`, `title_typo` |
| `navigation` | `NavigationWeights`, `LexicalWeights` | `title_prefix`, `body_best_fields`, `url_match`, `phrase_in_body`, `endpoint`, `navigation_depth`, `section_reference` | `navigation_toc`, `section_getting_started` |
| `api` | `ApiWeights`, `ApiLookupWeights` | `operation_word`, `whole_title`, `title_named`, `group_word`, `field_name`, `body_word`, `specificity` | the other 16 names in `ApiWeights.Names` |

Each path reads its own weights, and the names are checked per path: `title_prefix` is a weight of `full` and of `navigation`, and
`essc` answers an error line for a name the path does not have, so a typo shows. Two things to know:

- A query that reads as a sentence is fused on `navigation` too, and takes the weights of `full`. The `navigation` weights move the
  keyword-style queries.
- The order between the `api` weights matters more than their values (see the comments of `ApiLookupWeights`). `essc` refuses a set
  that breaks one, naming the rule, and `tune` skips that value. Tuning `not_deprecated` or `field_name_prefix` alone always breaks
  the rule that keeps them level, so they are not listed, and `same_api` only counts on an API page, which no judgement set has.

Tried on 2026-12-07 (`api-first-hits` on `api`, `keyword-style-queries` on `navigation`): no value was clearly better on both the
training and the held-out queries, so the weights are at a local optimum for those sets. That is a measurement of those sets, which
judge few pages (see `judy status`), not a claim that no better weights exist.

### A first set for a thin area

```bash
dotnet judy synthesize corpus.ndjson --id path --title title --text text --max-docs 12 --name my-area \
  --output $R/my-area.judgements.yaml --config $R/judy.yaml --dry-run
```

`corpus.ndjson` is one JSON object per line with the page's `path`, `title` and text. The queries come from the pages' own
words, so a synthetic set flatters the search. Use it to smoke-test an area and to find queries worth a closer look, and add
people's judgement before you gate on it.

### Add a query

A search went wrong and you want that query held from now on. Add it to `contributed-queries`, a set with no gates: adding a
query there changes no other set and no snapshot. Name the page that should answer it by its path, which is the page's URL on
elastic.co from `/docs` on, for example `/docs/api/doc/elasticsearch/operation/operation-bulk`.

**You know the page.** judy looks the path up in the index first, and refuses one that is not there (a page added since the last
index build is not there yet):

```bash
dotnet judy add "bulk api" --set $R/contributed-queries --match /docs/reference/elasticsearch/rest-apis/bulk --config $R/judy.yaml
```

**You do not know the page.** Leave `--match` out. judy writes the query, runs it on the paths and lists the pages they return, with
the rank each path gave. Pick the right page and run the command again with `--match`:

```bash
dotnet judy add "how do I rotate an api key" --set $R/contributed-queries --target full --target navigation --config $R/judy.yaml
```

The list holds only what the paths return, so a right page that none of them retrieves is not in it. That is itself a finding:
the search does not find the page. To have a model grade the pages instead, count first, then ask a person to review:

```bash
dotnet judy judge $R/contributed-queries.judgements.yaml --pool --query "how do I rotate an api key" --config $R/judy.yaml --dry-run
```

Then see where the page ranks with `dotnet judy run $R/contributed-queries.judgements.yaml --target full --config $R/judy.yaml`. The
tests run only the sets that have gates. To hold this set in them, add a `gates:` block to the file (see `page-titles-as-written`),
run the tests, and accept the new snapshot (`snap review`, or `SNAPSHOT_ACCEPT=1` for the run). Keep the gate loose: a query added
later must not fail it.

### A set from real searches

If you have a log of what people searched (one query per line, or `query<TAB>count`), start from that. Real queries beat
synthetic ones.

```bash
dotnet judy import queries search-log.txt --name site-searches --max 200 --min-count 2 \
  --output $R/site-searches.judgements.yaml
```

The set has the queries and no judgements, so nothing scores yet. Run `judy judge` with `--dry-run` for each path, then
`judy review`, as in [the score looks wrong](#the-score-looks-wrong). Look through the log first: queries can hold personal data.

## For an agent

The `search-relevance` skill (`.claude/skills/search-relevance`) carries these steps and the rules: count before you spend, never
approve grades, treat a diagnosis as a lead. `judy triage --format json` prints the misses and the next commands as data. An agent never runs `judy guide`, which needs a person; if one must, `judy guide --no-input` never reads stdin, takes the defaults and stops where a person is needed.

## The sets

| Set | Queries | What it is for |
|---|---|---|
| `author-written-questions` | 98 | natural-language questions from page titles and summaries; the weights were chosen here |
| `blind-questions` | 60 | questions an agent wrote for random pages; never used to choose a weight |
| `agent-style-queries` | 80 | what an agent writes for the public `search_docs` tool |
| `keyword-style-queries` | 80 | one to four words, as a person who half remembers a title |
| `natural-language-questions` | 20 | docs-wide questions, as the full search and the MCP see them |
| `exact-titles` | 144 | pages with a unique title, queried by that title |
| `page-titles-as-written` | 14 | titles typed as they are |
| `titles-half-typed` | 12 | titles cut to about 60%, picked where the semantic children alone missed |
| `titles-truncated-40`, `-60`, `-80` | 116, 134, 141 | titles cut to 40, 60 and 80% |
| `titles-missing-a-word`, `titles-two-words-swapped` | 110, 140 | a word dropped, or two neighbours swapped |
| `titles-with-a-typo`, `titles-with-a-leading-typo` | 141, 141 | one typo, or a dropped or swapped first letter |
| `titles-with-a-typo-hand-picked` | 12 | typos the search box finds nothing for until it retries |
| `navigation-first-hits` | 43 | short queries typed in the search box, with the page that must come first |
| `api-first-hits` | 88 | API reference queries, with the operation that must come first |
| `contributed-queries` | 0 | queries added with `judy add` when a search went wrong; no gates yet |

## Files

| File | What it is |
|---|---|
| `*.judgements.yaml` | A judged set: the queries, the pages that answer each, and the gates a search path must hold. |
| `*.llm.yaml` | Grades a model wrote for pages nobody rated. Pending until a person approves them. |
| `judy.yaml` | judy's configuration: the cluster, the model (`eis`, a chat-completion endpoint on the docs cluster) and the three builder targets. |
| `*.results.yaml`, `*.requests.jsonl`, `*.diagnosis.md` | What judy writes when you run it by hand: the scores, the requests it sent, a diagnosis. Git ignores them. |
| `../.snapshots/relevance/` | The verified rank of each query's first good page, per set and search path. |

A **gate** is the lowest score a search path may have on a set. `GET _inference/_all` lists the chat-completion endpoints; set
`inference_id` in `judy.yaml` to use another.

## Costs and limits

- **Model calls cost money.** `judge` sends five pages per call, `diagnose` one call per query, `suggest` one call, `synthesize`
  one call per page. Every command has `--dry-run`, which counts and sends nothing. `judge` has `--max-calls`.
- **Secrets.** Keys come from variables or user-secrets and never go into files. judy does not print them.
- **Retries.** The navigation path retries with typo tolerance when a page comes back empty. The builder returns the retry as
  `retries`, and judy follows it, so a typo set scores as the product does.
- **The `mcp` gate** of a set is held by the MCP project's own test, which has the tool to call.
- **Not in CI.** The integration job is off, so these commands run on your machine.
