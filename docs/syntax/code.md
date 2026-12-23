# Code

Code blocks can be used to display multiple lines of code. They preserve formatting and provide syntax highlighting when possible.

## Code block

Start and end a code block with a code fence. A code fence is a sequence of at least three consecutive backtick characters `` ``` ``. You can optionally add a language identifier to enable syntax highlighting.


::::{tab-set}

:::{tab-item} Output

```yaml
project:
  title: MyST Markdown
  github: https://github.com/jupyter-book/mystmd
```

:::

:::{tab-item} Markdown

````markdown
```yaml
project:
  title: MyST Markdown
  github: https://github.com/jupyter-book/mystmd
```
````

:::

::::

### Code callouts

There are two ways to add callouts to a code block: **automatic** and **explicit**. Automatic callouts are best for single-line descriptions. Numbering is handled for you, so adding or removing a callout does not require renumbering. Each description sits next to the code it annotates, making the source easier to read. Use explicit callouts when a description needs multiple lines, block-level content, or links.

You cannot combine both formats in the same code block. `docs-builder` will throw an error if both are present.

#### Automatic callouts

If a code block contains code comments in the form of `//` or `#`, callouts are automatically created. The comment must follow code on the same line. A comment on its own line is not treated as a callout.

Callout text supports inline Markdown formatting such as `` `code` ``, **bold**, and *italic*. Automatic callouts do not currently support links.

::::{tab-set}

:::{tab-item} Output

```python
api_key = ApiKey("<API_KEY>") # Set up the `api` key
client = Elasticsearch("<CLOUD_ID>", api_key) # Connect to your **Elastic Cloud** deployment
response = client.search(index="my-index") # Returns a *list* of matching documents
```

:::

:::{tab-item} Markdown

````markdown
```python
api_key = ApiKey("<API_KEY>") # Set up the `api` key
client = Elasticsearch("<CLOUD_ID>", api_key) # Connect to your **Elastic Cloud** deployment
response = client.search(index="my-index") # Returns a *list* of matching documents
```
````
:::

::::

Comments on their own line are left as-is:

::::{tab-set}

:::{tab-item} Output

```csharp
// THIS IS NOT A CALLOUT
var apiKey = new ApiKey("<API_KEY>"); // This is a callout
var client = new ElasticsearchClient("<CLOUD_ID>", apiKey);
```

:::

:::{tab-item} Markdown

````markdown
```csharp
// THIS IS NOT A CALLOUT
var apiKey = new ApiKey("<API_KEY>"); // This is a callout
var client = new ElasticsearchClient("<CLOUD_ID>", apiKey);
```
````

:::

::::

#### Explicit callouts

Add a numbered marker like `<1>`, `<2>`, etc. to the end of a line to create a callout. An ordered list with the same number of items must follow the code block. If the counts don’t match, docs-builder throws an error.

::::{tab-set}

:::{tab-item} Output

```yaml
project:
  license:
    content: CC-BY-4.0 <1>
```

1. The license

:::

:::{tab-item} Markdown

````markdown
```yaml
project:
  license:
    content: CC-BY-4.0 <1>
```

1. The license
````

:::

::::

You can have one block element between the code block and the callout list:

::::{tab-set}

:::{tab-item} Output

```javascript
var input1 = "World"; // <1>
var input2 = "Elastic"; // <2>

function render(input) {
    return `Hello, ${input}!`;
}

render(input1);
render(input2);
```

**Inputs:**

1. `World`
2. `Elastic`

**Outputs**:

1. `Hello, World!`
2. `Hello, Elastic!`

:::


:::{tab-item} Markdown

````markdown
```javascript
var input1 = "World"; // <1>
var input2 = "Elastic"; // <2>

function render(input) {
    return `Hello, ${input}!`;
}

render(input1);
render(input2);
```

**Inputs:**

1. `World`
2. `Elastic`

**Outputs**:

1. `Hello, World!`
2. `Hello, Elastic!`
````

:::

::::

##### Align callouts

You can align callouts with spaces.

::::{tab-set}

:::{tab-item} Output

```yaml
foo: 1       <1>
barbar: 2    <2>
bazbazbaz: 3 <3>
```

1. Foo
2. Bar
3. Baz

