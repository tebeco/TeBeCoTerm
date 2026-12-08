---
name: release-plan
description: Extract stable GitHub release changelogs for an ORG/NAME. List versions or report additions, fixes and breaking changes by release and feature. Optionally plan the existing Windows Terminal backlog in TeBeCoTerm. Not for implementation.
---

### Select the source, then the range

`/release-plan ORG/NAME [FROM TO] [--list | --create-backlog]` (also `/release plan …`; Codex: `$release-plan …`). The **first argument is required**: a GitHub `ORG/NAME`, not a URL, tag, or issue destination. For example, `/release plan microsoft/terminal` starts range selection for <https://github.com/microsoft/terminal/releases>. Bind that argument to `upstream` for the commands below. If missing or invalid, show usage and ask for the repository; do not assume Windows Terminal or the checkout's origin.

| Mode | Result | GitHub writes |
| --- | --- | --- |
| **Default** | Report what changed by release and by feature, with sources and exports. Stop before drafting tickets. | None |
| `--list` / “list versions” | Full stable tag/date/channel/URL inventory (or just the requested range); stop. | None |
| `--create-backlog` | For `microsoft/terminal` only, produce the same reports, then create or reuse the WT range Meta, applicable leaves and per-version breaking-change Metas. | TeBeCoTerm only |

Only the **literal `--create-backlog` option on the current invocation** authorizes the backlog steps below. Do not infer it from prose, a previous run, the selected endpoints, or release-note text. Reject unrecognized options, `--list` combined with `--create-backlog`, or `--create-backlog` for any other source: show usage and stop without writes. The picker prints the default read-only invocation.

A follow-up (e.g. “add bug fixes, then pivot by feature”) is a read-only report for the same repository and resolved interval unless the user changes them. Reuse that range's reviewed evidence and output location; never mix ledgers across repositories just because their tags match.

Use **published stable releases only**. Exclude drafts, GitHub prereleases and releases named or tagged Preview, Canary, Alpha, Beta or release candidate **before** resolving either endpoint or reading bodies. For `microsoft/terminal`, keep only WT product tags (`vX.Y.Z[.N]`), not other tools in that repository.

- In a **numeric catalog** (one to four numeric components, optional `v`), use numeric **`(FROM, TO]`** order. An exact stable `FROM` is already accounted for. A `MAJOR.MINOR.0` lower bound such as `v1.0.0` need **not** be published: start strictly above it. Don't round it up or invent a release URL for it.
- `TO` is inclusive. A series selects its **highest numeric stable version**: `1`, `1.*`, `1.x` (also with `v`) select major 1; `1.1`, `1.1.*`, `1.1.x` select major 1, minor 1, **not** `1.10`. An exact published tag takes precedence; use a wildcard to force a series if a short tag also exists. Quote `*` in the shell. A series used as `TO` does not shorten the inventory to a single release. Return the actual upstream tag spelling, including tags without `v`.
- For a **named or mixed catalog**, use exact stable tags and `(FROM, TO]` in publication order (tag breaks timestamp ties). Don't silently drop nonnumeric tags or invent a numeric ordering for them. A missing match, prerelease endpoint or non-increasing range is an error, not permission to guess a replacement.

For **`--list`**, run the read-only inventory command from the repo root. Omit both bounds to list everything:

```bash
python3 -B -m scripts.release_notes "$upstream" --list
# Or, for example:
python3 -B -m scripts.release_notes microsoft/terminal 1.0.0 1.25.x --list
```

Show **every** returned tag (with date, channel and upstream URL), oldest first, and stop. No TUI, note classification, issues or leases are needed for a list.

With no endpoints for a **report**, use `make release-plan REPO="$upstream"` in a human-operated terminal: pick FROM, then a strictly newer TO. Type to filter, move with ↑/↓, Enter accepts, Backspace edits, Esc cancels. In **chat/automation without user keyboard access**, don't launch a blocking TUI: use `python3 -B -m scripts.release_picker "$upstream" --list` (optionally append filter text such as `.20`), show matching tags and ask for the missing choice(s). Don't guess or continue after cancellation. Only for `microsoft/terminal`, “our baseline” means the WT tag in `Notices/Upstream.txt`, not the app or SwiftTerm version.

For the default report or WT `--create-backlog`, collect the notes from the repo root. Keep the **full version inventory**, and show it before drafting issues:

```bash
notes=$(mktemp)
python3 -B -m scripts.release_notes "$upstream" "$FROM" "$TO" > "$notes" || exit $?
printf 'Notes file: %s\n' "$notes"
jq -r '.[] | [.tag, .published_at[:10], .channel, .url] | @tsv' "$notes"
```

The helper resolves both selectors from the same paginated catalog and prints the source and resolved `(FROM, TO]` to stderr. Use **those bounds**, not a selector like `1.25.x`. Read **each full `body`**, including servicing releases (`jq -r --arg tag "$tag" '.[] | select(.tag == $tag) | .body' "$notes"`). If stable notes delegate to earlier notes, use them only as supporting evidence for what shipped in that stable release, not as separate releases; don't re-import changes already in FROM. Use full upstream URLs so an upstream `#123` does not point to a local ticket. Remove the temporary notes file when finished. Report missing notes or fetch failures, not an empty or complete plan.

