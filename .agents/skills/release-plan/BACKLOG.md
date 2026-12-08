# Create the TeBeCoTerm backlog

Use this workflow **only** after completing the reports for `microsoft/terminal` with the literal `--create-backlog` option on the current `/release-plan` invocation (or its `/release plan` alias). All issue examples below are illustrative, not authorization. The destination is TeBeCoTerm, **never** the upstream project.

## Decide what is work

For the `microsoft/terminal` source only, confirm `git remote get-url origin` and `gh repo view --json nameWithOwner,defaultBranchRef` identify the intended TeBeCoTerm repo. Set `repo` to that verified **destination**, never to the `upstream` argument. Fetch the default branch and record its SHA; assess `README.md`, relevant `Sources/` and `Tests/` there, not in a dirty checkout. Read all sections, not just headings: deduplicate by user-visible behavior across stable releases and backports; keep all relevant sources. Don't represent preview-only or reverted changes as shipped in a stable target. Classify in this order:

1. **New features / additions — implementation backlog first.** For each distinct addition, record the macOS user outcome and disposition: needs implementation, already present (evidence), already tracked, out of scope (why), or needs clarification. Create/reuse one `wt-release-feature` leaf per applicable missing feature with a testable acceptance check.
2. **Upstream bug fixes — check, don't assume.** Identify the supported local path and whether the same failure can occur. Windows-only/not applicable or verified working/already fixed: record why, with SHA, source or test; no new bug. Plausible but unverified: record the hypothesis and a concrete check. If verification needs a worker, create/reuse a `Verify whether …` leaf labeled **`wt-maybe-bug`**, **not** `bug` or `wt-release-feature`. If there isn't an actionable check, leave a question in the range Meta. Only a **confirmed local defect** (supported behavior, expected vs actual and a failing repro/test or conclusive local source evidence at the current default SHA) warrants `bug`. Reuse the canonical issue; never infer or reopen a bug from upstream wording.
3. **Breaking changes — compatibility review, deferred.** Record the old → new contract, affected platform, upstream source and local impact. Don't queue a breaking change as a feature or bug just because the release calls it an improvement/fix. Create/reuse **one** `Meta: WT <canonical-tag> breaking changes` per version with breaking entries, shared across overlapping range plans. List every break there as deferred (relevant/uncertain), already compatible (evidence), or not applicable (e.g. a ConPTY/Windows API change with no macOS counterpart). Link these Metas from the range inventory by version; for versions with none, say “none reported” rather than opening empty trackers. No automatic implementation sub-issues, priority labels or assignments. A maintainer can later promote a specific applicable change to a separate scoped leaf.

Search **open and closed** issues and related PRs by behavior, component, upstream link and version. Follow duplicates to the canonical issue. Don't duplicate in-flight work, override declined decisions, or reopen a completed issue without a verified regression (use `analyze-issues`).

## Draft one range Meta: history by feature, work by outcome

Title: `Meta: WT release plan <FROM> → <TO>` with the resolved `v` bounds. Reuse an existing range Meta, including the older `Meta: WT release features <FROM> → <TO>` title. Use this body outline:

| Section | Contents |
| --- | --- |
| Scope | Upstream repository, resolved `(FROM, TO]`, TeBeCoTerm default-branch SHA, and any gaps in coverage. |
| Stable release inventory | One row per stable tag, including servicing-only builds: date, channel, upstream URL, and link to that version's breaking-change Meta or **none reported**. |
| Feature index | Group the report's canonical feature names by area (e.g. **Tabs, panes & windows**, **Input & clipboard**, **Text, rendering & VT**, **Settings & profiles**). List names alphabetically within each area. Include fix-only features. |

For **each named feature**, give its one-sentence definition and three sections: **Details / additions**, **Bug fixes / local checks**, and **Breaking changes**. For each outcome give all applicable stable tags and upstream links, local disposition/evidence, and the canonical leaf or version-Meta link if there is one. Keep other defaults, unconfirmed fixes and pending changes separate. If the inventory outgrows the issue body, keep the index there and link to clearly titled continuation comments on that Meta; reuse them on later runs. Local report paths are not public URLs.

These are **sections, not issue types**. Don't open three issues per feature, a Meta for every feature or stable tag, or one ticket for every upstream fix. Already present, Windows-only, uncertain without an actionable check, and otherwise informational outcomes stay in the index with the reason.

## Choose parents and write issues

```text
Range Meta
  native children: actionable leaves                       (normal case)
  native children: area Metas → actionable leaves           (only at scale)
  links in the inventory: per-version breaking-change Metas (not children)
```

