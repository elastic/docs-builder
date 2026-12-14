#!/usr/bin/env bash
# Runs the retention rule (prune-pr-images.jq) on a fixed set of package versions and checks which ones it deletes.
# The cleanup workflow runs this before it deletes anything, so a broken edit to the rule stops the run first.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

versions='[
  {"id": 1,  "metadata": {"container": {"tags": ["pr-10", "pr-10-aaaaaaa"]}}},
  {"id": 2,  "metadata": {"container": {"tags": ["pr-10-bbbbbbb"]}}},
  {"id": 3,  "metadata": {"container": {"tags": ["pr-100"]}}},
  {"id": 4,  "metadata": {"container": {"tags": ["pr-1"]}}},
  {"id": 5,  "metadata": {"container": {"tags": []}}},
  {"id": 6,  "metadata": {"container": {}}},
  {"id": 7,  "metadata": {"container": {"tags": ["edge", "pr-10-ccccccc"]}}},
  {"id": 8,  "metadata": {"container": {"tags": ["pr-10-ddddddd", "edge"]}}},
  {"id": 9,  "metadata": {"container": {"tags": ["1.91.1-canary.0.31"]}}},
  {"id": 10, "metadata": {"container": {"tags": ["edge", "latest"]}}}
]'

failures=0
check() {
  local name="$1" pr="$2" expected="$3" actual
  actual=$(jq -c --arg pr "$pr" -f "$here/prune-pr-images.jq" <<<"$versions" | jq -c '[.[].id] | sort')
  if [ "$actual" = "$expected" ]; then
    echo "ok   ${name}"
  else
    echo "FAIL ${name}: expected ${expected}, got ${actual}"
    failures=1
  fi
}

# Every push of the pull request goes, and nothing else. Versions 5 and 6 stand for an attestation. 7 and 8 carry another tag.
check "both pushes of pull request 10" 10 '[1,2]'
# A shorter number must not match a longer one: pr-1 is not pr-10 or pr-100.
check "pull request 1 only" 1 '[4]'
check "pull request 100 only" 100 '[3]'
check "a pull request without images" 99 '[]'

exit "$failures"
