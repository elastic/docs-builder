---
navigation_title: Every directive and role
---

# Every directive and role on one page

This page uses each directive and role once, with placeholder text. Use it to see how the components look together, to check a style change against all of them, or to copy a starting point. Each component has its own page in this guide, linked in the text where it is used.

Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.

% A comment is not rendered. Refer to [Comments](comments.md).

## Text

Plain text takes **bold**, _italic_, ~~strikethrough~~, `inline code` and [links](links.md). Press {kbd}`cmd+shift+p` to open the command palette. A heading can carry an icon, as in {icon}`gear` settings, and a sentence can name a product with a substitution such as {{dbuild}}.

Lorem ipsum[^1] dolor sit amet, with a second note.[^2]

[^1]: The first footnote.
[^2]: The second footnote.

> Sed ut perspiciatis unde omnis iste natus error sit voluptatem accusantium doloremque laudantium.

* An unordered list
  * With a nested item
* And another

1. An ordered list
2. With two items

- [x] A finished task
- [ ] An open task

Term
:   A definition for the term, as in a definition list.

Inline math reads {math}`a^2 + b^2 = c^2`, and a block follows:

:::{math}
\int_{-\infty}^{\infty} e^{-x^2} dx = \sqrt{\pi}
:::

## Admonitions

:::{note}
Lorem ipsum dolor sit amet.
:::

:::{tip}
Consectetur adipiscing elit.
:::

:::{important}
Sed do eiusmod tempor.
:::

:::{warning}
Ut labore et dolore magna aliqua.
:::

:::{admonition} A custom title
Quis nostrud exercitation ullamco.
:::

:::{dropdown} A dropdown
Duis aute irure dolor in reprehenderit in voluptate velit esse.
:::

## Tabs and the applies switch

::::{tab-set}
:::{tab-item} First
Content of the first tab.
:::
:::{tab-item} Second
Content of the second tab.
:::
::::

::::{applies-switch}

:::{applies-item} stack: ga 9.0+
Content for the stack.
:::

:::{applies-item} stack: preview 9.1+
Content for the preview.
:::

::::

## Applies to

```{applies_to}
stack: ga 9.0
```

A line with {applies_to}`stack: preview 9.1` inline.

## Steps

::::{stepper}

:::{step} Install
Lorem ipsum dolor sit amet.
:::

:::{step} Configure
Consectetur adipiscing elit.
:::

:::{step} Run
Sed do eiusmod tempor.
:::

::::

## Code

```json
{
  "query": {
    "match": { "title": "lorem" } <1>
  },
  "size": 10 <2>
}
```
1. Match the title field.
2. Return ten hits.

```diff
- old line
+ new line
```

## Tables and data

| Setting | Default | Notes |
| --- | --- | --- |
| `number_of_shards` | 1 | Fixed at index creation. |
| `number_of_replicas` | 1 | Can change at any time. |

:::{csv-include} /_snippets/sample-data.csv
:caption: A CSV file as a table
:::

## Images and diagrams

![A screenshot](images/apm.png)

:::{image} images/observability.png
:alt: An image with a width
:width: 250px
:::

::::{carousel}
:id: kitchen-sink-carousel
:max-height: small

:::{image} images/apm.png
:alt: First image
:::

:::{image} images/applies.png
:alt: Second image
:::
::::

```mermaid
flowchart LR
    A[Start] --> B{Decided?}
    B -->|Yes| C[Deploy]
    B -->|No| D[Rollback]
```

## Buttons

:::{button}
[Get started](index.md)
:::

::::{button-group}
:::{button}
[Primary](index.md)
:::
:::{button}
:type: secondary

[Secondary](index.md)
:::
:::{button}
:type: neutral

[Neutral](index.md)
:::
::::

## Cards and hubs

:::{page-card} [Admonitions](admonitions.md)
Callout boxes for notes, warnings and tips.
:::

:::::{explore}
:id: kitchen-sink-explore
:title: Explore the components
:intro: Find what you need, organized by task.

::::{card-group}
:title: Content
:id: kitchen-sink-content

:::{link-card}
title: Admonitions
link: /syntax/admonitions.md
description: Callout boxes for notes and warnings.
:::

:::{link-card}
title: Tabs
link: /syntax/tabs.md
description: Show alternatives side by side.
:::
::::
:::::

:::{get-started}
title: Get started in two steps
intro: Install, then write your first page.
steps:
  - title: Install
    options:
      - label: Install locally
        description: Install the CLI on your machine.
        code: curl -sSL https://ela.st/docs-builder-install | sh
        language: sh
  - title: Write your first page
    description: Author Markdown and preview it.
:::

## Reuse

:::{include} _snippets/reusable-snippet.md
:::

## Calculators and agents

:::{agent-skill}
:url: https://github.com/elastic/agent-skills@elasticsearch-esql
:::

:::{cli-modifiers}
:destructive:
:requires-confirmation:
:requires-auth:
:idempotent:
:scope: global
:streaming:
:long-running:
:::

:::{vector-sizing-calculator}
:::

## Not shown here

Some directives need data or a layout of their own, so they live on their pages: [hero](hero.md) and [on this page](on-this-page.md) for hub layouts, [list sub-pages](list-sub-pages.md), [related learning](related-learning.md), [changelog](changelog.md), [what's new](whats-new.md), [schemas](schemas.md), [automated settings](automated_settings.md), [storybook](storybook.md) and [contributors](contributors.md).