- **Native work items:** one leaf per independently testable local outcome. Use `wt-release-feature` for a missing capability, `wt-maybe-bug` for a concrete verification job, or `bug` for a confirmed local defect. In the body include the canonical feature name, stable source links, `now:` (local behavior and evidence at the reviewed SHA), and `after:` (an observable acceptance check). For `Verify whether …`, `now:` is explicitly a hypothesis and `after:` is an evidence-backed verdict, not a promised fix. Equivalent backports share **one leaf** with all source tags.
- **Extra nesting only for capacity:** normally attach leaves directly to the range Meta. Before publishing, count existing direct children (including closed ones) plus the distinct new attachments, **not** release notes or named features. If the plan would reach or exceed [GitHub's 100 direct children per parent](https://docs.github.com/en/issues/tracking-your-work-with-issues/using-issues/adding-sub-issues), use exactly one extra level for new work: `range Meta → area Meta → leaf`. Create/reuse `Meta: WT release plan <FROM> → <TO>: <area>` only for areas with actionable children. Split an oversized area into narrower sibling areas, not deeper levels. Reuse that layout on reruns. Preserve existing parents; if there's no slot for a new area or leaf, link the canonical issue and report it as **not attached** rather than moving other work.
- **Compatibility decisions:** a `Meta: WT <canonical-tag> breaking changes` contains one row per shipped break: feature, old → new contract, affected platform/migration, stable source, local disposition/evidence. Link it from the release inventory **and** the affected feature entries. Reuse it across ranges. No empty version trackers, automatic work items, or assignments. Only a separate, explicitly approved local change becomes a leaf. Never give a range, area or version Meta a worker label.

**Example — OSC 52 clipboard writes:** a [per-profile permission](https://github.com/microsoft/terminal/releases/tag/v1.22.10352.0) might warrant one addition if missing on macOS (acceptance: the same write updates the clipboard when allowed and leaves it unchanged when denied). The hang during a simultaneous title change appears in [v1.24.12741.0](https://github.com/microsoft/terminal/releases/tag/v1.24.12741.0) and [v1.25.2733.0](https://github.com/microsoft/terminal/releases/tag/v1.25.2733.0): at most **one** verification leaf if there is a plausible local path. The latter release also restricts writes to the focused pane: record that independently in `Meta: WT v1.25.2733.0 breaking changes`, **not** as part of the permission feature or hang fix.

## Publish and verify only in TeBeCoTerm

1. Proceed **only for `--create-backlog`**. GitHub writes require authenticated `gh` for `repo` and Git push access. If unavailable, return drafts. Serialize **only** final lookups and writes, using the `analyze-issues` lease:

   ```bash
   lease="$(git rev-parse --show-toplevel)/scripts/issue-lease.sh"
   receipt=$("$lease" acquire triage) || exit $?
   printf 'Triage lease receipt: %s\n' "$receipt"
   ```

   Save the receipt across shell calls. In a single publishing script install `trap '"$lease" release triage "$receipt"' EXIT` after acquiring. On exit 3 wait briefly or return drafts; on other acquisition errors stop.
2. Under the lease, re-list issues directly (`gh api --paginate "repos/$repo/issues?state=all&per_page=100" --jq '.[] | select(.pull_request == null) | [.number,.state,.title] | @tsv'`). Recheck the planned parentage and available slots under the lease. Reuse matching range, area and per-tag Metas, leaves and partial runs. Merge updates into the current body; preserve human edits and unrelated labels. Never make a second issue to change its category.
3. Create the range Meta first if missing, then any needed area and per-version Metas with `gh issue create -R "$repo" --title "$title" --body-file "$meta_body"`. Check existing labels (`gh api --paginate "repos/$repo/labels?per_page=100" --jq '.[].name'`). Only create a missing label needed by this publication, e.g. `gh label create wt-maybe-bug -R "$repo" --color FBCA04 --description 'Upstream fix awaiting local verification; not a confirmed bug'` or `gh label create wt-release-feature -R "$repo" --color 1D76DB --description 'WT release feature to implement'`. Use the existing `bug` label only after confirmation.
4. Create missing leaves with `gh issue create -R "$repo" --title "$title" --body-file "$child_body" --label "$label"`. On reuse add only the appropriate missing label (`gh issue edit "$child" -R "$repo" --add-label "$label"`); when promoting a verified candidate, update `now:`/`after:` from a hypothesis/verdict to the observed failure/expected behavior, record evidence and **replace** `wt-maybe-bug` with `bug`, never both. Capture the URL printed by each `gh issue create` (its last path component is the issue number). For each planned **native** edge, pass the parent and child **numbers**: range/leaf normally; range/area and area/leaf at scale. Skip an existing edge; for a missing edge the POST takes the child's database **ID**:

   ```bash
   attach_if_missing() {
     local parent=$1 child=$2 api="repos/$repo/issues" numbers child_id
     numbers=$(gh api --paginate "$api/$parent/sub_issues?per_page=100" --jq '.[].number') || return 1
     if grep -Fxq -- "$child" <<< "$numbers"; then return 0; fi
     child_id=$(gh api "$api/$child" --jq '.id') || return 1
     gh api --method POST "$api/$parent/sub_issues" -F sub_issue_id="$child_id" -F replace_parent=false --silent
   }
   attach_if_missing "$parent" "$child"
   ```

   Never displace another parent. If already parented elsewhere or linking fails, reference the canonical issue and report it as **not attached**. Never attach a per-version breaking Meta as a native child. Re-read state after any uncertain write before retrying.
5. Update Meta inventories with actual links (`gh issue edit "$meta" -R "$repo" --body-file "$updated_body"`). Re-list direct children of the range and of each area Meta used. Verify the planned edges, worker labels, and links from release and feature entries to the correct version trackers. On **every exit after acquisition** release only your receipt: `"$lease" release triage "$receipt"`. Report range, area (if any) and version Meta URLs, created/reused leaves by category, skipped/deferred items, unattached links and any failed writes. Hand off unblocked features and confirmed bugs to `process-issues`; `wt-maybe-bug` leaves go there for **verification first**, never straight to a fix.

Do not implement, claim or assign work, change the upstream pin or open a PR as part of backlog publication.
