# Constraints conventions: what a loader hides, and how the model shows it

A loader may trim, default, coerce, drop or collapse what a file wrote. The build keeps using the result; the model additionally records what was hidden, so a rule can say "the file wrote X". The loader's behaviour never changes. All of this is AOT-safe: the loader already walks the nodes, no reflection.

| The loader... | The model keeps | Rule reads |
| --- | --- | --- |
| drops keys it does not read | `IReadOnlyList<string> UnknownKeys` on the record built from that mapping, in the order written. Filled with `UnknownYamlKeys.Of(written, known...)` (Configuration/Converters). `[IgnoreEquality]`. | `Each` over the keys, one violation per key, Warning |
| coerces text into a bool or an enum (invalid text falls back to a value) | `<Member>Raw` (`string?`), the text as written; null when the model was not loaded from a file. `[IgnoreEquality]`. | the raw text parses, e.g. `Enum.GetNames<T>().Contains(raw, OrdinalIgnoreCase)` |
| defaults, trims or normalises a value | `Nullean.Entities.Authored<T>` when the member may change type; otherwise the same `<Member>Raw`. | `Raw` against the form the build expects |
| chooses between files | `SourceFileName` (`string?`) on the model | the name |
| collapses duplicate keys of a dictionary | a `DuplicateKeys` list, filled where the dictionary is built | `Unique` |
| throws on bad input | nothing: the load fails with the loader's message, there is no model. | none |

Rules for the pieces:

- A raw/unknown field never takes part in equality (`[IgnoreEquality]`) and has a default, so code that builds the model by hand needs no change and a hand-built model breaks no rule (null raw is "not authored").
- A rule about something the loader already reports (a diagnostic, an exception) is not added: one report only.
- A default that is the dominant idiom of the shipped files is not a violation; the field is not added.
- Severity of a new rule on a silent coercion is Warning, unless the catalogue says otherwise.

## Where rules live

