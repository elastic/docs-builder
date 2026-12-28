---
navigation_title: Fake worlds
---

# Fake worlds

A fake world is a whole documentation site, generated from a seed and a size, that builds in memory. Its products, repositories, link registry and manifests agree with each other: every product owns a repository, every cross link points at a page and heading that exists, and the registry and manifests satisfy the same constraints as the real ones. Nothing reads the network, the registries or a clone.

Use one to try a change on a site of any size, to give a test a lawful site without writing one by hand, or to give browser journeys a site to run against.

## Spin up fake sites

`docs-fake` is a separate tool in `src/tooling/docs-fake`. It is built with the solution and never published or released, so the production `docs-builder` has no fake commands. Run it with no command to serve every fake with a landing page, or name one:

```shell
mise run fake                                    # the landing page at http://localhost:4000
dotnet run --project src/tooling/docs-fake -- --small --links chain --navigation deep
dotnet run --project src/tooling/docs-fake -- assembler --small --serve
dotnet run --project src/tooling/docs-fake -- codex --large --output .artifacts/fake/codex
dotnet run --project src/tooling/docs-fake -- isolated --extra-large --seed 7 --serve --port 4100
```

With no command the landing page is at the port, and the assembler, codex, isolated site and release notes CDN are on the ports after it (4001 to 4004). The assembled site is shaped like the real one. The narrative repository holds guide sections (`get-started`, `solutions`, `manage-data` and others, more of them in a bigger world) that are trees of folders and nested `toc.yml` files, down to 3 levels in a small world, 5 in a medium one and 8 in a large one, with `list-sub-pages` listing pages on some folders. The home page uses the `landing-page` layout with a card for each section and product. The products are mounted under `reference`, most nested below a recent product (chains of several levels) and about half of them islands; their own pages sit in a tree of named folders (`--navigation nested`, the default of `docs-fake`), and each has release notes under `release-notes/{product}`, with a few versions that come from the seed. `troubleshoot` is a narrative section too. The placement is the same for the same seed; `FakeWorld.Content.UrlPaths` says where each product is. Its links stay on the local port instead of going to elastic.co, and the codex is served at the root, as its `site_prefix: /` puts it. Pages and release notes are generated from the seeded vocabulary of `FakeText`, in memory, and built by the real assembler. Pieces of the syntax guide go on the pages too (`--syntax none|some|all`, `some` by default): about half of the pages get one to three of admonitions, dropdowns, tabs, code with callouts, tables, definition lists, math, diagrams, steppers, buttons, `applies_to` roles, keys, icons, footnotes, task lists, a CSV include and version variables, picked by the seed. With `--syntax all` the first product also holds a page for each piece at `syntax/{id}`. Some pages have layouts of their own (`--no-layouts` leaves them out): about a third of the products have a hub page with a `{hero}` as their index, the narrative has a `404.md` in the not-found layout, and some pages are reached through redirects that remap an anchor or drop them all. The versions come from the seed too (`--no-random-versions` turns that off): each versioning system is at a version between 9.0 and 9.4, and each product follows one of the stack, ECE, self-managed or ECS, so the same `applies_to` says released on one seed and planned on another. The assembled world also has OpenAPI documents (`FakeOpenApi`, left out with `--no-api` or the switch on the landing page): one small API in a small world, up to four with 40 tags each in an extra-large one, each with tags, paths, parameters, `$ref` schemas, enums, examples and deprecated operations. The narrative docset declares them with `api:` for products of the world, `assembler.yml` turns on `assembler-api-explorer`, the navigation gets an `APIs` section with `floating: api`, and the build reads the version index and the specs through an in-memory `VersionIndexClient` (`AssemblerBuildSeams.VersionIndexClient`), so nothing is fetched from the public distribution. They are at `/docs/api/{key}`, for example `/docs/api/elasticsearch`. `FakeSyntax.Pieces` lists the syntax pieces, and a test fails when a directive of the renderer has no piece and no reason in its list of exceptions. With `--navigation-preview`, or the checkbox on the landing page, the site is built with the `NAVIGATION_PREVIEW` feature flag on, from a generated `navigation_preview.yml` that groups the same pages into the Guides, Reference, Troubleshoot and Release notes sections of the top bar. The landing page is made of the design system's own components and links to the style guide, the component states and the component guide, which `docs-fake` hosts the way `docs-builder serve` does. The form on the page rebuilds all of them with a different size, seed, link topology, navigation shape, `applies_to` or fault. A rebuild runs in the background: each card shows its site as queued, building or built, with the time taken and the number of files, and the page swaps the cards in place while `/status` is polled. The old site stays served until its new one is ready, and starting another rebuild cancels the one under way. The codex, the isolated site and the CDN use the same world without links between products, which they cannot resolve.