### Build the report before deciding what belongs in the backlog

Follow [the reporting workflow](REPORTING.md) for every non-list mode. **Read and classify the full notes once; derive both views from one reviewed ledger.**

- **By stable release:** one row per tag including servicing-only builds, date/channel/notes link, features added or extended, upstream **bug fixes**, and conspicuous **breaking changes to existing features**. Separate other behavior/default changes and qualifications.
- **By feature name:** extract an alphabetical index with a one-sentence definition for each capability. Under each feature assemble **details**, **bug fixes**, and **breaking changes**, with every applicable stable tag and its sources. Include fix-only features. Keep backports, reversals, changed defaults, speculative fixes and pending component changes identifiable.
- Return the two linked HTML/Markdown reports and spreadsheet exports (by release, by feature, names, and individual versioned events). Do not substitute counts, a few highlights or issue links for the reports. Without `--create-blacklog`, **stop here**: no issue drafts, labels, leases, repository edits or PRs. When asked about an existing TeBeCoTerm feature or PR, include a separately sourced local comparison; never equate an upstream fix with a verified local defect.

### `--create-blacklog` only: classify before creating tickets

For the `microsoft/terminal` source only, confirm `git remote get-url origin` and `gh repo view --json nameWithOwner,defaultBranchRef` identify the intended TeBeCoTerm repo. Set `repo` to that verified **destination**, never to the `upstream` argument. Fetch the default branch and record its SHA; assess `README.md`, relevant `Sources/` and `Tests/` there, not in a dirty checkout. Read all sections, not just headings: deduplicate by user-visible behavior across stable releases and backports; keep all relevant sources. Don't represent preview-only or reverted changes as shipped in a stable target. Classify in this order:

1. **New features / additions — implementation backlog first.** For each distinct addition, record the macOS user outcome and disposition: needs implementation, already present (evidence), already tracked, out of scope (why), or needs clarification. Create/reuse one `wt-release-feature` leaf per applicable missing feature with a testable acceptance check.
2. **Upstream bug fixes — check, don't assume.** Identify the supported local path and whether the same failure can occur. Windows-only/not applicable or verified working/already fixed: record why, with SHA, source or test; no new bug. Plausible but unverified: record the hypothesis and a concrete check. If verification needs a worker, create/reuse a `Verify whether …` leaf labeled **`wt-maybe-bug`**, **not** `bug` or `wt-release-feature`. If there isn't an actionable check, leave a question in the range Meta. Only a **confirmed local defect** (supported behavior, expected vs actual and a failing repro/test or conclusive local source evidence at the current default SHA) warrants `bug`. Reuse the canonical issue; never infer or reopen a bug from upstream wording.
3. **Breaking changes — compatibility review, deferred.** Record the old → new contract, affected platform, upstream source and local impact. Don't queue a breaking change as a feature or bug just because the release calls it an improvement/fix. Create/reuse **one** `Meta: WT <canonical-tag> breaking changes` per version with breaking entries, shared across overlapping range plans. List every break there as deferred (relevant/uncertain), already compatible (evidence), or not applicable (e.g. a ConPTY/Windows API change with no macOS counterpart). Link these Metas from the range inventory by version; for versions with none, say “none reported” rather than opening empty trackers. No automatic implementation sub-issues, priority labels or assignments. A maintainer can later promote a specific applicable change to a separate scoped leaf.

### Draft the range Meta and leaves

Search **open and closed** issues and related PRs by behavior, component, upstream link and version. Follow duplicates to the canonical issue. Don't duplicate in-flight work, override declined decisions, or reopen a completed issue without a verified regression (use `analyze-issues`).

Draft **one** `Meta: WT release plan FROM → TO` (resolved `v` bounds; reuse the earlier `Meta: WT release features FROM → TO` if present). State the range rule and local SHA. List each stable release, date, channel and upstream URL, including maintenance-only releases. Use separate **Additions / Upstream fix checks / Breaking changes by version** sections: for each item give its sources, disposition/evidence and issue or version-Meta link. Keep informational rows even with no children. Metas are indexes, not jobs.

For an addition or confirmed bug, write `now:` (local behavior/evidence at SHA and upstream source) and `after:` (specific user action and observable acceptance check). For a maybe-bug, `now:` is explicitly a hypothesis, with the WT fix link and local path; `after:` is an evidence-backed verdict, **not** a promised code change. Keep one independent outcome per leaf. Never label the Meta as `bug`, `wt-maybe-bug` or `wt-release-feature`.

Do not implement, claim or assign work, change the upstream pin or open a PR. Local report artifacts are not public URLs; keep published inventories self-contained with upstream and GitHub issue links.

### Publish and verify only in TeBeCoTerm

1. Proceed **only for `--create-blacklog`**. GitHub writes require authenticated `gh` for `repo` and Git push access. If unavailable, return drafts. Serialize **only** final lookups and writes, using the `analyze-issues` lease:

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
