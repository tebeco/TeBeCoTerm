# Reporting a stable GitHub release range

Use this after collecting **all** stable notes for `(FROM, TO]` with `scripts.release_notes`. A bare `/release plan ORG/NAME FROM TO` finishes with this report. Nothing in this workflow requires a GitHub write, a triage lease, or a change to the checkout.

## Review the notes, not just their headings

1. Work through every returned tag, including servicing-only releases. Read the full body, nested bullets, caveats, errata and linked source notes. If a stable release rolls up or explicitly delegates to earlier preview notes, check what **actually shipped** in that stable build. Cite both the stable release and the supporting note; never add a preview row, import the entire preview history, count a preview-only/reverted change, or attribute a planned dependency/platform rollout to the current build. Similarly, launch notes are not a list of everything inherited before `FROM`.
2. Give each distinct user-visible capability a **canonical feature name and a one-sentence definition**. Normalize aliases (e.g. clipboard writes via OSC 52 are one feature); don't collapse unrelated actions into “terminal improvements”. Include existing features that have only fixes or compatibility changes. Describe the affected action/setting, platform or distribution, and observable result. Preserve the upstream release link, any delegated notes, and relevant full PR/issue URLs for **each** occurrence. A bare `#123` is not a source.
3. Classify by what the note says, not its heading. Use all applicable rows when there are independent outcomes, but don't duplicate a single change across categories:

   | Ledger kind | What to record |
   | --- | --- |
   | `detail` | **Feature added or extended:** what the user can do now. Don't invent an introduction date for a feature known only from a fix. |
   | `fix` | **Upstream bug fix:** trigger/failure → corrected result. Group related corrections only when the summary preserves the actual outcomes and citations. An upstream fix is not a confirmed downstream bug. |
   | `breaking` | **Breaking change:** name the existing feature and describe the old → new contract, who is affected, and workaround/migration if documented. Look for settings, input, APIs or workflows that used to work and were removed, rejected or materially restricted, even under “Fixes”. |
   | `behavior` | Other behavior or changed defaults that do **not** remove a supported contract. A changed default isn't automatically breaking. |
   | `qualification` | Known issue, regression, explicitly tentative/unverified fix, or dependency/platform qualification. State the uncertainty; don't count a promise as a shipped addition or a “might fix” as a fix. |

4. Record one occurrence per **stable tag, feature, kind and outcome**. Use the same feature name and summary for an equivalent backport; keep the individual tag's supporting links. Do not list every later release that merely inherits it. Keep actually shipped reversals and different mechanisms/outcomes distinct. For each category with no entries say *none reported in these notes*, not “no bugs” or “compatible”. An unread, missing or unresolvable delegated note is a coverage gap, not an empty row: identify it and do not claim a complete report.

## Keep one ledger; generate both views

Choose a repository- and range-specific **artifact directory outside the checkout** (the current session directory when available). Keep the reviewed `review.json` there for updates; don't commit release data, absolute machine paths, or generated reports. Set `repository` to the selected `ORG/NAME` (also add this field when reusing an older WT ledger). Use the **resolved bounds** printed by the notes helper. `features` maps names to definitions. `releases` must explicitly contain every stable tag from the notes JSON, in any order: `[]` means **reviewed**, with no reportable entry, not work still to do. Each entry takes `feature`, `kind`, `text`, and optional lists of full URLs: `supporting` (delegated release notes) and `changes` (upstream PRs/issues or other primary sources). Example for a one-release interval:

```json
{
  "repository": "microsoft/terminal",
  "from": "v1.25.2733.0",
  "to": "v1.25.3131.0",
  "features": {"Application-set titles": "Applications can set the terminal title using an escape sequence."},
  "releases": {
    "v1.25.3131.0": [
      {"feature": "Application-set titles", "kind": "breaking", "text": "An OSC title over 1,000 characters is rejected; the previous title is kept."}
    ]
  }
}
```

This illustrates the schema, not the complete notes for that build. After reviewing **all** entries, render offline from the repo root, using the `$notes` JSON collected in the selection step and your artifact directory `$out`:

```bash
python3 -B .agents/skills/release-plan/render_report.py "$notes" "$out/review.json" "$out"
```

- **`releases.html` / `.md` / `.tsv`:** every stable tag in catalog order with date, channel, release URL, named additions, bug fixes, breaking changes, other behavior/defaults and qualifications. Maintenance-only builds remain visible.
- **`features.html` / `.md` / `.tsv`:** alphabetical named features, what each does and its details, fixes and breaks, then defaults and qualifications. Group an outcome across backports here, with every stable tag linked to its own sources.
- **`feature-names.tsv`** is the alphabetical name/definition index with grouped counts. **`events.tsv`** is the auditable long form (one versioned occurrence per row). Both views come from these same findings; a grouped count is neither a count of upstream PRs nor of confirmed local bugs.

Compare the release rows with the exact inventory and the feature names with the event rows. Check at least one backport and a breaking change when present. Return links to the two browsable reports, Markdown and spreadsheet exports (or the full tables inline if artifacts aren't available). Name the resolved interval, release/feature counts and any gaps. For a follow-up, update the ledger, not the generated pages. Never send a count or sample in place of the requested full report.

## What changes an existing TeBeCoTerm feature?

For an existing-feature, parity or “what is left after PR #N?” question, add a separate `local-comparison.md` **in the same artifact directory before rendering**. Both reports link it if present. Check the actual target repo, PR state, base/head/merged diff, and the current default SHA. Compare the upstream old → new outcome with the supported macOS path, `README`, `Sources` and `Tests` at that SHA. Cite the feature, stable tag and upstream URL plus the local PR/commit and line/test permalinks. Distinguish **covered, partial/still missing, differs by design/Windows-only, needs verification**, and state what was source-reviewed versus tested. An unrelated PR doesn't settle a feature. Don't infer a local bug from upstream wording or turn the comparison into issues without `--create-blacklog`.
