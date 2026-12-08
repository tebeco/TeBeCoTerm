---
name: analyze-issues
description: Audit TeBeCoTerm user workflows, reproduce bugs, and create, reuse, or reopen focused GitHub issues. Use for bug hunts, interaction or Windows Terminal parity analysis, not for implementing fixes.
---

### Gather evidence in parallel

1. Take a requested surface (e.g. split lifecycle, shortcut dispatch, or tab strip). Without a scope, start with the reported user workflows. Multiple analysts can take different surfaces; **do not claim a fix or change production code**. Confirm `origin` and `gh repo view --json nameWithOwner,defaultBranchRef` identify the intended repository. Fetch the default branch and record its SHA and OS. Use a disposable detached worktree at that revision for probes; don't switch or clean a shared checkout.
2. Read `README.md`, the relevant `Sources/TeBeCoTerm` paths and `Tests/TeBeCoTermTests`. For WT parity use the **pinned commit** in `Notices/Upstream.txt` and its `defaults.json` keybindings, not the latest release. Distinguish an intentional macOS alias or an out-of-scope feature from a broken supported action.
3. Run `make test` for a baseline. Exercise the user entry point: for split/close, compare visible bounds, PID, first responder and actual typed output before and after ⌘W or `exit`; for shortcuts, send a key with the terminal focused rather than calling the action; for tabs, hit-test/click the visible × at normal and narrow widths. Use a disposable profile/PTY and settings, not the user's shells or settings file. If a GUI isn't available, cite a concrete source-level mismatch as such. A missing test or a guess is not a reproduced bug.
4. Capture a minimal repro and observable pass condition for each independent behavior. Search existing **open and closed** issues and related PRs by symptom, action and affected component, not just exact title. Read plausible matches and their closure reason. If asked for a read-only audit, or if GitHub access fails, return findings/draft bodies without claiming anything was filed.

### Publish without duplicate tickets

Only serialize the **final lookup and write**. Check `gh` authentication and Git push access. From the skill checkout, set `repo` to `OWNER/REPO` and acquire the shared publishing lease:

```bash
lease="$(git rev-parse --show-toplevel)/scripts/issue-lease.sh"
receipt=$("$lease" acquire triage) || exit $?
```

Save the receipt. Exit 3 means another publisher is active: wait briefly and retry, or leave drafts; on other errors stop. Under the lease, re-read the tracker directly (search results can lag):

```bash
gh api --paginate "repos/$repo/issues?state=all&per_page=100" \
  --jq '.[] | select(.pull_request == null) | [.number,.state,.title] | @tsv'
```

- **Upstream fix / `wt-maybe-bug`:** an upstream release note is a lead, not a local defect. Reuse an existing verification leaf; only replace `wt-maybe-bug` with `bug` after evidence of the failure on the current default branch. Record verified working or out-of-scope behavior without filing a bug; leave an inconclusive candidate neutral. See `process-issues` for the verification handoff.
- **Same open issue:** reuse its URL; comment only with genuinely new evidence. If a PR is in flight, link the evidence there or on its issue instead of filing a duplicate.
- **Same closed issue:** if its `after:` now fails on the latest default branch, `gh issue reopen N -R "$repo" --comment 'Regression at <SHA>: <repro and result>'`. If still fixed, leave it closed. Follow a duplicate to the canonical issue; do not undo a maintainer's `not planned`/`wontfix` decision without agreement.
- **New issue:** one narrow title, one verifiable outcome, no dependency on an umbrella refactor. Choose an existing label (`bug` for a defect, `enhancement` for a feature request). Save just the two fields below in a temporary body file, then run `gh issue create -R "$repo" --title "$title" --label "$label" --body-file "$body_file"`. Track distinct goals separately; an optional **Tracking:** index can link children, never block them.

  ```text
  now: <action, observed result and evidence>

  after: <what the user can do and how to verify it>
  ```

If a write has an uncertain result, re-list/read before retrying. Release on every exit path with `"$lease" release triage "$receipt"`; don't hold it during testing or wait on an issue worker. For a stranded lease ask the owner/maintainer to confirm the run stopped and release its receipt; never delete someone else's branch. Report **created / reopened / already tracked** URLs, the revision and checks, and any unverified reports separately. No findings is a valid result.
