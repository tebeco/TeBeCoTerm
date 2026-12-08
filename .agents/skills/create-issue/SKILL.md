---
name: create-issue
description: Draft or file one TeBeCoTerm GitHub issue from a supplied bug report or feature request so process-issues can pick it up. Use for a specific request, not a bug hunt or a fix.
---

### Turn the report into one task

- Identify one behavior a worker can change and verify in one PR. If the report mixes independent problems, propose a split and ask which to file; don't turn them into a tracking issue.
- Give it a short, action-oriented title. Use `bug` for a defect or `enhancement` for a requested capability. Keep the body to **two plain-text fields separated by a blank line**:
  - `now:` Give the shortest steps to see the actual result, or the current limitation/workaround for an enhancement. Include relevant evidence (e.g. version, platform, or source link). Distinguish the reporter's observations from checks you ran.
  - `after:` Describe the user-visible result and how a worker can tell it passes, including what should remain unchanged if relevant. Specify behavior, not a guessed implementation.
- If either field would require guessing, ask for the missing detail before filing. For a draft or preview request, return the title, label and body without taking a lease or writing to GitHub.

Example from [#8](https://github.com/tebeco/TeBeCoTerm/issues/8), **Make a click on the tab × close the intended tab** (`bug`):

```text
now: Open five tabs and click a visible ×. In an AppKit probe on macOS 27.2.1 the click hit the tab strip and all five tabs stayed open.

after: Clicking × on a selected or background tab closes only that tab and its panes. Other sessions remain usable; clicking the tab label still selects it instead of closing it.
```

### Publish and hand off

1. Confirm `git remote get-url origin` and `gh repo view --json nameWithOwner,defaultBranchRef` identify the intended repository. Search open **and closed** issues and related PRs by symptom or requested behavior; read likely matches, not just their titles.
2. Follow [Publish without duplicate tickets](../analyze-issues/SKILL.md#publish-without-duplicate-tickets) for the final lookup and write. Use the shared `triage` publishing lease, not an `issue-N` worker claim. Reuse an open match; reopen a completed issue only for a verified regression on the current default branch. Use the `gh issue create` step with the drafted title, label and body only for a new issue. Release your lease on every exit. If lookup or publication is unavailable, return the draft and the reason instead of reporting success.
3. Return **created / reopened / already tracked** with the canonical issue number and URL. For an available open issue, suggest `$process-issues N` with its number; don't assign it, start a fix, or open a PR.
