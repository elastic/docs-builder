# Picks the versions of one ghcr package to delete when pull request $pr closes: those whose tags are all pr-$pr or pr-$pr-<short sha>.
# $pr holds digits only, the script checks it. The anchors keep pr-2 from matching pr-20.
# An untagged version is never picked, because an attestation is stored as one. A version with any other tag is never picked either.
def tags: .metadata.container.tags // [];
[ .[] | select((tags | length) > 0 and all(tags[]; test("^pr-\($pr)(-[0-9a-f]+)?$"))) | { id, tags: tags } ]