Rules are declared as one chain, `Constraints<T>.Define`, in a static `ConstraintSet<T>` field. The generator reads the chain and gives the type its set; the chain is the only list of rules, so there is nothing to keep in sync. A rule that needs a factory the chain has no method for goes in with `Add(rule, "id")`: `Check`, `EachCheck`, `MonotonicPerKey`, `Each` with a message per item (the chain's `Each` takes one fixed message), and `Relation.Unique`. Use `Relation.Unique` rather than the chain's `Unique` where a generator builds the type: only the relation tells `GenAuto.From(set)` to generate distinct keys, so the chain form makes `AutoTest` fail on generated duplicates. Reach for the chain method whenever one fits; changing a message to make it fit is a behaviour change, not a refactor.

```csharp
[Constraints]
public sealed partial record Widget(string Name, int Size)
{
	private static readonly ConstraintSet<Widget> Rules = Constraints<Widget>.Define
		.Must(w => w.Size > 0, "A widget has a size.")
			.Configure(rule => rule.Describe("A widget with no size cannot be placed."))
		.Add(Constraints<Widget>.Check(w => NameProblems(w)).Describe("A widget name is one word."), "name-is-one-word");
}
```

The chain declares the rule's id, severity (`Configure(rule => rule.WithSeverity(...))`) and `Describe` text (the `G77`/`M96`-style code goes at the start of it). Order is the order of the chain, and reports follow it.

- **Ids.** `Must`, `Each`, `Unique`, `Monotonic` and `Idempotent` derive the id from the message or the members (`as-configuration-checkout-idempotent`), and the generator writes every id it can read as a constant (`Widget.Ids.NameIsOneWord`). Code and tests name a rule by that constant, not by a string. A message that reads as a sentence makes a poor id and changes when someone rewords it: pin it with `.Configure(rule => rule.Named("source-files-present"))`. An `Add` takes its id as an argument.
- **On the record, or in a static class.** A record with a few rules (up to about three) whose helpers are small declares the chain on itself, as a `partial` record tagged `[Constraints]`: the generator adds `Widget.Constraints` and `IHaveConstraints<Widget>`, so the record writes neither. A set with many rules, one shared by several types, one whose helpers other code calls, and every stage or wrapper set (`AuthoredBundle`, `BundleToRender`, `EntryToBundle`, a docset stage, a catalog pair) keeps a static class, `[Constraints<Widget>] static partial class WidgetConstraints`, holding the chain and generating `WidgetConstraints.All`; the record then points at it:

```csharp
public sealed record Widget(string Name, int Size) : IHaveConstraints<Widget>
{
	public static ConstraintSet<Widget> Constraints => WidgetConstraints.All;
}
```

- **Nested values** are checked by default. Opt out with `ValidateNested = false` or `[ConstraintIgnore]`, as the docset stages and the catalog pair wrappers do.

Everything that checks a record reads `T.Constraints`. There is no way to pass another set, and no `ConstraintSet.Merge/From/Pair` outside the domain.

**The ban.** `BannedSymbols.txt` (Microsoft.CodeAnalysis.BannedApiAnalyzers, rule RS0030, wired in `src/Directory.Build.props`) makes the rule-authoring API a compile error in every `src` project except `Elastic.Documentation`: `Constraints<T>`, `Relation`, `Tree`, the static `ConstraintSet`, and running a set by hand (`Report`, `Validate`, `Validated`, `Ensure`, `Check`). Tests are exempt. If you think a loader or service needs a rule, add it to the `*Constraints` class instead. `ConstraintSet<T>.Apply`/`ApplyDetailed` stay allowed: they are the checked form of an operation. The one sanctioned runner is `Check` (below), which lives in the domain assembly, so no project suppresses RS0030.

## Rules never list a record's members by hand

A rule, converter or output that must visit every key of a record (the `applies_to` keys, for one) does not write the keys out. The record owns one enumeration (`ApplicableTo.Entries`, backed by the one table `ApplicabilityKeys.All`), and every consumer goes through it, so adding a key to the record means adding it to the table and nothing else. A reflection test pins the table to the record's members (`ApplicabilityKeyTableTests`): a member added without a descriptor fails with the member's name. Readers that must keep their own dispatch (the YAML reader reports in the order it reads) are held to the table by a test per key (`ApplicabilityKeyReadersTests`). Tests may use reflection; product code stays reflection-free.

## Stages are types

A rule that holds only at one stage (a published entry versus one being authored) is not an option on a loader. Each stage is its own record with its own static `Constraints`, and a C# 15 `union` names the stages, so a switch must handle every one (CS8509, an error in `src`):

```csharp
public sealed record DraftWidget(string Name) : IHaveConstraints<DraftWidget> { /* Constraints => DraftWidgetConstraints.All */ }
public sealed record PublishedWidget(string Name, string Description) : IHaveConstraints<PublishedWidget> { /* ... */ }
public readonly union WidgetStage(DraftWidget, PublishedWidget);
```

A union is a struct that wraps its case: read the case through `.Value`, and write `OfCase`-style helpers rather than `OfType` over unions. A rule about two aggregates is a wrapper record with its own `Constraints`.

## Loaders: declared once

A loader is declared as a static `Loader<TDto, T>` and has one entry, `Load(text, file)`, returning a `LoadResult<T>`:

```csharp
internal static class SearchLoader
{
    public static readonly Loader<SearchDto, SearchTuning> Yaml = Loader.For(
        parse: (text, file) => ReadDto(text, file),   // the only code that touches the DTO
        map:   (dto, context) => ToRecord(dto, context));   // DTO -> record; own findings go to context.Warn / context.Hint
}
```

- `parse` and `map` are the only steps. Findings made in `map` go to the `MapContext` the loader creates per load, so they cannot be lost or reordered, and are kept (first) when a later step throws.
- The record is then checked once against `T.Constraints`. `errorsAreFatal: true` (the default, `Fatal.All`) makes an error an `Unreadable<T>`; `false` is legacy tech debt (see "Tolerant loads"): a tolerant-none load with no recorded justification, for a caller that reports and continues. A load that must keep a value despite mapping errors, or that may give up in `map`, uses the `Fatal` overload: see "Tolerant loads". `parse` may take the `MapContext` as a third argument (`TryParse`, only on the `Fatal` overload) when reading reports findings, such as unknown keys, before a DTO exists.
- `context.Collector` is an `IDiagnosticsCollector` over the same findings, in order, so a parser written against a collector is reused unchanged; it counts only this load's severities. `context.Error(...)` records an explicit error.
- A step that throws becomes an error finding. Its text is `describe(exception)`, declared with the loader (default: the message, so a loader keeps the text it always gave). Cancellation and out-of-memory propagate.
- `value.Check(file)` checks a record built elsewhere against its `T.Constraints` and returns the `Loaded<T>` (see "Check" below).

`LoadResult<T>` is a union of `Loaded<T>` (the value and every finding, a tolerant load may still hold errors) and `Unreadable<T>` (findings only). It is not `Nullean.Entities.Result<T>`, which is the outcome of an operation. A caller writes the findings with `result.Report(collector)` (returns the same result) and then chooses `OrThrow()`, `OrThrowIfMissing()` or a match on the case. There is no `ValueOrNull()`, `EmitTo` or `EmitErrorsTo`: a loader never hands back `T?` or `Task<T?>`, because null cannot tell "invalid, errors already reported" from "absent" and every caller would decide for itself (one fell back to the defaults and went on to delete files). A caller matches `Loaded<T>` and `Unreadable<T>` (CS8509 makes a missing case an error), or uses `is not Loaded<T> { Value: var value }` as a guard clause. A missing file that means "use the defaults" stays `Loaded(Default)`; one that must exist is `Unreadable`. `LoaderReturnConventionTests` (Elastic.Changelog.Tests) fails on a `Load*`/`Read*` method in the Configuration and Changelog assemblies that returns a nullable record or `Task<T?>`, except the listed debt, which may only shrink; tests read a result with the `ValueOrNull()` helper in `Elastic.Documentation.Testing`. Startup-critical configuration stops the process in one place, the composition root: `Loader.Load(...).Report(collector).OrThrow()` throws a `ConfigurationException` listing every error and carrying every finding.

A caller that owns a collector and has a `ConstraintReport` writes it with `collector.WriteViolations(report, file)`, which returns whether the value is usable (no errors).

`BufferingDiagnosticsCollector` holds diagnostics unfiltered, for a parser that writes to a collector whose findings a loader must return.

## Fetchers: what a fetch came to

A fetcher is a type named `*Fetcher` or `*Client`, or any type that holds an `HttpClient`, an `HttpMessageHandler` or an `IHttpClientFactory`. It never hands back a nullable payload, a `bool` plus an `out` value, a tuple with a flag or a nullable (`(T?, string?)`) or a record that pairs a flag with a nullable: each lets "the server failed" pass for "there is nothing there". It returns `FetchResult<T>` (`Elastic.Documentation/Diagnostics/FetchResult.cs`), next to `ReadResult<T>`, a union of:

- `Fetched<T>(Value)`.
- `NotFound(Description)`: the server says it does not exist (HTTP 404). Not a failure; the caller decides what no resource means.
- `Failed(Reason)`: no answer about the resource: a transport error, a timeout, a status other than success or 404, a body that cannot be read or parsed. `Reason` names the URL and the cause in plain words. `Status` holds the HTTP status when the server answered, so a retry policy reads it rather than the text.

Rules:

- `HttpFetch` (`Elastic.Documentation/Http`) is the one place that turns an HTTP exchange into a `FetchResult`. A timeout of the client (its token not cancelled) is `Failed`; cancellation by the caller's token still throws `OperationCanceledException`.
- Never classify `Failed` as `NotFound` or the reverse. Never write or overwrite on the strength of a `Failed` fetch, and a gate on a fetch fails closed.
- When many items are fetched, one failure never stops the others: it is reported with its URL and the rest carry on.
- Retries and timeouts keep their values; the retry loop reads `Failed.Status`.
- A caller that treats two cases alike says so in its own match arm. CS8509 makes a missing case an error.

`FetcherReturnConventionTests` (Elastic.Documentation.Build.Tests) scans the product assemblies and fails on a public method of a fetcher that breaks the rule, except the sorted, commented debt list in the test, which may only shrink.

## Check: a record built elsewhere

`CheckExtensions.Check<T>(this T value, string file)` is in `Elastic.Documentation/Diagnostics`, next to `Loaded<T>`. It runs `T.Constraints.Report(value)` once and returns `Loaded<T>` with the findings as diagnostics (a rule's own file wins, otherwise `file`). Loaders call it after `map`; a service calls it on a record or stage type it built itself: `new SomeStage(record).Check(file).Findings`.

- **Why it is public.** It lives in the only assembly where running a set is allowed, and the ban covers every other project, so it must be public for a service to reach it. One generic entry replaces a public wrapper per type; the type constraint `IHaveConstraints<T>` keeps it to records that own their rules.
- **What it does not do.** It takes no rule set (a call site cannot choose, add or skip a rule). It does not decide fatality: a violated Error rule still returns `Loaded<T>`, the caller reads `HasErrors` or the findings, and a loader (`Loader.For`) is what turns errors into `Unreadable<T>`. It does not write to a collector, throw, or log. It does not map or parse.
- The ban stays in force for everything else: calling `ConstraintSet<T>.Report`/`Validate`/`Validated`/`Ensure`/`Check`, or `Constraints<T>.Always`, outside `Elastic.Documentation` fails the build (RS0030).

## Tolerant loads

The default of every loader is strict: any error makes the load `Unreadable<T>`. Some loaders on `main` are tolerant: an error made while reading does not discard the value, a rule's error does, or some loads give up explicitly. A refactor must not change that, so `Loader.For(parse, map, fatal: ...)` can name it. These modes hide errors from the outcome, so they are debt, not a feature: each use is a behaviour that is meant to become strict later.

The rule is enforced by the shape of the API, not by a scan: `Fatal.All` is a value, but `Fatal.CheckErrors(because)` and `Fatal.None(because)` are factories, and `because` is required and must not be blank (`ArgumentException` otherwise). It is stored in `Fatal.Because` and shown by `ToString()`. A `because` names (1) the behaviour on `main` it preserves, (2) the snapshot or test that locks it, and (3) what the strict behaviour would be once the lock is lifted (the deferred behaviour change, to list in the PR). Nothing checks that it is true; review does.

| `Fatal` mode | Meaning | When it is legitimate | What a reader must know |
| --- | --- | --- | --- |
| `Fatal.All` (default; `errorsAreFatal: true`) | Any error, made while mapping or by the constraint check, is `Unreadable<T>`. | Always; new loaders use it. | `Loaded<T>` means no error finding. |
| `Fatal.CheckErrors(because)` | Only an error from `T.Constraints` is `Unreadable<T>`. Errors made while mapping (`context.Error`, errors written to `context.Collector`) are reported and the value is kept. | The loader on `main` reported mapping errors and continued, but its rules were always fatal, and a snapshot or test locks that. | `Loaded<T>` can hold error findings. Do not branch on "loaded means clean": use `HasErrors`. |
| `Fatal.None(because)` | An error is never fatal; the value is returned with every finding. Only a `null` from `map` or an exception is `Unreadable<T>`. | The caller on `main` reports and continues whatever the file holds (a docset). | As above, and a rule's Error severity changes nothing about the outcome. |

Other tolerant-load facts, true in every mode:

- `map` may return `null` through the `TryMap` overload: the load is `Unreadable<T>` with the findings made so far and the check does not run. Use it only where the hand-rolled loader gave up the same way.
- Findings are ordered: findings made while parsing (only with the `TryParse` form), then while mapping (`Warn`, `Hint`, `Error`, collector writes), then the check's.
- Keeping a record that holds errors differs by mode: `None` keeps it whatever the errors; `CheckErrors` keeps it only for mapping/parsing errors, an error from `T.Constraints` still discards it.
- A step that throws keeps its behaviour in every mode: `Unreadable<T>` with the findings made so far, then the described error.

```csharp
// illustrative; the names are made up
public static readonly Loader<Dto, Config> Yaml = Loader.For(
	Parse,
	Map,
	Fatal.CheckErrors(because: "main reports an unknown product and still uses the file; locked by ChangelogConfigurationSnapshotTests.Unknown_product; strict would be Fatal.All: the file is rejected")
);
```

**Legacy bool overload.** `Loader.For(parse, map, errorsAreFatal: false)` stays so existing callers do not change. It is a `Fatal.None` load without a justification (its `Because` says so): legacy tech debt, not a pattern to copy. It has no test that fails on it. New tolerant loads use the `Fatal` overload.

Tolerant loaders on the open area branches. This is a snapshot of open PRs, read from the code with `git show origin/<branch>:<path>` (read, not run), and is superseded by the `because` arguments once the area PRs merge. Each entry names the mode it maps to.

| Loader (file) | Behaviour | Maps to | Verified against |
| --- | --- | --- | --- |
| `changelog.yml`: `ChangelogConfigurationLoader.Load` (Configuration/Changelog), hand-rolled; `LoadChangelogConfiguration`, `...Required` and `...ForProfileMode` return its `LoadResult<ChangelogConfiguration>` | Errors written while reading go to a private buffer and keep the value. An error from the constraint check (`ChangelogConfigurationInCatalog`) is `Unreadable`. A parse step that returns null (the old `block:` key, or an invalid `products` block: `ParseProductsConfig`) or a `YamlException` is `Unreadable` with the findings so far. | `Fatal.CheckErrors(because)`, with a `TryMap` that returns null to give up | `origin/split/10a-changelog-config@7cbba5d34` |
| links: `LinkLoader.Manifest` and `LinkLoader.Registry` (Configuration/Loading) | Already `Loader.For(..., errorsAreFatal: false)`: text that parses always returns its record with every finding, errors included; unparsable text is `Unreadable`. Consumers go through `ReadManifest`/`ReadRegistry`, which return the value or throw the `JsonException` and never report the findings (`CrossLinkFetcher`, `LinkIndexLinkChecker`, `GitLinkIndexReader`, `LinkIndexReader`, `NavigationPrefixChecker`, `RepositorySourcesFetcher`, `CodexCloneService`). | legacy `Fatal.None` (the bool `false`) | `origin/split/05-links@c802e919b` |
| version index: `VersionIndexLoader.Json` (ApiExplorer/Model) | `Loader.For(..., errorsAreFatal: false)`: the index belongs to the CDN, so a finding never stops the render. `VersionIndexClient` reads the `LoadResult`. | legacy `Fatal.None` (the bool `false`) | `origin/split/09-codex@db5630699` (the same file is on the later area branches) |
| `docset.yml`: `DocumentationSetLoader.Load` (Configuration/Loading), hand-rolled, not `Loader.For` | Reports to the caller's collector while reading, always returns `Loaded` (the check's findings never make it `Unreadable`), and lets every exception propagate unchanged. | Would be `Fatal.None(because)`, but it cannot use `Loader.For`: a `Loader` turns an exception into a finding, and callers and snapshots depend on the exceptions. The code says so. | `origin/split/06b-docset-definition@afa300a11`, `origin/split/06c1-resolved-set@16e8b6a63` |

#### Legacy tolerant loads (no justification yet)

Every use of `errorsAreFatal: false`, read with `git grep` on each branch: `LinkLoader.Manifest` and `LinkLoader.Registry` (`Configuration/Loading/LinkLoader.cs`, `origin/split/05-links@c802e919b`, also on `09-codex@db5630699`, `10a-changelog-config@7cbba5d34` and `06b-docset-definition@a446843ce`) and `VersionIndexLoader.Json` (`ApiExplorer/Model/VersionIndexLoader.cs`, `origin/split/09-codex@db5630699`, also on the same later branches). No other use was found on those branches; other open branches were not searched. Each should move to `Fatal.None(because: ...)` when its area is next touched.

Verified strict, so not tolerant: codex (`CodexSiteLoader.Read`/`Publish` use the default mode, and `CodexConfigurationLoader` writes every error finding to the collector and is `Unreadable` on any error; `origin/split/09-codex@5a3fb0a7a`), the catalog loaders (`origin/split/02-catalog@4684ce64d`, any error is `Unreadable`) and `AssemblyLoader` (`origin/split/07-assembly@889e21471`).

Candidates, unverified (not read to the end, or not a loader in this sense; do not rely on them): `SiteNavigationLoader.GetTocMappings(string, ...)` (`origin/split/08-site-navigation@bee65f6f9`) parses leniently into a throwaway `BufferingDiagnosticsCollector` and discards its findings; `BundleLoader.LoadBundles` (`origin/split/10a-changelog-config@7cbba5d34`) is hand-rolled and takes an `emitWarning` callback; `Preloader` (`origin/split/07-assembly@889e21471`) was only searched for loader usage and has none. Add a loader to the table when it joins, with the branch and sha it was checked against.

## Operations: methods on the record, checked by the set

A change to a record is a public method that returns the record (`widget.Grow()`, `widget.Rename(name)`). The checked form is the set's own `T.Constraints.Apply(current, r => r.Grow())` (`ApplyDetailed` where "nothing happened" matters). `ApplyDetailed(...).ToDiagnostics(file)` turns the outcome into findings, including the warnings `Apply` and `Validated` drop. There is no operation wrapper class.

Operations are verified, not hand-tested: `AutoTest.For(WidgetConstraints.Instance, gen)` (Nullean.Entities.CsCheck) runs every public method returning `T` (and every one taking a single argument) against every rule, one generated test per kind of rule. A method returning `Result<T>` is not discovered. An operation that can open a state a rule forbids fails with the rule, the operation and the smallest input. The generated values must satisfy every rule, and each axis fails as vacuous when the data never reaches it: generate inputs on both sides of an idempotent operation. See `WidgetAutoTests`.

## Equality

Records holding collections or file handles compare those by reference unless told otherwise. They carry Generator.Equals' `[Equatable]` and name a comparer per member; the comparers live in `Elastic.Documentation.Equality` (`FileSystemInfoLocationComparer`: a file is its full path; `StringListEntryComparer`: dictionary entries whose values are string lists).

## Testing

Property tests use [CsCheck](https://github.com/AnthonyLloyd/CsCheck) with its **default random seed**: every run explores new inputs, so a rule or generator weakness that one seed hides is found by a later run. A failure prints its seed (`Set seed: "..." or -e CsCheck_Seed=... to reproduce`), and CsCheck reads the `CsCheck_Seed` environment variable to start from a given seed (`CsCheck_Seed=<seed> mise run test`). `AutoTest` defaults to a fixed seed, so a test passes one explicitly with `.Seed(RunSeed.Value)`: random per run, or `CsCheck_Seed` when set; its failure prints a `.Seed("...")` to replay.

Never pin a seed in a test. **Every bug a property test finds gets a pinned regression case**: a plain example test with the shrunk input it printed, in the same class, so the fix cannot regress and nobody has to rediscover it by luck. Each property test carries a doc comment with the law and the consequence if it is broken, because a generated input is invisible and the comment is the only place a reader learns what is guaranteed.

`DomainPurityTests` lists the bounded-context namespaces of the domain model: they hold data, not machinery (no YAML, logging, diagnostics collectors or raw `System.IO` handles). A change that adds a namespace adds it to that list.
