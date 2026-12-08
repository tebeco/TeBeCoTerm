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
# Exempt only known repository tools, docs and Tests/ from the full build.
# Limit the Markdown glob to the root: Markdown under Sources/ can be a resource.
if changed . ':!Tests/' ':(exclude,glob)*.md' ':!docs/' \
        ':!.agents/' ':!.claude/' ':!.gitignore' ':!.github/dependabot.yml' \
        ':!scripts/tests/' ':!scripts/issue-lease.sh' \
        ':!scripts/github_status.py' ':!scripts/github_status.css' \
        ':!scripts/github_releases.py' ':!scripts/release_notes.py' ':!scripts/release_picker.py' \
        ':!scripts/wt_stable_releases.py'; then
    echo app
elif changed Tests/; then
    echo tests
else
    echo tooling
fi
