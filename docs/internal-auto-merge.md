# Internal auto-merge; manual fork merges

GitHub's **Allow auto-merge** setting is off because it cannot exclude fork
PRs. The repository has no merge queue. A maintainer manually merges a fork
PR at the exact reviewed head once the required checks pass. For example, take
the full head commit ID from the revision you reviewed, then use:

```bash
gh pr merge "$fork_pr_url" --merge --match-head-commit "$reviewed_head"
```

Approving a workflow run or review, or getting a green CI result, does not
schedule a merge. Fork CI isolation is separate from the merge policy. A
fork-owned build is informational: without trusted evidence against current
`main`, hold the PR for intake, even if a green badge appears.

## Opting in an internal PR

From the authenticated maintainer's machine, follow the
[trusted-main invocation](../AGENTS.md). Use one upstream PR URL and the full
head commit ID you actually intend to merge. The local process polls for up to
45 minutes, does not need new credentials, and can be stopped. It is not a
server-side subscription: if your machine stops waiting, the PR stays open
unless a merge has already been submitted. Stop the waiter before changing
its PR's target or putting it back on hold.

The waiter does not listen for PR text, labels, or comments, check out or run
candidate code, or identify origin by author or branch name. It rechecks
GitHub's immutable head and base repository IDs, `main` target, readiness,
and expected head on each poll. Only a clean PR with `mergeable: true` gets
one head-bound merge request. The API accepts an expected head, not an
expected base; GitHub enforces the current branch rules when merging. A stale
branch, updated head or exhausted wait needs a fresh opt-in, not an automatic
rebase, queue, or retry. A failed or ambiguous response needs a state check
before opting in again.

Keep the strict up-to-date **macOS build and test** protection, merge commits
as the only repository merge method, and automatic cleanup for eligible
same-repository head branches. Don't add a different unattended merge path
for fork PRs (native auto-merge, queue, app, or bot).