:::

:::{tab-item} Markdown
````markdown
```yaml
foo: 1       <1>
barbar: 2    <2>
bazbazbaz: 3 <3>
```

1. Foo
2. Bar
3. Baz
````
:::

::::

#### Turn off callouts

You can turn off callouts by adding a code block argument `callouts=false`.

::::{tab-set}

:::{tab-item} Output

```yaml callouts=false
project:
  license:
    content: CC-BY-4.0 <1>
```

1. The license

:::

:::{tab-item} Markdown

````markdown
```yaml callouts=false
project:
  license:
    content: CC-BY-4.0 <1>
```

1. The license
````

:::

::::

### Focus on the lines that matter

A complete example is easier to test and reuse, but its setup lines can bury the part readers came for. With the `focus` argument, the block opens on the lines you list. The other lines collapse into rows that readers select to expand in place.

To read every line at once, readers select **Full example** at the top of the block. They can copy the lines on screen, or open the copy menu to copy the full example. The line numbers keep counting from the first line of the block, and callouts in collapsed lines stay in the list with a button that shows their line.

To set the focus, list line numbers or ranges after `focus=`. Separate them with spaces, such as `focus=1-3 12-20`, because commas already separate code block arguments.

::::{tab-set}

:::{tab-item} Output

```python focus=8-10
import os
from elasticsearch import Elasticsearch

client = Elasticsearch(
    os.environ["ES_URL"],
    api_key=os.environ["ES_API_KEY"], # Read the key from your environment.
)
resp = client.search(index="books", query={"match": {"name": "snow"}}) # Full-text match on `name`.
for hit in resp["hits"]["hits"]:
    print(hit["_source"]["name"])
```

:::

:::{tab-item} Markdown

````markdown
```python focus=8-10
import os
from elasticsearch import Elasticsearch

client = Elasticsearch(
    os.environ["ES_URL"],
    api_key=os.environ["ES_API_KEY"], # Read the key from your environment.
)
resp = client.search(index="books", query={"match": {"name": "snow"}}) # Full-text match on `name`.
for hit in resp["hits"]["hits"]:
    print(hit["_source"]["name"])
```
````

:::

::::

In a console block, count the request lines and the body lines. Blank lines between requests don't count. The build fails when a range goes past the last line, and warns when the ranges cover every line.

Lines collapse only on pages that use the design-system preview, the `navigation-preview` feature flag. Other pages show every line.

### Code block substitutions

