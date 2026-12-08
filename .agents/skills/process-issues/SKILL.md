---
name: process-issues
description: Claim one TeBeCoTerm backlog issue in an isolated worktree. Verify possible bugs before labeling or fixing them. Use for parallel issue workers, a requested issue number, or revisiting a regression.
---

Work one leaf issue per run and one issue per PR. A tracking issue is an index, not the next job in a queue. Independent implementation leaves do not have to run in release order.

### Choose from a WT release plan

- Prefer applicable **additions** (`gh issue list -R "$repo" --state open --label wt-release-feature`) for release implementation work. Locally confirmed `bug` issues are also implementation jobs. This ordering is not a reason to ignore a maintainer’s explicit priority.
- A **`wt-maybe-bug`** leaf is a verification job, not a confirmed defect. If requested, or when picking verification work, claim it normally but apply the evidence gate below **before changing code or adding `bug`**. Do the same for any report supported only by an upstream fix, regardless of its title.
- **Breaking changes are deferred.** Skip the range Meta and every `Meta: WT <tag> breaking changes` in automatic selection. If asked about one, report its per-version entries and applicability (a Windows-only break may be irrelevant); don't implement the tracker. Only a separate, explicitly prioritized, in-scope leaf is work. Do not treat a release note, tracker link or issue number as approval to migrate the app.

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

- **Maybe-bug evidence gate:** at the latest default SHA, identify the supported macOS path. Exercise the reported trigger or run a targeted test; if relying on conclusive source evidence, cite the path/lines and distinguish it from a runtime repro. Record SHA, expected vs actual, check and result on the issue. A WT fix, a missing test, or a guessed similarity isn't local evidence.
  - **Confirmed here:** reuse the canonical issue/PR if already tracked. If this candidate is canonical, update `now:` with the observed failure and `after:` with the expected user behavior and a regression check; completing the investigation does not fix the defect. Change `wt-maybe-bug` to `bug` in one edit (`gh issue edit "$n" -R "$repo" --remove-label wt-maybe-bug --add-label bug`). Only then proceed as a fix or hand it off as confirmed.
  - **Not applicable / demonstrably unaffected / already fixed:** record the reason or passing check at that SHA and close the verification leaf as resolved, without a `bug` label, code change or PR. This does not close an independent canonical defect. Leave the verdict on the linked leaf. If editing a shared Meta inventory, use the `wt-release-plan` publishing lease and re-read its body first.
  - **Inconclusive:** keep the verification issue open and neutral (`wt-maybe-bug`, not `bug`); request the missing evidence, release the claim and stop. A single unsuccessful repro is not proof of absence.
- In that worktree reproduce `now:`, then make the smallest change and regression test that demonstrate `after:`. Run `make test` and the relevant UI/PTY check; `make ci` is the merge check. Distinguish tested from untested. If another fix lands, integrate the new default branch into **your branch only** and rerun. Don't refactor adjacent issues into this PR.
- If already fixed on the current default branch, record the SHA and verification; close as completed only when `after:` actually holds there. If inconclusive or blocked, leave open and ask for the missing evidence. Send distinct findings to **analyze-issues**, not into the current patch.
- Push only your work branch and open a PR against `default` with `Closes #N`, the reproduction, and tests. Capture the URL from `gh pr create`, link it in an issue comment, then request auto-merge for this run’s ready PR as described in [AGENTS.md](../../../AGENTS.md). If a check fails or auto-merge is unavailable, report it; never bypass protection. Do not manually close the issue just because a branch or PR exists. If the merged fix later regresses, reopen the original issue with fresh evidence rather than filing a copy.
- On **every** handoff, error or cancellation, record what is left (including any branch/PR) and release only the lease you acquired: `"$lease" release "issue-$n" "$receipt"`. Remove only your own clean worktree once work is safely pushed, or after a verification-only run with no changes to keep; never discard uncommitted work. A crashed worker's lease does **not** expire: check its claim and PR, confirm the owner has stopped, and ask the owner/maintainer to release the recorded receipt. Never steal a lease based on age.

Return the issue link, verdict, PR link if any, checks and any blocker. If no issue is available, say so rather than duplicating another run.