Each named command generates the world, builds it with the real build (the assembler, the codex or the isolated build), serves it from memory with `--serve`, and writes it to a folder with `--output`. It exits with 1 when the build reports an error.

| Option | Meaning |
|---|---|
| `--small`, `--large`, `--extra-large` | Size of the world. The default is medium. |
| `--seed` | The same seed always gives the same site. |
| `--links` | `mesh` (default), `chain`, `hub`, `clusters`, `islands`. Assembler only. |
| `--navigation` | `nested` (default), `flat`, `wide`, `foldered`, `deep`, `realistic`. |
| `--versioned` | `applies_to` that changes from page to page. |
| `--broken` | `danglingcrosslink`, `missinganchor` or `badredirect`. Assembler only. |
| `--syntax` | `none`, `some` (default) or `all`: pieces of the syntax guide on the pages. |
| `--no-api`, `--no-layouts`, `--no-random-versions` | Leave out the OpenAPI documents, the hub, not-found and redirect pages, or the versions from the seed. |
| `--output` | Also write the site to this folder. With no command, `all` writes every site and a manifest. |
| `--in-memory`, `--scratch-fs` | `assembler` only: where the build writes the pages. `--in-memory`, the default, keeps them in memory. `--scratch-fs` writes them to a temporary folder that is deleted at the end. An extra-large world always uses the scratch folder, because its pages are too big to keep, and refuses `--in-memory`. |
| `--serve`, `--port` | Serve the site from memory. |

| Size | Products | Pages per repository |
|---|---|---|
| small | 3 | 4 |
| medium | 10 | 12 |
| large | 40 | 40 |
| extra-large | 150 | 120 |

`assembler` runs the real clone step first: the fake link index names the commits and a fake git writes the files of every repository, as `InMemoryAssemblerSite.BuildViaCloneAsync` does in a test. `codex` and `isolated` leave out the links between repositories, which neither build resolves.

## Fake release notes

`docs-fake changelog` serves a release notes CDN for the products of a world: `/bundle/{product}/registry.json` and `/bundle/{product}/{version}.yaml`, as the real CDN does. Each product has `--releases` releases (`9.1.0` and on) of `--entries` entries. `--products elasticsearch,kibana` adds products by id, for a build that checks them against `products.yml`.

```shell
dotnet run --project src/tooling/docs-fake -- changelog --small --products elasticsearch --serve
DOCS_BUILDER_CHANGELOG_CDN=http://localhost:4200 docs-builder
```

A docset that declares `release_notes: - product: elasticsearch` then renders the generated entries. In a test, `FakeChangelogRegistry.For(world)` gives the same files and a message handler to hand to `ReleaseNotesFetcher`.

`FakeGitHub.For(world)` is the GitHub side: every product has an `elastic/{product}` repository with merged pull requests, each linking an issue. Its handler answers `/pulls/{n}`, `/pulls/{n}/files` and `/issues/{n}`, so the changelog services (`GitHubPrService` and the others that take a `GitHubApiTransport`) run against a world with no network and no token. There is no CLI command for it: the commands build their own transport.