You can use substitutions to insert reusable values into your code block examples.
Check the [code blocks substitutions syntax](./substitutions.md#code-blocks) for more information.

## Inline code

Use backticks to create an inline code span.
Inline code spans are useful for short code snippets or variable names.


### Inline code in a paragraph

::::{tab-set}

:::{tab-item} Output

This `code` is inline.

:::

:::{tab-item} Markdown

````markdown
This `code` is inline.
````
:::

::::

### Inline code in a heading

::::{tab-set}

:::{tab-item} Output

## This `code` is in a heading.

:::

:::{tab-item} Markdown

````markdown
## This `code` is in a heading.
````
:::

::::

## Supported languages

Refer to [hljs-languages.ts](https://github.com/elastic/docs-builder/blob/main/src/Elastic.Documentation.Site/Assets/hljs-languages.ts)
for a complete list of supported languages. The Elastic languages are listed in [Elastic languages](#elastic-languages).

An unknown language is reported as a warning in isolated and assembler builds, and as a hint in codex builds.

### Elastic languages

These languages are specific to the Elastic stack. The `esql` highlighter comes from the [`@elastic/highlightjs-esql`](https://www.npmjs.com/package/@elastic/highlightjs-esql) package. docs-builder defines the highlighters for the others in [hljs.ts](https://github.com/elastic/docs-builder/blob/main/src/Elastic.Documentation.Site/Assets/hljs.ts).

| Language | Aliases | Use it for |
|---|---|---|
| `esql` | | [ES\|QL](https://www.elastic.co/docs/reference/query-languages/esql) queries |
| `eql` | | [EQL](https://www.elastic.co/docs/reference/query-languages/eql) event queries and sequences |
| `kuery` | `kql` | [KQL](https://www.elastic.co/docs/reference/query-languages/kql) filters |
| `console` | | Requests you can send from the Kibana Dev Tools console. Refer to [Console code blocks](#console-code-blocks). |
| `painless` | | Painless scripts |

#### ES|QL

::::{tab-set}

:::{tab-item} Output

```esql
FROM logs-*
| WHERE http.response.status_code >= 500
| STATS errors = COUNT(*) BY service.name
```

:::

:::{tab-item} Markdown

````markdown
```esql
FROM logs-*
| WHERE http.response.status_code >= 500
| STATS errors = COUNT(*) BY service.name
```
````

:::

::::

#### EQL

::::{tab-set}

:::{tab-item} Output

```eql
sequence by host.name
  [ process where process.name == "cmd.exe" ]
  [ network where destination.port == 443 ]
```

:::

:::{tab-item} Markdown

````markdown
```eql
sequence by host.name
  [ process where process.name == "cmd.exe" ]
  [ network where destination.port == 443 ]
```
````

:::

::::

#### KQL

KQL highlighting covers field names (including wildcard fields such as `datastream.*` and `@`-prefixed fields), the `AND`, `OR` and `NOT` keywords in any case, range operators, wildcards, quoted values, nested field braces, and backslash escapes.

::::{tab-set}

:::{tab-item} Output

```kql
http.request.method: (GET OR POST) AND
NOT http.response.status_code >= 500
```

:::

:::{tab-item} Markdown

````markdown
```kql
http.request.method: (GET OR POST) AND
NOT http.response.status_code >= 500
```
````

:::

::::

#### KQL range and nested fields

::::{tab-set}

:::{tab-item} Output

```kql
@timestamp >= "2021-01-01T10:00:00" AND
user:{ first: "Alice" AND last: "White" }
```

:::

:::{tab-item} Markdown

````markdown
```kql
@timestamp >= "2021-01-01T10:00:00" AND
user:{ first: "Alice" AND last: "White" }
```
````

:::

::::

#### KQL escaped characters

::::{tab-set}

:::{tab-item} Output

```kql
http.request.referrer: https\://example.com
```

:::

:::{tab-item} Markdown

````markdown
```kql
http.request.referrer: https\://example.com
```
````

:::

::::

#### Console code blocks

We document a lot of API endpoints at Elastic. For these endpoints, we support `console` as a language. The term console relates to the dev console in kibana which users can link to directly from these code snippets.

In a console code block, the first line is highlighted as a dev console string and the remainder as json:

::::{tab-set}

:::{tab-item} Output

```console
POST _reindex
{
  "source": {
    "remote": {
      "host": "<OTHER_HOST_URL>",
      "username": "user",
      "password": "pass"
    },
    "index": "my-index-000001",
    "query": {
      "match": {
        "test": "data"
      }
    }
  },
  "dest": {
    "index": "my-new-index-000001"
  }
}
```


:::

:::{tab-item} Markdown

````markdown
```console
POST _reindex
{
  "source": {
    "remote": {
      "host": "<OTHER_HOST_URL>",
      "username": "user",
      "password": "pass"
    },
    "index": "my-index-000001",
    "query": {
      "match": {
        "test": "data"
      }
    }
  },
  "dest": {
    "index": "my-new-index-000001"
  }
}
```
````

:::

::::

A request without a body is a single line:

::::{tab-set}

:::{tab-item} Output

```console
GET /_cluster/health
```

:::

:::{tab-item} Markdown

````markdown
```console
GET /_cluster/health
```
````

:::

::::

Console code blocks now support multiple API calls within a single code block. When you have multiple console commands, they are displayed as separate sections within the same block with proper visual separation:

::::{tab-set}

:::{tab-item} Output

```console
GET /mydocuments/_search
{
    "from": 1,
    "query": {
        "match_all" {}
    }
}

POST /mydocuments/_doc
{
    "title": "New Document",
    "content": "This is a sample document"
}
```

:::

:::{tab-item} Markdown

````markdown
```console
GET /mydocuments/_search
{
    "from": 1,
    "query": {
        "match_all" {}
    }
}

POST /mydocuments/_doc
{
    "title": "New Document",
    "content": "This is a sample document"
}
```
````

:::

::::
