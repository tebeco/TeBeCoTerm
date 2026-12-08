#!/usr/bin/env bash
# Print the most expensive check needed by a change. Use BASE...HEAD for a PR
# (merge base), BEFORE..AFTER for a main push (all its commits).
set -eu
if [[ $# != 1 ]]; then echo 'Usage: ci-scope.sh <git revision range>' >&2; exit 2; fi

changed() {
    local rc=0
    git diff --quiet --no-renames "$range" -- "$@" || rc=$?
    case $rc in
        0) return 1 ;; # none of these paths changed
        1) return 0 ;; # addition, modification or deletion
        *) exit "$rc" ;; # unavailable history must not be reported as tooling-only
    esac
}
range=$1
if changed Sources/ App/ Package.swift Package.resolved LICENSE Notices/ Makefile \
        scripts/build-app.sh scripts/verify-app.sh scripts/package-release.sh \
        .github/workflows/ci.yml .github/workflows/release.yml; then
    echo app
elif changed Tests/; then
    echo tests
else
    echo tooling
fi
