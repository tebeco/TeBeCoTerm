---
name: process-issues
description: Claim and fix one open TeBeCoTerm GitHub issue in an isolated worktree. Use for parallel issue workers, a requested issue number, or revisiting a regression.
---

Work one leaf issue per run and one issue per PR. A tracking issue is an index, not the next job in a queue. Any unblocked child can go first.

### Pick and claim

1. From the repository root, confirm `git remote get-url origin` and `gh repo view --json nameWithOwner,defaultBranchRef` refer to the same repository. Set `repo` and `default` from that output. You need authenticated `gh`, push access to `origin`, and a Git commit identity. If access fails, report it; don't start uncoordinated work.
2. Use the requested issue number, or choose from `gh issue list -R "$repo" --state open --limit 100`. Read the issue body, comments, assignees, blockers and linked PRs (`gh issue view "$n" -R "$repo" --json title,body,state,labels,assignees,comments,closedByPullRequestsReferences`). Skip trackers, blocked work, existing owners and open fix PRs (including drafts). For a requested closed issue, first use **analyze-issues** to verify the regression on the current default branch; do not reopen simply to claim it.
3. Set `n` to the numeric issue number. Acquire the remote lease **before editing**. An assignee, label, local file, or “I'm working on it” comment is not an exclusive claim, especially for agents sharing an account.

   ```bash
   lease="$(git rev-parse --show-toplevel)/scripts/issue-lease.sh"
   receipt=$("$lease" acquire "issue-$n") || exit $?
   ```

   Exit 0: save the full receipt and helper path in your run notes for later shells. Exit 3: another worker won; pick a different issue (or report busy for an explicit number). Other errors: stop. Re-read state, comments and linked PRs **after** acquiring. If no longer available, release your lease and skip. Otherwise comment with the run/branch name and scope so humans can see the claim.

### Work and hand off

- Leave the user's checkout alone, even if dirty. Start a unique branch and worktree from the latest default branch, not from another worker's branch:

  ```bash
  git fetch origin "refs/heads/$default:refs/remotes/origin/$default"
  branch="fix/issue-$n-${receipt:0:12}"
  wt=$(mktemp -d "${TMPDIR:-/tmp}/tbt-issue-$n.XXXXXX")
  git worktree add -b "$branch" "$wt" "refs/remotes/origin/$default"
  ```

- In that worktree reproduce `now:`, then make the smallest change and regression test that demonstrate `after:`. Run `make test` and the relevant UI/PTY check; `make ci` is the merge check. Distinguish tested from untested. If another fix lands, integrate the new default branch into **your branch only** and rerun. Don't refactor adjacent issues into this PR.
- If already fixed on the current default branch, record the SHA and verification; close as completed only when `after:` actually holds there. If inconclusive or blocked, leave open and ask for the missing evidence. Send distinct findings to **analyze-issues**, not into the current patch.
- Push only your work branch and open a PR against `default` with `Closes #N`, the reproduction, and tests. Capture the URL from `gh pr create`, link it in an issue comment, then request auto-merge for this run’s ready PR as described in [AGENTS.md](../../../AGENTS.md). If a check fails or auto-merge is unavailable, report it; never bypass protection. Do not manually close the issue just because a branch or PR exists. If the merged fix later regresses, reopen the original issue with fresh evidence rather than filing a copy.
- On **every** handoff, error or cancellation, record what is left (including any branch/PR) and release only the lease you acquired: `"$lease" release "issue-$n" "$receipt"`. Remove only your own clean worktree once work is safely pushed; never discard uncommitted work. A crashed worker's lease does **not** expire: check its claim and PR, confirm the owner has stopped, and ask the owner/maintainer to release the recorded receipt. Never steal a lease based on age.

Return the issue and PR links, test results, and any blocker. If no issue is available, say so rather than duplicating another run.
