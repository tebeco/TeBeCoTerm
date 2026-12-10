#!/usr/bin/env bash
# Print the most expensive check needed by a change. For an upstream topic
# push compare its whole branch against main, not just the latest push.
set -eu
if [[ $# == 4 && $1 == --push ]]; then
    if ! head=$(git rev-parse --verify --quiet --end-of-options "$4^{commit}"); then
        echo 'Pushed commit is unavailable' >&2
        exit 1
    fi
    case $2 in
        refs/heads/main)
            if [[ "$3" =~ ^0+$ ]] || ! before=$(git rev-parse --verify --quiet --end-of-options "$3^{commit}"); then
                echo app # creation or unavailable history must not reduce validation
                exit 0
            fi
            range="$before..$head"
            ;;
        refs/heads/*)
            if ! base=$(git rev-parse --verify --quiet 'refs/remotes/origin/main^{commit}'); then
                echo app
                exit 0
            fi
            range="$base...$head"
            ;;
        *) echo 'Expected a branch push' >&2; exit 2 ;;
    esac
elif [[ $# == 1 && $1 != --push ]]; then
    range=$1
else
    echo 'Usage: ci-scope.sh <git revision range> or --push <branch ref> <before> <head>' >&2
    exit 2
fi

changed() {
    local rc=0
    git diff --quiet --no-renames "$range" -- "$@" || rc=$?
    case $rc in
        0) return 1 ;; # none of these paths changed
        1) return 0 ;; # addition, modification or deletion
        *) exit "$rc" ;; # unavailable history must not be reported as tooling-only
    esac
}
# Exempt only known repository tools, docs and Tests/ from the full build.
# Limit the Markdown glob to the root: Markdown under Sources/ can be a resource.
if changed . ':!Tests/' ':(exclude,glob)*.md' ':!docs/' \
        ':!.agents/' ':!.claude/' ':!.gitignore' ':!.github/dependabot.yml' ':!global.json' \
        ':!scripts/tests/' ':!scripts/issue-lease.sh' \
        ':!scripts/github_status.cs' ':!scripts/github_status.css' \
        ':!scripts/GitHubReleases.cs' ':!scripts/release_notes.cs' ':!scripts/release_picker.cs' \
        ':!scripts/wt_stable_releases.cs' ':!scripts/ReleaseCatalog.cs' ':!scripts/render_release_report.cs'; then
    echo app
elif changed Tests/; then
    echo tests
else
    echo tooling
fi
