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

The example below mixes scalar fields, a struct, lists, a list of structs and a fixed-size list.
Struct and list fields expand to show their children.

::::::{tab-set}

:::::{tab-item} Output

::::{schema} arrow-json
```json
{
  "fields": [
    {"name": "@timestamp", "nullable": false, "type": {"name": "timestamp", "unit": "MILLISECOND", "timezone": null}, "children": [], "metadata": [{"key": "elastic:type", "value": "date"}]},
    {"name": "message", "nullable": true, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "text"}]},
    {"name": "bytes", "nullable": true, "type": {"name": "int", "bitWidth": 64, "isSigned": true}, "children": [], "metadata": [{"key": "elastic:type", "value": "long"}]},
    {"name": "price", "nullable": true, "type": {"name": "decimal", "precision": 18, "scale": 2, "bitWidth": 128}, "children": []},
    {"name": "host", "nullable": true, "type": {"name": "struct"},
      "children": [
        {"name": "name", "nullable": false, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "keyword"}]},
        {"name": "ip", "nullable": true, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "ip"}]},
        {"name": "cpu", "nullable": true, "type": {"name": "floatingpoint", "precision": "DOUBLE"}, "children": [], "metadata": [{"key": "elastic:type", "value": "double"}]}
      ]
    },
    {"name": "location", "nullable": true, "type": {"name": "struct"},
      "children": [
        {"name": "lat", "nullable": false, "type": {"name": "floatingpoint", "precision": "DOUBLE"}, "children": []},
        {"name": "lon", "nullable": false, "type": {"name": "floatingpoint", "precision": "DOUBLE"}, "children": []}
      ],
      "metadata": [{"key": "elastic:type", "value": "geo_point"}]
    },
    {"name": "tags", "nullable": true, "type": {"name": "list"},
      "children": [
        {"name": "$data$", "nullable": false, "type": {"name": "utf8"}, "children": []}
      ],
      "metadata": [{"key": "elastic:type", "value": "keyword"}]
    },
    {"name": "scores", "nullable": true, "type": {"name": "fixedsizelist", "listSize": 3},
      "children": [
        {"name": "$data$", "nullable": false, "type": {"name": "floatingpoint", "precision": "SINGLE"}, "children": []}
      ]
    },
    {"name": "events", "nullable": true, "type": {"name": "list"},
      "children": [
        {"name": "$data$", "nullable": false, "type": {"name": "struct"},
          "children": [
            {"name": "action", "nullable": false, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "keyword"}]},
            {"name": "took", "nullable": true, "type": {"name": "duration", "unit": "MILLISECOND"}, "children": []},
            {"name": "labels", "nullable": true, "type": {"name": "list"},
              "children": [
                {"name": "$data$", "nullable": false, "type": {"name": "utf8"}, "children": []}
              ]
            }
          ]
        }
      ]
    }
  ]
}
```
::::

:::::

:::::{tab-item} Markdown

````markdown
:::{schema} arrow-json
```json
{
  "fields": [
    {"name": "@timestamp", "nullable": false, "type": {"name": "timestamp", "unit": "MILLISECOND", "timezone": null}, "children": [], "metadata": [{"key": "elastic:type", "value": "date"}]},
    {"name": "message", "nullable": true, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "text"}]},
    {"name": "bytes", "nullable": true, "type": {"name": "int", "bitWidth": 64, "isSigned": true}, "children": [], "metadata": [{"key": "elastic:type", "value": "long"}]},
    {"name": "price", "nullable": true, "type": {"name": "decimal", "precision": 18, "scale": 2, "bitWidth": 128}, "children": []},
    {"name": "host", "nullable": true, "type": {"name": "struct"},
      "children": [
        {"name": "name", "nullable": false, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "keyword"}]},
        {"name": "ip", "nullable": true, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "ip"}]},
        {"name": "cpu", "nullable": true, "type": {"name": "floatingpoint", "precision": "DOUBLE"}, "children": [], "metadata": [{"key": "elastic:type", "value": "double"}]}
      ]
    },
    {"name": "location", "nullable": true, "type": {"name": "struct"},
      "children": [
        {"name": "lat", "nullable": false, "type": {"name": "floatingpoint", "precision": "DOUBLE"}, "children": []},
        {"name": "lon", "nullable": false, "type": {"name": "floatingpoint", "precision": "DOUBLE"}, "children": []}
      ],
      "metadata": [{"key": "elastic:type", "value": "geo_point"}]
    },
    {"name": "tags", "nullable": true, "type": {"name": "list"},
      "children": [
        {"name": "$data$", "nullable": false, "type": {"name": "utf8"}, "children": []}
      ],
      "metadata": [{"key": "elastic:type", "value": "keyword"}]
    },
    {"name": "scores", "nullable": true, "type": {"name": "fixedsizelist", "listSize": 3},
      "children": [
        {"name": "$data$", "nullable": false, "type": {"name": "floatingpoint", "precision": "SINGLE"}, "children": []}
      ]
    },
    {"name": "events", "nullable": true, "type": {"name": "list"},
      "children": [
        {"name": "$data$", "nullable": false, "type": {"name": "struct"},
          "children": [
            {"name": "action", "nullable": false, "type": {"name": "utf8"}, "children": [], "metadata": [{"key": "elastic:type", "value": "keyword"}]},
            {"name": "took", "nullable": true, "type": {"name": "duration", "unit": "MILLISECOND"}, "children": []},
            {"name": "labels", "nullable": true, "type": {"name": "list"},
              "children": [
                {"name": "$data$", "nullable": false, "type": {"name": "utf8"}, "children": []}
              ]
            }
          ]
        }
      ]
    }
  ]
}
```
:::
````

:::::

::::::

The tree uses the same property list as the API reference. Nullable fields carry a
`nullable` badge, field metadata shows on a row below the field header, and branches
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
