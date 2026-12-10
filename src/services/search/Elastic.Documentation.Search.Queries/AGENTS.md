# Elastic.Documentation.Search.Queries

How a docs search scores a query. A relevance change belongs here; the services in `Elastic.Documentation.Search` only send the
request and read the response.

| Folder | What it holds |
|---|---|
| `Docs/` | The docs-wide search and the typeahead: `SearchQueryBuilder` (lexical, semantic, endpoint and API field queries, document filter), `HybridSearchQueryBuilder` (the fused retrievers), `QueryShape` (does a query read as a sentence) |
| `Api/` | The API lookup: `ApiLookupQueryBuilder`, the role of each typed word, the token record |
| `Filters/` | Which pages a query may return, with no score: `SearchFilters` (type, section, product), `ApiFilters` (operation pages) |
| `Weights/` | Every number that scores. The constants are the product's: `DocsSearchWeights` (the fused search), `LexicalWeights` (the lexical and semantic boosts), `ApiLookupWeights` (the API lookup, with the orderings that must hold). The records are what a tool such as judy may set per request, with the constants as defaults: `SearchWeights`, `NavigationWeights`, `ApiWeights` (which refuses a set that breaks an ordering) |
| `Fields/` | `QueryFieldNames`, the index fields the queries read |

- The namespace is `Elastic.Documentation.Search.Queries`, not `Query`: `Query` would shadow the Elasticsearch client's `Query` type.
- A number in a query is a named constant in `Weights/`, never a literal in a builder, so that a tool such as judy can find it and a
  change to it shows up as one line.
- A change to a query changes snapshots in `tests/Elastic.Documentation.Api.Tests`, and the requests `essc search build-request`
  prints for the relevance sets. Run `dotnet build src/tooling/essc -c release` and see `tests-integration/Search.IntegrationTests/relevance/README.md`.
- The builders are pure: no I/O, no clock, no client. Keep it so; the tests and judy build requests against no cluster.
- A new weight is a constant, a property of its record with the constant as default, a name in the record's `Names` and `From`, and a test that the default equals the constant. `SearchQueryConfiguration` carries the records to the builders.
