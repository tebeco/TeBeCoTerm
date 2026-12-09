## Publishing an agent-created pull request

When you open a ready-for-review PR from a branch in this repository (not a
fork), capture the URL printed by `gh pr create` and the full commit ID you just
pushed. Opt in **only that PR and that revision** to the trusted local merge
waiter. Run it from freshly fetched `origin/main`, never from the PR's code:

```bash
(
  set -e
  git fetch origin refs/heads/main:refs/remotes/origin/main
  helper=$(mktemp)
  trap 'rm -f "$helper"' EXIT
  git show refs/remotes/origin/main:scripts/merge_internal_pr.py > "$helper"
  python3 -I "$helper" "$pr_url" "$pr_head"
)
```

GitHub native auto-merge is off. The local process waits for branch protection
and asks GitHub to create a merge commit; keep it running until it finishes. If
your branch falls behind `main`, rebase it onto the latest `origin/main`, push
with `--force-with-lease`, and opt in again with the **new** commit ID. Never
bypass protection or remove checks. If the waiter fails or times out, verify
live PR state, leave an unmerged PR open and report the reason.

Respect an explicit hold for review. Do not opt in to merging a draft, a fork
PR, or a PR you did not create. Agents and humans share credentials here: the
author login or a branch prefix is not proof of authorship. See
[internal auto-merge](docs/internal-auto-merge.md) for the trust boundary.