A test that only needs the answers takes `FakeGitHub.CreatePrService()` instead: the same pull requests behind `IGitHubPrService`, with no HTTP. How the real service asks GitHub (REST for a pull request, GraphQL for whether numbers exist) stays its own detail, so the fake needs to know neither. A test checks that it answers like the real service over the handler.

`FakeGitHub.CreateReleaseService()` is the same for releases behind `IGitHubReleaseService`: every product's repository has `releasesPerProduct` releases (`v9.1.0` and on, the versions `FakeChangelogRegistry` publishes), each with a body that lists the repository's pull requests.

`FakeGitHub.CreateCommitRangeService()` resolves ranges between those releases behind `IGitHubCommitRangeService`: the pull requests are dealt to a repository's releases in turn (`ReleaseOf`), and a range holds those of the releases after its start up to its end, so consecutive ranges partition the repository's pull requests. A ref that is not a release is an error and no range.

`FakeGitHub.CreateSummaryProvider()` summarises those pull requests behind `IPullRequestSummaryProvider`. Every pull request body has a release note, and the even-numbered ones an impact and an action, and the real `ReleaseNotesExtractor` reads them back, so a range resolved by the fake commit range service and summarised by this provider is the whole input of the range-driven changelog flow.

`FakeGitHub.CreateCommentService()` is the sticky changelog comment behind `IGitHubCommentService`, kept in memory: a test reads `Comments` to see what a run wrote. A pull request has one comment, upserting edits it in place and keeps its node id, and a pull request that is not in the world fails the operation. Whether an edit keeps a comment minimized is the fake's own choice, not checked against GitHub.

`FakeGitHub.AddBackport(repository, original)` adds a bot-style backport pull request (title `[backport] … (#n)`, body `Backport of #n`, label `backport`) with the next number of the repository, and `CreateBackportService()` resolves it to its original behind `IGitHubBackportService`, through the body route. Pull requests that are not backports have no roots. The world has no commit graph, so the cherry-pick and commit subject routes are not modelled.

The fakes plug into the real services where those take the interface: `FakeWorldCreationTests` runs `ChangelogCreationService.CreateChangelog` over every pull request of a world's product with `FakeGitHub.CreatePrService()`, and the entries it writes carry each pull request's title, type (from its label) and URL.

`FakeWorldBundleTests` goes one step further: it bundles a release of a world with the real `ChangelogBundlingService` from the commit range between two release tags, with the world's pull request, commit range, backport and summary fakes all injected, and checks that the bundle has one entry per pull request of the range, with its title and release note, and `git_ref` of the end tag.

The bundle can then be published into the release notes registry of the same world with `FakeChangelogRegistry.Publish(product, version, yaml)` and fetched back with `ReleaseNotesFetcher`, so the flow from pull requests to the entries a docs build renders runs without GitHub or a CDN.

`FakeLinkIndex.For(world)` is the link index bucket: `link-index.json` and one `links.json` per repository, served as S3 serves them. `FakeLinkIndex.CreateReader(handler)` is the production `Aws3LinkIndexReader` over a real S3 client whose HTTP goes to the handler, so parsing and the UTF-8 rules run as in production. Use `FakeLinkIndexReader` when a test does not need the wire.

The CI services behind `docs-builder assembler content-source match` and `validate` (`RepositoryBuildMatchingService`, `RepositoryPublishValidationService`) take an optional `ILinkIndexReader`, so a test hands them `FakeLinkIndexReader` and no S3 is read. The fake assembler configuration defines `dev` and `prod`, as those services default to `dev`.

## Describe a world in a test

`FakeWorldBuilder` in `Elastic.Documentation.Fakes` keeps what you describe and generates the rest.

