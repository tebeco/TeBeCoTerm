---
name: wt-release-plan
description: Select a stable Windows Terminal release range and plan additions, upstream fix checks and deferred breaking changes in GitHub. Use for release-note analysis and backlog planning, not implementation.
---

### Select the range and read every stable release

Use `wt-release-plan FROM TO` (add `--dry-run` for drafts without GitHub writes, or `--list` for the inventory only). Use **published stable releases only** for the picker, `--list`, dry runs and published plans. Exclude drafts, GitHub prereleases and builds named Preview, Canary, Alpha, Beta or release candidate **before** resolving either endpoint or reading any bodies. Select releases in numeric **`(FROM, TO]`** order:

- An exact stable `FROM` is already accounted for. A `MAJOR.MINOR.0` lower bound such as `v1.0.0` need **not** be published: start with the first stable build strictly above it. Don't ask for a replacement tag or round it up to the first real build, which would skip that release.
- `TO` is inclusive. On either endpoint, a series selects its **highest numeric stable version**. `1`, `1.*`, `1.x`, `v1`, `v1.*` and `v1.x` mean latest in major 1. `1.1`, `1.1.*`, `1.1.x`, `v1.1`, `v1.1.*` and `v1.1.x` mean latest in minor 1 of major 1, **not** `1.10`. Quote `*` in the shell. A series used as `FROM` is already accounted for; one used as `TO` does not shorten the inventory to a single release. Other three- and four-component versions must match exact published stable tags. If an exact prerelease or a series with no stable releases is requested, report no matching stable release; do not silently substitute another tag or series.

For **“list versions from … through …”** or `--list`, run the read-only inventory command from the repo root, for example:

```bash
python3 -B -m scripts.wt_release_notes --list 1.0.0 1.25.x
```

Show **every** returned tag (with date, channel and upstream URL), oldest version first, and stop. Don't substitute a few choices, one tag per minor, or just a count. No TUI, note classification, issues or leases are needed for a list.

With no endpoints and a **human-operated terminal**, use `make wt-release-plan`: pick FROM, then a strictly newer TO. Type a major or major.minor selector (e.g. `v1` or `1.25.x`) to browse just that series, newest selectable build first. Other text filters anywhere in the tag (`.20` matches `v1.20.x` and `v2.3.20`), move with ↑/↓, Enter accepts, Backspace edits, Esc cancels. Use the printed pair for the analysis; the picker itself never publishes. In **chat/automation without user keyboard access**, don't launch a blocking TUI: offer the terminal command or use `python3 -B -m scripts.wt_release_picker --list '.20'` (omit the filter to list all), show matching tags and ask for the missing choice(s). Don't guess or continue after cancellation. For “our baseline” use the WT tag in `Notices/Upstream.txt`, not the app or SwiftTerm version.

For a plan (including `--dry-run`), collect the notes from the repo root and show the **full version inventory** before drafting issues:

```bash
notes=$(mktemp)
python3 -B -m scripts.wt_release_notes "$FROM" "$TO" > "$notes" || exit $?
printf 'Notes file: %s\n' "$notes"
jq -r '.[] | [.tag, .published_at[:10], .channel, .url] | @tsv' "$notes"
```

The helper resolves both selectors from the same paginated `microsoft/terminal` catalog and prints the resolved `(FROM, TO]` bounds to stderr. Use **those bounds** for the plan, issue searches and titles, not `1.25.x`. Identify an unpublished `FROM` as a numeric boundary, not a release; never invent release notes or a URL for it. A missing match or non-increasing resolved range is an error; stop rather than guessing another build. The JSON contains every stable release in that interval in numeric order, including servicing releases. Read **each full `body`** (`jq -r --arg tag "$tag" '.[] | select(.tag == $tag) | .body' "$notes"`). If stable notes delegate to earlier notes, use them only as supporting evidence for what shipped in that stable release, not as separate releases; don't re-import changes already in FROM. Use full upstream URLs so a WT `#123` does not point to a local ticket. Remove the temporary notes file when finished. Report missing notes or fetch failures, not an empty or complete plan.

### Classify before creating tickets

Confirm `git remote get-url origin` and `gh repo view --json nameWithOwner,defaultBranchRef` identify the intended TeBeCoTerm repo. Set `repo` to its `OWNER/REPO`. Fetch the default branch and record its SHA; assess `README.md`, relevant `Sources/` and `Tests/` there, not in a dirty checkout. Read all sections, not just headings: deduplicate by user-visible behavior across stable releases and backports; keep all relevant sources. Don't represent preview-only or reverted changes as shipped in a stable target. Classify in this order:

