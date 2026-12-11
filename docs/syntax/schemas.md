---
navigation_title: Schemas
---

# Schemas

The `{schema}` directive renders structured schemas as expandable field trees.
Use `arrow` for JSON produced by Apache Arrow Java's `Schema.toJson()` method.
The JSON must contain a non-empty `fields` array; each field has a `name`,
`nullable`, `type`, and `children`. Field `metadata` and dictionary encoding
are shown alongside the field; schema-level `metadata` appears above the tree.
Physical type details such as timestamp timezones and sorted map keys are
preserved. Wrap the JSON in a fenced `json` block so Markdown does not interpret
its indentation or punctuation. The JSON is treated as literal data, without
code-block substitutions or callouts.

````markdown
:::{schema} arrow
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

:::{schema} arrow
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

Branches start expanded and use native disclosures. Search and Markdown exports
contain a readable field list rather than the JSON source. Arrow is the only
supported format for now; additional formats can adapt to the same field-tree model.