```csharp
var world = FakeWorldBuilder
    .Create()
    .Size(WorldSize.Small)
    .Seed(7)
    .Product("search", p => p
        .Display("Search")
        .Pages(3)
        .Folder("query-dsl", 2)
        .Page("internal.md", "# Internal\n")
        .Hidden("internal.md")
        .Redirect("old-search.md", "page-01.md")
        .AppliesTo("stack: ga 9.0")
        .LinksTo("alpha-000", "page-01.md", "section-1"))
    .Build();

var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);
```

`Build()` throws when something points at nothing: a hidden page that is not a top-level page, a redirect to a missing page, a link to a missing heading. A world that builds is a world that resolves. `FakeCodexSite.BuildAsync` and `FakeIsolatedSite.BuildAsync` build the same world as a codex or as a single documentation set.

The world's `Products`, `Content.LinkRegistry()` and `Content.LinkManifests()` are real entities, so a property test can check them against their constraints. The tests in `tests/Elastic.Documentation.Build.Tests/FakeWorldTests.cs` do this over many seeds.

## Checking that a build reaches nothing

`NoIoGuard.RunAsync` (in `tests-shared`) runs code and reports every host a real HTTP request went to past the handlers a test injected, and every file written to the real temp folder or application data folder. `FakeWorldNoIoTests` runs the assembler, codex and isolated builds under it, and the changelog creation and bundling tests run under it too.

Requests are seen two ways: the runtime's HTTP activity names every request a real handler sends, including one from a client built long before the guard, and the default proxy points at a listener that only counts. A request an injected fake handler answers is not IO. The guard finds IO that exists; it cannot prove there is none, because a raw socket is not seen. `config-runtime` below the application data folder is left out, because every `docs-builder` process on the machine writes there. Run tests that use it with `[NotInParallel]`: the proxy and the temp folder are process-wide.

## Snapshot for CI

`snapshot` builds the assembler, the codex, the isolated site and the release notes CDN and writes them below one folder, each in its own, with a `manifest.json` that says where each site starts, what its build reported and how many files sit in each folder and each type. The frontend bundle is counted apart as `assets`, so the folders describe the world. The same options write the same files, so a job can keep the folder as an artifact or diff two of them. The exit code is 1 when a build reports an error.

```shell
dotnet run --project src/tooling/docs-fake -- snapshot --small --output .artifacts/fake
```

`FakeSnapshotTests` compares the manifest of a small world and the pages a browser gets over HTTP from `MemorySiteHost` (the home page, a hub page, the API landing page, a page with syntax pieces) with verified snapshots, and checks the landing host: `/rebuild`, `/status` and the guides.

## Journeys

The journey target can serve a fake world. Run the journeys under `journeys/fake` against one of the three builds:

```shell
mise run journeys:test:fake assembler
mise run journeys:test:fake codex
mise run journeys:test:fake isolated
mise run journeys:test:fake assembler-preview
mise run journeys:test:fake isolated-preview
mise run journeys:test:fake codex-preview
```

A journey for a fake world says `# @requires env:fake`, so `docs-journeys` skips it on a real site. The journeys serve `--small --seed 1` with the defaults, so `alpha-000` and `bravo-001` have hub pages and `charlie-002` is a plain one: a change of the generator can move those, and the journeys say which page they expect. `assembler-hub` and `assembler-api` visit a hub page and the API landing page.

`assembler-preview` serves `--large --navigation-preview --seed 1` and runs the journeys under `journeys/fake-preview`: a section whose sidebar is a fragment fetched on load, a nested island with a back link, and one that clicks a row and checks that the current row is in view on load, that the page content starts at the top after the click, and that the sidebar keeps its scroll position.

`isolated-preview` and `codex-preview` serve `--small --navigation-preview --seed 1` of the isolated site and the Codex, which have no elastic.co masthead, and run the journeys under `journeys/fake-small-preview`: the docs search is inline and no search is a modal, and Ask AI is a docked panel that closes on Escape.
