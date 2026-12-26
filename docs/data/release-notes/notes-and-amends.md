# Notes and amends

Two kinds of file change release notes without a pull request of their own to describe: notes and amends. Both follow the same rules as changelog files. You open a PR with the file, the release notes workflow validates it, and merging the PR publishes it. After the merge, any later commit may delete the file from git.

## Notes

A note is a changelog entry that isn't tied to a PR, such as a known issue or a security advisory. Create it with [`release note`](/cli/release/note.md):

```sh
docs-builder release note \
  --title "Known issue with aggregations" \
  --type known-issue \
  --products "elasticsearch 9.3.0|9.4.0 ga" \
  --products "kibana 9.3.0|9.4.0 ga"
```

A note lists the release versions it applies to in `products[].versions`. Each version may be released or not:

- For a version that hasn't shipped, the note goes into the bundle when that release is cut.
- For a version that has shipped, the changelog scrubber adds the note to the published release notes after the upload.

Commit the file to `bundle.directory` (default `docs/changelog`) as `note-{slug}.yml`. A PR that only adds notes needs a skip label from `rules.create.exclude`, for example `changelog:skip`, so the PR itself doesn't get an entry.

## Amends

A published bundle never changes. A PR that adds or edits a bundle that is already published fails validation and points to `release amend`. The check also fails when the release notes service can't be reached, because it can't tell whether the bundle was published. Run the check again in a few minutes.

To correct a release that shipped, create an amend with [`release amend`](/cli/release/amend.md). An amend adds entries, removes entries, or replaces the intro of the bundle:

```sh
docs-builder release amend /bundle/kibana/9.3.0.yaml \
  --add /changelog/elastic/kibana/main/138723.yaml \
  --output docs/releases
```

To change the text of an entry that already shipped, pass `--remove` and `--add` for that same file in one command. Pass `--force` when the new file's checksum differs from the published one. One amend file is enough, because exclusions apply before additions:

```sh
docs-builder release amend /bundle/kibana/9.3.0.yaml \
  --remove ./docs/changelog/138723.yaml \
  --add ./docs/changelog/138723.yaml \
  --force \
  --force-local \
  --output docs/releases
```

The command writes `{parent}.amend-{N}.yaml`. Commit it to the product repository in a PR. The workflow validates it, and merging the PR uploads it. The rules for what the workflow accepts are in [](/cli/release/amend.md#validation).

To change a version that hasn't shipped, don't amend: add or edit its changelog files or notes, and the release picks them up.

The `.amend-notes` files belong to the changelog scrubber. Don't create, edit, or delete them.
