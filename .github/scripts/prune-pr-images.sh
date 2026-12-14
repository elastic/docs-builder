#!/usr/bin/env bash
# Deletes the pull request images (pr-<n> and pr-<n>-<short sha>) that the retention rule no longer needs.
# The rule is in prune-pr-images.jq. This script only fetches the versions and the pull request states, and deletes what the rule picks.
#
#   prune-pr-images.sh [--dry-run] [--pr <number>] <package>...
#
# With --pr, only that pull request is considered. Needs GH_TOKEN, with read and delete access to the packages.
set -euo pipefail

dry_run=false
only_pr=""
packages=()
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) dry_run=true ;;
    --pr) only_pr="${2:?--pr needs a number}"; shift ;;
    -*) echo "Unknown option $1" >&2; exit 2 ;;
    *) packages+=("$1") ;;
  esac
  shift
done
[ ${#packages[@]} -gt 0 ] || { echo "Name at least one package" >&2; exit 2; }
if [ -n "$only_pr" ] && ! [[ "$only_pr" =~ ^[0-9]+$ ]]; then
  echo "--pr needs a number, got '$only_pr'" >&2
  exit 2
fi

repository="${GITHUB_REPOSITORY:-elastic/docs-builder}"
owner="${repository%%/*}"
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
keep_days="${KEEP_DAYS:-7}"
failed=0

for package in "${packages[@]}"; do
  echo "== ${package}"
  versions=$(gh api --paginate "/orgs/${owner}/packages/container/${package}/versions?per_page=100" | jq -s 'add // []')

  # The state of every pull request that has an image in this package. A lookup that fails leaves the pull request out of the map,
  # and the rule keeps what it does not know.
  states='{}'
  numbers=$(jq -r --arg only "$only_pr" '
    [ .[] | (.metadata.container.tags // [])[] | capture("^pr-(?<n>[0-9]+)(-[0-9a-f]+)?$")? | .n ]
    | unique | .[] | select($only == "" or . == $only)' <<<"$versions")
  for number in $numbers; do
    if state=$(gh api "repos/${repository}/pulls/${number}" --jq .state 2>/dev/null); then
      states=$(jq -c --arg n "$number" --arg s "$state" '. + {($n): $s}' <<<"$states")
    else
      echo "::warning::Could not look up pull request ${number}, so its images are kept."
    fi
  done

  doomed=$(jq -c --argjson states "$states" --argjson now "$(date +%s)" --argjson keepDays "$keep_days" -f "$here/prune-pr-images.jq" <<<"$versions")
  count=$(jq length <<<"$doomed")
  echo "${count} version(s) to delete, of $(jq length <<<"$versions")"

  while read -r version; do
    [ -n "$version" ] || continue
    id=$(jq -r .id <<<"$version")
    description=$(jq -r '"#\(.pr) \(.tags | join(","))"' <<<"$version")
    if [ "$dry_run" = true ]; then
      echo "would delete ${id} (${description})"
    elif gh api -X DELETE "/orgs/${owner}/packages/container/${package}/versions/${id}" >/dev/null; then
      echo "deleted ${id} (${description})"
    else
      echo "::error::Could not delete ${package} version ${id} (${description})"
      failed=1
    fi
  done < <(jq -c '.[]' <<<"$doomed")
done

exit "$failed"
