#!/usr/bin/env bash
# Runs the retention rule (prune-pr-images.jq) on a fixed set of package versions and checks which ones it deletes.
# The cleanup workflow runs this before it deletes anything, so a broken edit to the rule stops the run first.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
now=$(jq -n '"2026-12-14T00:00:00Z" | fromdateiso8601')

versions='[
  {"id": 1,  "created_at": "2026-12-13T10:00:00Z", "metadata": {"container": {"tags": ["pr-10", "pr-10-aaaaaaa"]}}},
  {"id": 2,  "created_at": "2026-12-01T10:00:00Z", "metadata": {"container": {"tags": ["pr-10-bbbbbbb"]}}},
  {"id": 3,  "created_at": "2026-12-13T10:00:00Z", "metadata": {"container": {"tags": ["pr-20", "pr-20-ccccccc"]}}},
  {"id": 4,  "created_at": "2026-12-12T10:00:00Z", "metadata": {"container": {"tags": ["pr-20-ddddddd"]}}},
  {"id": 5,  "created_at": "2026-12-01T10:00:00Z", "metadata": {"container": {"tags": ["pr-20-eeeeeee"]}}},
  {"id": 6,  "created_at": "2026-11-20T10:00:00Z", "metadata": {"container": {"tags": ["pr-20-fffffff"]}}},
  {"id": 7,  "created_at": "2026-12-13T10:00:00Z", "metadata": {"container": {"tags": ["pr-21"]}}},
  {"id": 8,  "created_at": "2026-12-12T10:00:00Z", "metadata": {"container": {"tags": ["pr-21-1111111"]}}},
  {"id": 9,  "created_at": "2026-12-11T10:00:00Z", "metadata": {"container": {"tags": ["pr-21-2222222"]}}},
  {"id": 10, "created_at": "2026-01-01T10:00:00Z", "metadata": {"container": {"tags": ["pr-30-3333333"]}}},
  {"id": 11, "created_at": "2026-01-01T10:00:00Z", "metadata": {"container": {"tags": []}}},
  {"id": 12, "created_at": "2026-01-01T10:00:00Z", "metadata": {"container": {}}},
  {"id": 13, "created_at": "2026-01-01T10:00:00Z", "metadata": {"container": {"tags": ["edge", "pr-20-9999999"]}}},
  {"id": 14, "created_at": "2026-01-01T10:00:00Z", "metadata": {"container": {"tags": ["1.91.1-canary.0.31"]}}},
  {"id": 15, "created_at": "2026-01-01T10:00:00Z", "metadata": {"container": {"tags": ["edge", "latest"]}}},
  {"id": 16, "created_at": "2026-01-01T10:00:00Z", "metadata": {"container": {"tags": ["pr-20-9999998", "edge"]}}}
]'

failures=0
check() {
  local name="$1" states="$2" expected="$3" actual
  actual=$(jq -c --argjson states "$states" --argjson now "$now" --argjson keepDays 7 \
    -f "$here/prune-pr-images.jq" <<<"$versions" | jq -c '[.[].id] | sort')
  if [ "$actual" = "$expected" ]; then
    echo "ok   ${name}"
  else
    echo "FAIL ${name}: expected ${expected}, got ${actual}"
    failures=1
  fi
}

# A closed pull request loses every image. An open one keeps its current image and its newest earlier push, and loses older pushes after 7 days.
# Pull request 21 has only young pushes, and 30 could not be looked up, so both keep everything.
check "closed and open together" '{"10":"closed","20":"open","21":"open"}' '[1,2,5,6]'
# Looking at one pull request must not prune the others, so an unlisted state keeps its images.
check "only pull request 10 is known" '{"10":"closed"}' '[1,2]'
check "nothing is known" '{}' '[]'
# A merged pull request reads as closed.
check "everything closed" '{"10":"closed","20":"closed","21":"closed","30":"closed"}' '[1,2,3,4,5,6,7,8,9,10]'

exit "$failures"
