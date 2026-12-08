---
name: show-backlog
description: Show TeBeCoTerm’s open GitHub issues and let the user choose exactly one to hand off to process-issues. Use when the user wants to browse the backlog rather than have an issue picked for them.
---

### Show the backlog (read-only)

From the repository root, confirm `git remote get-url origin` and `gh repo view --json nameWithOwner` identify the same TeBeCoTerm repository. Read the active issue leases and all pages of open issues. If a read fails or the repositories differ, report the problem and stop; a failed lookup is not an empty backlog.

```bash
git ls-remote --refs origin 'refs/heads/agents/leases/issue-*' || exit $?
gh api graphql --paginate -F owner='{owner}' -F name='{repo}' -f query='
  query($owner: String!, $name: String!, $endCursor: String) {
    repository(owner: $owner, name: $name) {
      issues(states: [OPEN], first: 100, after: $endCursor, orderBy: {field: CREATED_AT, direction: ASC}) {
        nodes {
          number title url
          labels(first: 100) { nodes { name } }
          assignees(first: 1) { nodes { login } }
          subIssuesSummary { total }
          issueDependenciesSummary { blockedBy }
          closedByPullRequestsReferences(first: 1, includeClosedPrs: false) { nodes { url } }
        }
        pageInfo { hasNextPage endCursor }
      }
    }
  }' --jq '.data.repository.issues.nodes[]'
```

Show a table with **linked #number, title, labels, status**, in issue-number order. Mark unassigned leaves as candidates unless there is a known reason not to: an `issue-N` lease, an open blocker, or an open fixing PR (drafts count). Show unavailable items with the reason, including assignees. Parents with sub-issues and `Tracking:` / `Meta:` indexes are for context, not selection. If there are no candidates, say so and stop.

### Wait for one choice

Ask **“Which issue should I process? Reply with one issue number, or cancel.”** End the turn and wait, even if there is only one candidate. Do not claim, comment, assign, create a worktree, or edit anything while browsing.

- Accept one displayed candidate’s GitHub number (`N` or `#N`), not a row position. On an ambiguous, multiple, or unavailable choice, ask again without starting work. On cancel, stop.
- Recheck the selected issue’s availability before handoff. Follow [process-issues](../process-issues/SKILL.md) with **that explicit number only**, never its automatic pick mode. Let it handle the lease, worktree, tests and PR. If the issue closed or became unavailable, including a lost lease race, report why and refresh the choices. Never reopen it or substitute another issue without a new selection. Stop after processing the one chosen issue.
