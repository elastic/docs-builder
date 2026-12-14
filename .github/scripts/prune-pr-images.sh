#!/usr/bin/env bash
# Deletes the images of one pull request (pr-<n> and pr-<n>-<short sha>) from ghcr. The rule is in prune-pr-images.jq.
#
#   prune-pr-images.sh [--dry-run] <pull request number> <package>...
#
# Needs GH_TOKEN, with read and delete access to the packages.
set -euo pipefail

dry_run=false
if [ "${1:-}" = "--dry-run" ]; then
  dry_run=true
  shift
fi
pr="${1:-}"
shift || true
if ! [[ "$pr" =~ ^[0-9]+$ ]] || [ $# -eq 0 ]; then
  echo "Usage: prune-pr-images.sh [--dry-run] <pull request number> <package>..." >&2
  exit 2
fi

owner="${GITHUB_REPOSITORY:-elastic/docs-builder}"
owner="${owner%%/*}"
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
failed=0

for package in "$@"; do
  versions=$(gh api --paginate "/orgs/${owner}/packages/container/${package}/versions?per_page=100" | jq -s 'add // []')
  doomed=$(jq -c --arg pr "$pr" -f "$here/prune-pr-images.jq" <<<"$versions")
  echo "${package}: $(jq length <<<"$doomed") version(s) of pull request ${pr} to delete"

  while read -r version; do
    [ -n "$version" ] || continue
    id=$(jq -r .id <<<"$version")
    tags=$(jq -r '.tags | join(",")' <<<"$version")
    if [ "$dry_run" = true ]; then
      echo "would delete ${id} (${tags})"
    elif gh api -X DELETE "/orgs/${owner}/packages/container/${package}/versions/${id}" >/dev/null; then
      echo "deleted ${id} (${tags})"
    else
      echo "::error::Could not delete ${package} version ${id} (${tags})"
      failed=1
    fi
  done < <(jq -c '.[]' <<<"$doomed")
done

exit "$failed"
