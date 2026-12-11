---
navigation_title: Schemas
---

# Schemas

The `{schema}` directive renders structured schemas as expandable field trees.
Use `arrow-json` for JSON produced by Apache Arrow Java's `Schema.toJson()` method.
This is Arrow's JSON text form (the one its integration tests use), not the binary
FlatBuffers schema, which the directive does not read.
The JSON must contain a non-empty `fields` array; each field has a `name`,
`nullable`, `type`, and `children`. Field `metadata` and dictionary encoding
are shown alongside the field; schema-level `metadata` appears above the tree.
Physical type details such as timestamp timezones and sorted map keys are
preserved. Wrap the JSON in a fenced `json` block so Markdown does not interpret
its indentation or punctuation. The JSON is treated as literal data, without
code-block substitutions or callouts.

::::::{tab-set}

:::::{tab-item} Output

::::{schema} arrow-json
```json
{
  "fields": [{
    "name": "value",
    "nullable": true,
    "type": {"name": "list"},
    "children": [{
      "name": "$data$",
      "nullable": false,
      "type": {"name": "int", "bitWidth": 32, "isSigned": true},
      "children": []
    }],
    "metadata": [{"key": "elastic:type", "value": "integer"}]
  }]
}
```
::::

:::::

:::::{tab-item} Markdown

````markdown
:::{schema} arrow-json
```json
{
  "fields": [{
    "name": "value",
    "nullable": true,
    "type": {"name": "list"},
    "children": [{
      "name": "$data$",
      "nullable": false,
      "type": {"name": "int", "bitWidth": 32, "isSigned": true},
      "children": []
    }],
    "metadata": [{"key": "elastic:type", "value": "integer"}]
  }]
}
```
:::
````

:::::

::::::

The tree uses the same property list as the API reference. Nullable fields carry a
`nullable` badge, field metadata shows as inline chips after the type, and branches
start expanded. Each row has a permalink; set `:id:` to choose the prefix of those
anchors when a page holds more than one schema (the default is based on the block's
line number).

```markdown
:::{schema} arrow-json
:id: esql-values
...
:::
```

Search and Markdown exports contain a readable nested field list rather than the JSON
source. Arrow is the only supported format for now; other formats can build the same
property tree.
