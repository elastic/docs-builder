# Picks the package versions the retention rule deletes. Input: the versions of one ghcr package, as the packages API lists them.
# Arguments: $states (PR number -> "open" | "closed"), $now (epoch seconds), $keepDays.
#
# A version is a candidate only when it has tags and every tag is a pull request tag (pr-<n> or pr-<n>-<short sha>).
# An untagged version is never a candidate: an attestation is stored as one, next to the image it describes.
# A version with any other tag, such as edge or a release number, is never a candidate either.
#
# Per pull request:
#   closed   delete every version.
#   open     keep the version that holds the bare pr-<n> tag, because an environment may run it, and keep the newest earlier push,
#            because an environment may still pin it until its bump pull request merges. Delete the older pushes after $keepDays.
#   unknown  keep everything. A pull request that could not be looked up is never pruned.
def tags: .metadata.container.tags // [];
def is_pr_tag: test("^pr-[0-9]+(-[0-9a-f]+)?$");
def only_pr_tags: (tags | length) > 0 and all(tags[]; is_pr_tag);
def pr_number: tags[0] | capture("^pr-(?<n>[0-9]+)").n;
def current: any(tags[]; test("^pr-[0-9]+$"));
def age_ok: (.created_at | fromdateiso8601) < ($now - $keepDays * 86400);

[ .[] | select(only_pr_tags) | . + { pr: pr_number } ]
| group_by(.pr)
| map(
    .[0].pr as $n
    | ($states[$n] // "unknown") as $state
    | if $state == "closed" then .
      elif $state == "open" then
        ([ .[] | select(current | not) ] | sort_by(.created_at) | reverse)[1:] | map(select(age_ok))
      else [] end
  )
| add // []
| map({ id, pr, tags: tags })
