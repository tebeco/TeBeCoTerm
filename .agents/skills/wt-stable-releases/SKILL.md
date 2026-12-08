---
name: wt-stable-releases
description: List stable Windows Terminal (WT) releases newer than the upstream version TeBeCoTerm is modeled on. Use when asked for the WT baseline, missed stable versions, or available upstream releases.
---

From the TeBeCoTerm repository root, run `make wt-stable-releases`. This read-only command reads the Windows Terminal tag in `Notices/Upstream.txt` and queries the public `microsoft/terminal` GitHub releases API. Do not use the SwiftTerm dependency version or the TeBeCoTerm app version as the baseline.

Report the baseline and every newer stable version with its publication date and release link, newest version first. If the command reports no newer stable releases, say so. If it fails, report the error rather than interpreting it as an empty list. Do not update the baseline or modify the app.
