---
name: wt-stable-releases
description: List stable Windows Terminal (WT) releases newer than the upstream version TeBeCoTerm is modeled on. Use for the WT baseline, missed stable versions, or the latest stable build in a series such as 1.25.*.
---

From the TeBeCoTerm repository root:

- **No version supplied:** run `make wt-stable-releases`. Report the Windows Terminal baseline from `Notices/Upstream.txt` and every strictly newer stable version with its publication date and link, newest version first. Do not use the SwiftTerm dependency or TeBeCoTerm app version. If there are no newer releases, say so.
- **Version supplied** (e.g. `$wt-stable-releases 1.25`): run `python3 -B -m scripts.wt_stable_releases "$VERSION"` with the supplied selector. `1.25` and `1.25.*` both select the highest numeric **stable** build and revision in the `1.25` series. A leading `v` is optional; a full tag requests that exact release. Report the single resolved tag, publication date and link. Quote wildcards in the shell, e.g. `'1.25.*'`.

Both modes query published `microsoft/terminal` releases, never drafts, previews or canaries. Report lookup or fetch errors rather than treating them as an empty list. A lookup does not replace the baseline; do not modify the pin or the app.