1. **New features / additions — implementation backlog first.** For each distinct addition, record the macOS user outcome and disposition: needs implementation, already present (evidence), already tracked, out of scope (why), or needs clarification. Create/reuse one `wt-release-feature` leaf per applicable missing feature with a testable acceptance check.
2. **Upstream bug fixes — check, don't assume.** Identify the supported local path and whether the same failure can occur. Windows-only/not applicable or verified working/already fixed: record why, with SHA, source or test; no new bug. Plausible but unverified: record the hypothesis and a concrete check. If verification needs a worker, create/reuse a `Verify whether …` leaf labeled **`wt-maybe-bug`**, **not** `bug` or `wt-release-feature`. If there isn't an actionable check, leave a question in the range Meta. Only a **confirmed local defect** (supported behavior, expected vs actual and a failing repro/test or conclusive local source evidence at the current default SHA) warrants `bug`. Reuse the canonical issue; never infer or reopen a bug from upstream wording.
3. **Breaking changes — compatibility review, deferred.** Record the old → new contract, affected platform, upstream source and local impact. Don't queue a breaking change as a feature or bug just because the release calls it an improvement/fix. Create/reuse **one** `Meta: WT <canonical-tag> breaking changes` per version with breaking entries, shared across overlapping range plans. List every break there as deferred (relevant/uncertain), already compatible (evidence), or not applicable (e.g. a ConPTY/Windows API change with no macOS counterpart). Link these Metas from the range inventory by version; for versions with none, say “none reported” rather than opening empty trackers. No automatic implementation sub-issues, priority labels or assignments. A maintainer can later promote a specific applicable change to a separate scoped leaf.

### Draft the range Meta and leaves

Search **open and closed** issues and related PRs by behavior, component, upstream link and version. Follow duplicates to the canonical issue. Don't duplicate in-flight work, override declined decisions, or reopen a completed issue without a verified regression (use `analyze-issues`).

Draft **one** `Meta: WT release plan FROM → TO` (resolved `v` bounds; reuse the earlier `Meta: WT release features FROM → TO` if present). State the range rule and local SHA. List each stable release, date, channel and upstream URL, including maintenance-only releases. Use separate **Additions / Upstream fix checks / Breaking changes by version** sections: for each item give its sources, disposition/evidence and issue or version-Meta link. Keep informational rows even with no children. Metas are indexes, not jobs.

For an addition or confirmed bug, write `now:` (local behavior/evidence at SHA and upstream source) and `after:` (specific user action and observable acceptance check). For a maybe-bug, `now:` is explicitly a hypothesis, with the WT fix link and local path; `after:` is an evidence-backed verdict, **not** a promised code change. Keep one independent outcome per leaf. Never label the Meta as `bug`, `wt-maybe-bug` or `wt-release-feature`.

Do not implement, claim or assign work, change the upstream pin or open a PR. For `--dry-run`/read-only, return the range Meta, proposed version Metas, leaf drafts, labels and reuse links and stop. No issues, labels or leases are created.

### Publish and verify only in TeBeCoTerm

1. GitHub writes require authenticated `gh` for `repo` and Git push access. If unavailable, return drafts. Serialize **only** final lookups and writes, using the `analyze-issues` lease:

   ```bash
   lease="$(git rev-parse --show-toplevel)/scripts/issue-lease.sh"
   receipt=$("$lease" acquire triage) || exit $?
   printf 'Triage lease receipt: %s\n' "$receipt"
   ```

   Save the receipt across shell calls. In a single publishing script install `trap '"$lease" release triage "$receipt"' EXIT` after acquiring. On exit 3 wait briefly or return drafts; on other acquisition errors stop.
2. Under the lease, re-list issues directly (`gh api --paginate "repos/$repo/issues?state=all&per_page=100" --jq '.[] | select(.pull_request == null) | [.number,.state,.title] | @tsv'`). Reuse matching range and per-tag Metas, leaves and partial runs. Merge updates into the current body; preserve human edits and unrelated labels. Never make a second issue to change its category.
3. Create missing Metas with `gh issue create -R "$repo" --title "$title" --body-file "$meta_body"`. Check existing labels (`gh api --paginate "repos/$repo/labels?per_page=100" --jq '.[].name'`). Only create a missing label needed by this publication, e.g. `gh label create wt-maybe-bug -R "$repo" --color FBCA04 --description 'Upstream fix awaiting local verification; not a confirmed bug'` or `gh label create wt-release-feature -R "$repo" --color 1D76DB --description 'WT release feature to implement'`. Use the existing `bug` label only after confirmation.
4. Create missing leaves with `gh issue create -R "$repo" --title "$title" --body-file "$child_body" --label "$label"`. On reuse add only the appropriate missing label (`gh issue edit "$child" -R "$repo" --add-label "$label"`); when promoting a verified candidate, update `now:`/`after:` from a hypothesis/verdict to the observed failure/expected behavior, record evidence and **replace** `wt-maybe-bug` with `bug`, never both. Capture actual URLs/numbers. Attach actionable implementation and verification leaves as **native sub-issues** of the range Meta. With `meta` and `child` set to issue numbers, list current children and skip existing relationships. For a missing relationship use the child's database **ID**:

   ```bash
   children="repos/$repo/issues/$meta/sub_issues"
   gh api --paginate "$children?per_page=100" --jq '.[].number'
   child_id=$(gh api "repos/$repo/issues/$child" --jq '.id') &&
     gh api --method POST "$children" -F sub_issue_id="$child_id" --silent
   ```

   Never displace another parent. If already parented elsewhere or linking fails, reference the canonical issue and report it as **not attached**. Link per-version breaking Metas by URL, not as implementation children. Re-read state after any uncertain write before retrying.
5. Update Meta inventories with actual links (`gh issue edit "$meta" -R "$repo" --body-file "$updated_body"`). Verify by re-listing native children and checking labels. On **every exit after acquisition** release only your receipt: `"$lease" release triage "$receipt"`. Report Meta URLs, created/reused leaves by category, skipped/deferred items and any failed writes. Hand off unblocked features and confirmed bugs to `process-issues`; `wt-maybe-bug` leaves go there for **verification first**, never straight to a fix.
