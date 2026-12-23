# Directory pages

A directory page is the index of a section. It lists the entries of its own part of the navigation as tiles, so the list follows `navigation_preview.yml` and nobody keeps it by hand.

## Enable the layout

Give the page a `description`, then set the layout in one of two places.

In the page frontmatter:

```yaml
---
layout: directory
description: Explore the reference documentation for the Elastic Stack.
---
```

Or on a `toc:` entry in `navigation_preview.yml`, so the site's navigation decides and the docset needs no change:

```yaml
- toc: reference
  path_prefix: reference
  layout: directory
```

The navigation file wins over the frontmatter. `directory` is the only value the navigation file accepts; anything else is an error.

## What the page shows

- The title is the page's navigation title, and the `description` is the lead under it.
- One tile for each visible entry directly below the page in the navigation, in the order the navigation lists them. A tile shows the entry's title, and the `description` and first `products` icon of the entry's own index page when it has them.
- A callout to the API section, when the site's navigation declares an `APIs` section. A site without one shows no callout.

The body of the page is not rendered. Without `navigation-preview` the page is a plain page and its body shows as usual.
