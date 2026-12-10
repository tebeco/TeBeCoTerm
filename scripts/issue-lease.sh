#!/usr/bin/env bash
# Coordinate cooperating workers across clones, even when they share credentials.
set -euo pipefail
usage() {
    echo 'Usage: issue-lease.sh acquire triage|issue-N  OR  release triage|issue-N RECEIPT' >&2
    exit 2
}
[[ $# -ge 2 ]] || usage
key=$2
[[ $key == triage || $key =~ ^issue-[1-9][0-9]*$ ]] || usage
ref="refs/heads/agents/leases/$key"
case $1 in
    acquire)
        [[ $# == 2 ]] || usage
        # A unique, parentless, empty commit: no checkout, working files or unpublished history.
        tree=$(git mktree </dev/null)
        nonce=$(od -An -N16 -tx1 /dev/urandom | tr -d '[:space:]')
        receipt=$(git commit-tree "$tree" -m "Claim $key: $nonce")
        if ! git push --quiet --force-with-lease="$ref:" origin "$receipt:$ref" >&2; then
            # Distinguish an occupied lease from auth/network failures. A lost push
            # acknowledgement is also recoverable if our exact receipt is on origin.
            advertised=$(git ls-remote --refs origin "$ref") || exit 1
            holder=${advertised%%$'\t'*}
            if [[ -z $holder ]]; then exit 1; fi
            if [[ $holder != "$receipt" ]]; then echo "$key already claimed" >&2; exit 3; fi
        fi
        printf '%s\n' "$receipt"
        ;;
    release)
        [[ $# == 3 && $3 =~ ^([0-9a-f]{40}|[0-9a-f]{64})$ ]] || usage
        # Compare-and-delete: a stale worker cannot drop a later worker's lease.
        git push --quiet --force-with-lease="$ref:$3" origin ":$ref" >&2
        ;;
    *) usage ;;
esac
