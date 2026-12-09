#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "$1" >&2
  exit 1
}

version=${1:-}
[[ ${GITHUB_REPOSITORY_ID:-} == 1486960816 ]] || fail 'Release requires the canonical repository'
[[ ${GITHUB_EVENT_NAME:-} == push ]] || fail 'Release requires a push event'
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ &&
   ${GITHUB_REF_NAME:-} == "v$version" &&
   ${GITHUB_REF:-} == "refs/tags/v$version" ]] ||
  fail "Release tag must be v$version to match App/Info.plist"

[[ ${GITHUB_SHA:-} =~ ^([0-9a-f]{40}|[0-9a-f]{64})$ ]] || fail 'Release requires an event SHA'
# Peel to commits so lightweight and annotated tags are both supported.
event_commit=$(git rev-parse --verify "${GITHUB_SHA}^{commit}") || fail 'Cannot resolve the event commit'
tag_commit=$(git rev-parse --verify "${GITHUB_REF}^{commit}") || fail 'Cannot resolve the release tag'
head_commit=$(git rev-parse --verify 'HEAD^{commit}') || fail 'Cannot resolve the checked-out commit'
[[ "$event_commit" == "$tag_commit" && "$event_commit" == "$head_commit" ]] ||
  fail 'Release tag, event SHA, and checkout must resolve to the same commit'
git merge-base --is-ancestor "$head_commit" refs/remotes/origin/main || fail 'Tag a commit on main'
