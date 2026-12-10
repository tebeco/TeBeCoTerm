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
dotnet run --file scripts/release_notes.cs -- "$upstream" --list
# Or, for example:
dotnet run --file scripts/release_notes.cs -- microsoft/terminal 1.0.0 1.25.x --list
```

Show **every** returned tag (with date, channel and upstream URL), oldest first, and stop. No TUI, note classification, issues or leases are needed for a list.

With no endpoints for a **report**, use `make release-plan REPO="$upstream"` in a human-operated terminal: pick FROM, then a strictly newer TO. Type to filter, move with ↑/↓, Enter accepts, Backspace edits, Esc cancels. In **chat/automation without user keyboard access**, don't launch a blocking TUI: use `dotnet run --file scripts/release_picker.cs -- "$upstream" --list` (optionally append filter text such as `.20`), show matching tags and ask for the missing choice(s). Don't guess or continue after cancellation. Only for `microsoft/terminal`, “our baseline” means the WT tag in `Notices/Upstream.txt`, not the app or SwiftTerm version.

For the default report or WT `--create-backlog`, collect the notes from the repo root. Keep the **full version inventory**, and show it before drafting issues:

```bash
notes=$(mktemp)
DOTNET_NOLOGO=1 dotnet run --file scripts/release_notes.cs -- "$upstream" "$FROM" "$TO" > "$notes" || exit $?
printf 'Notes file: %s\n' "$notes"
jq -r '.[] | [.tag, .published_at[:10], .channel, .url] | @tsv' "$notes"
```

The helper resolves both selectors from the same paginated catalog and prints the source and resolved `(FROM, TO]` to stderr. Use **those bounds**, not a selector like `1.25.x`. Read **each full `body`**, including servicing releases (`jq -r --arg tag "$tag" '.[] | select(.tag == $tag) | .body' "$notes"`). If stable notes delegate to earlier notes, use them only as supporting evidence for what shipped in that stable release, not as separate releases; don't re-import changes already in FROM. Use full upstream URLs so an upstream `#123` does not point to a local ticket. Remove the temporary notes file when finished. Report missing notes or fetch failures, not an empty or complete plan.

### Build the report before deciding what belongs in the backlog

Follow [the reporting workflow](REPORTING.md) for every non-list mode. **Read and classify the full notes once; derive both views from one reviewed ledger.**

- **By stable release:** one row per tag including servicing-only builds, date/channel/notes link, features added or extended, upstream **bug fixes**, and conspicuous **breaking changes to existing features**. Separate other behavior/default changes and qualifications.
- **By feature name:** extract an alphabetical index with a one-sentence definition for each capability. Under each feature assemble **details**, **bug fixes**, and **breaking changes**, with every applicable stable tag and its sources. Include fix-only features. Keep backports, reversals, changed defaults, speculative fixes and pending component changes identifiable.
- Return the two linked HTML/Markdown reports and spreadsheet exports (by release, by feature, names, and individual versioned events). Do not substitute counts, a few highlights or issue links for the reports. When asked about an existing TeBeCoTerm feature or PR, include a separately sourced local comparison; never equate an upstream fix with a verified local defect.

**Without the literal `--create-backlog` flag on this invocation, stop after the report.** Do not draft an issue hierarchy, acquire a lease, edit the checkout, or create issues, labels or PRs. `--list` already stopped at the inventory. Neither a follow-up nor an example in these instructions opts in.

### Only for `/release-plan microsoft/terminal … --create-backlog`

After the reports, follow [Create the TeBeCoTerm backlog](BACKLOG.md) to draft, publish and verify the issue hierarchy: one range Meta with a feature index, native sub-issues for actionable local outcomes, and links to per-version breaking-change Metas. Add an area Meta layer only for large work queues. For example, `/release-plan microsoft/terminal 1.0.0 1.25.x --create-backlog` requests this workflow; the same invocation without the flag returns only reports.
