---
name: search-relevance
description: Measure and improve the docs search with judy and the judged sets under tests-integration/Search.IntegrationTests/relevance. Use when asked to check search relevance, find why a query ranks badly, have a model grade unrated pages, review those grades, try a search change, or add a judged set. Not for editing a single page's content.
---

# Search relevance loop

The sets, the snapshots and `judy.yaml` live in `tests-integration/Search.IntegrationTests/relevance`. Read its `README.md` first: it has every command. This skill says what to do with them and where to stop.

## The loop

1. **Measure.** Run the gate tests, or `judy run` for one set and path. Know the baseline before you change anything.
2. **Triage.** `judy triage SET --target PATH --config ...` sorts every miss (stale, pending review, unjudged above, not
   retrieved, ranked low) and prints what to run next. It calls no model. Read the unjudged share first: above 25% the misses
   are suspect, so judge before you tune. `--format json` prints the same as data. Follow its `next:` lines.
3. **Judge.** `judy judge` grades pages no set rates. Always `--dry-run` first, then `--max-calls` with a small number.
4. **Review.** Decide which grades count (see the rules below). Then triage again.
5. **Diagnose** the real misses (not retrieved, ranked low): `judy diagnose --query "<query>" --max-queries 1`.
6. **Suggest.** `judy suggest --target full` for variants of the full search request. `navigation` and `api` are refused with a
   reason; use `diagnose` and `compare` for them.
7. **Change the code, then compare.** The product builds its request in `Elastic.Documentation.Search.Queries` (`Docs/HybridSearchQueryBuilder`, `Weights/DocsSearchWeights`), not
   in the template `suggest` derives. Rebuild essc, then `judy compare BASELINE.results.yaml PATH --set SET` on every set and
   path, then the gate tests. Tune on `author-written-questions`; confirm on `blind-questions`, which was never used to choose a
   weight.

## Before any command that calls the model

- Run it with `--dry-run` and read the count. A model call costs money.
- Start with a cap: `--max-calls 20` for `judge`, `--max-queries 1` to `3` for `diagnose`, `--variants 3` for `suggest`.
- Take the cluster URL and key from `DOCUMENTATION_ELASTIC_URL` and `DOCUMENTATION_ELASTIC_APIKEY`. Never print, log or write them. If they are only in user-secrets, set them for one command from a script that prints nothing.
- Say what you ran, what it cost in calls, and what it produced.

## Rules for approving grades

A grade in `{set}.llm.yaml` counts only when its `status` is `approved`. `judy review` is interactive; to apply decisions in a script, add a `status: approved` or `status: rejected` line under the entry's `grade:` line.

- Decide each grade of 2 or 3 against the set's purpose, with its rationale in hand. Leave grades of 0 and 1 pending: at `threshold: 3` they never count as a hit.
- **Approve** a page that a reasonable reader would accept as an answer to the query. **Reject** a near-miss: another product's version of the thing, a related endpoint, or a page the rationale only half-supports.
- Reject a grade whose rationale does not match the grade, and any grade you cannot justify in one sentence.
- Never approve in bulk, and never approve to make a number pass.
- Put the approvals and rejections, with a reason for each, in the PR body.
- A set that names the one page that must come first uses `threshold: 3`.

## After approving

Run the gate tests. Only the snapshots of sets whose labels changed should fail. Accept those with `SNAPSHOT_ACCEPT=1`, read the diff, and keep only the moves the approvals explain. Revert any other snapshot the run rewrites: a one-rank move in an unrelated set is index drift, not part of this change.

## Reading `suggest`

- *Better on both* is worth trying in the product code. *Better on holdout only* or a mixed win-loss count is not a result.
- A derived template tunes the shape the product gives a three-word query. A variant that wins on `full` can still lose on another set or on long questions, so run the gate tests and `judy run` on every set before you keep a change.
- Do not commit the variant files `suggest` writes next to the set.

## Do not

- Commit `*.llm.yaml` grades you have not reviewed, or synthetic sets from `judy synthesize`, as gates. A synthetic set flatters search: use it to find queries worth a look.
- Lower a gate to make a test pass. Fix the search, or say that the set is wrong.
- Run the navigation or api paths through `suggest`. judy refuses them, because their request is not a faithful template. Use `diagnose` for them.
- Change a snapshot by hand. Accept it through the test run or `snap review`.

## When something fails

| Symptom | Likely cause |
|---|---|
| `judy` reports no hits for every query | `DOCUMENTATION_ELASTIC_*` unset, or the builder was not built: `dotnet build src/tooling/essc -c release`. |
| A navigation typo set scores far below its snapshot in `judy run` | judy older than 0.5.0 does not follow `retries`. |
| `suggest` stops with "The answer is not valid JSON" | A judy older than 0.5.1 reads the model's answer too strictly. Run `dotnet tool restore`. The model call is spent; run again. |
| `judy judge` labels nothing | The target did not return page text. Use `--target <path>:text=true`. |
| `path.keyword` finds nothing in a read-only query | The field is `path`. Filter in code, or match on `title`. |
