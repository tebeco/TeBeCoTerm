# TeBeCoTerm

A native macOS terminal app modeled on [Windows Terminal v1.25.3131.0](https://github.com/microsoft/terminal/releases/tag/v1.25.3131.0), the latest non-preview release on December 7, 2026. This is an independent app-level clone, not a build of Microsoft's Windows executable.

## Build and run

On a Mac with full Xcode and Swift 6.2 or newer:

```sh
make app                       # builds dist/TeBeCoTerm.app
open dist/TeBeCoTerm.app
make test                      # settings, real PTY and workspace integration tests
```

The first build downloads the dependencies pinned in `Package.resolved`. The script prefers `/Applications/Xcode.app` over a globally selected beta; set `DEVELOPER_DIR` to override. Tested on Apple Silicon with Xcode 27.2 and macOS 27.2.1; deployment target macOS 14. The bundle is ad-hoc signed for local use, not notarized for distribution. You can move it to Applications. Use `CONFIGURATION=debug make app` for a faster development build.

`make app` and `make test-swift` use only the Swift toolchain. Repository tools
and `make test`/`make ci` also require a .NET 10 SDK matching [global.json](global.json).
Run a tool directly with `dotnet run --file scripts/tool.cs -- <arguments>`;
there is no separate C# project or package restore from a third-party feed.

## Check for newer Windows Terminal releases

From the repo root, run `make wt-stable-releases`, or invoke the repo skill as `$wt-stable-releases` in Codex or `/wt-stable-releases` in Claude Code. It reads the **Windows Terminal tag** in [Notices/Upstream.txt](Notices/Upstream.txt) and lists every strictly higher stable WT version, newest first, with publication dates and release links. Drafts, previews, and canary builds are excluded. It only reports; it never changes the reference version.

To look up a single stable release, use `$wt-stable-releases v1` or `dotnet run --file scripts/wt_stable_releases.cs -- '1.1.*'`. The stable lookup and release planner use the same series selectors:

| Latest in | Equivalent inputs |
| --- | --- |
| Major **1**, across all its minor versions | `1`, `1.*`, `1.x`, `v1`, `v1.*`, `v1.x` |
| Major **1**, minor **1** only | `1.1`, `1.1.*`, `1.1.x`, `v1.1`, `v1.1.*`, `v1.1.x` |

“Latest” means the highest numeric version in that series, not the most recent publication date. `1` does not match `10`; `1.1` does not match `1.10`. The stable lookup, release planner and picker all skip prereleases (including previews and canaries) and drafts. Quote selectors containing `*` in the shell.

The command needs the .NET SDK and internet access, not Xcode or a GitHub login. If GitHub rate-limits anonymous requests, retry later or supply `GH_TOKEN`.

### Extract changelogs from a GitHub repository

Start with **`/release plan microsoft/terminal`** to select a range from [Windows Terminal releases](https://github.com/microsoft/terminal/releases). The canonical skill is [`release-plan`](.agents/skills/release-plan/SKILL.md): `/release-plan` in Claude Code or `$release-plan` in Codex. Its first argument is the **source repository** (`ORG/NAME`). Replace `microsoft/terminal` to read another repository's releases.

| Command | Result |
| --- | --- |
| `/release plan microsoft/terminal --list` | List every published stable tag, date, channel and release link. |
| `/release plan microsoft/terminal 1.0.0 1.25.x --list` | List every stable build strictly above `1.0.0` through the highest stable `1.25` build. |
| `/release plan microsoft/terminal v1.24.12741.0 v1.25.2733.0` | Extract changelogs for that `(FROM, TO]` interval. No GitHub writes. |

The default [report](.agents/skills/release-plan/REPORTING.md) covers every selected stable build and indexes the same findings by feature, with **details, upstream bug fixes and breaking changes** linked to their sources. HTML, Markdown and spreadsheet-friendly TSV exports keep defaults, known issues and unconfirmed fixes separate. Follow-ups reuse the same repository and range.

With no range, choose **FROM** (excluded), then **TO** (included). For the interactive picker run `make release-plan REPO=microsoft/terminal` in your terminal. Type to filter, **↑/↓** to move, **Enter** to select, or **Esc** to cancel. Without a TTY, browse matching tags with `dotnet run --file scripts/release_picker.cs -- microsoft/terminal --list '.20'`, or print a complete inventory with `dotnet run --file scripts/release_notes.cs -- microsoft/terminal --list`.

Numeric catalogs use version order and the series selectors above. An exact upstream tag wins; `1.1.x` always selects the latest stable build in that series. A `MAJOR.MINOR.0` lower bound need not be published. Catalogs with named or mixed tags use exact stable tags in publication order instead. The WT baseline and WT product-tag filter apply only to `microsoft/terminal`.

**To create WT backlog issues in TeBeCoTerm**, explicitly run `/release plan microsoft/terminal 1.0.0 1.25.x --create-backlog`. The source argument is not an issue destination. Other repositories are read-only. This mode builds the same reports, then creates or reuses a WT range Meta indexing three separate outcomes:

| Release note | What goes into the backlog |
| --- | --- |
| **Addition** | One `wt-release-feature` sub-issue per applicable missing feature. Find these first with `gh issue list --label wt-release-feature`. |
| **Upstream fix** | A plausible local failure can get a `wt-maybe-bug` verification sub-issue. `process-issues` checks the current default branch: only a confirmed local defect gets `bug`; verified unaffected/already fixed needs no patch, and inconclusive stays neutral. |
| **Breaking change** | A linked **breaking-changes Meta per WT version** with breaking entries. Record local impact or why it is Windows-only; defer implementation unless a maintainer prioritizes a specific change. |

## Working on GitHub issues in parallel

Pick any child of [interaction tracker #12](https://github.com/tebeco/TeBeCoTerm/issues/12) to work just that issue. Or pass a tracker number: `/process-issues 35` processes eligible leaves one at a time, working through each subtree in order before moving to its next sibling. Each fix gets its own PR; the worker waits for it to merge before starting the next fix and reports any children still blocked.

| Repo skill | Example in Codex | What it does |
| --- | --- | --- |
| [create-issue](.agents/skills/create-issue/SKILL.md) | `$create-issue Clicking a tab’s × leaves it open` | Turns a report or feature request into one `now:` / `after:` issue, reusing an existing ticket when appropriate. Ask for a draft to preview without filing. |
| [process-session](.agents/skills/process-session/SKILL.md) | `$process-session` | Turns this session’s changes or analysis-only findings into one issue, then runs `process-issues` on the number `create-issue` returns. |
| [show-backlog](.agents/skills/show-backlog/SKILL.md) | `$show-backlog` | Lists open issues and waits for you to choose one by number before handing it to `process-issues`. |
| [process-issues](.agents/skills/process-issues/SKILL.md) | `$process-issues 3` (omit the number to pick one) | Claims and tests one leaf per worktree. An explicit tracker number runs the same workflow for each child in turn. |
| [analyze-issues](.agents/skills/analyze-issues/SKILL.md) | `$analyze-issues tab strip` | Reproduces symptoms on the default branch and files new issues or reopens verified regressions without duplicating tickets. |

In Claude Code use `/create-issue`, `/process-session`, `/show-backlog`, `/process-issues`, or `/analyze-issues`. For GitHub writes, agents need authenticated `gh` and Git push access to the same `origin`. The skills use short-lived Git refs under `agents/leases/` so two agents sharing an account cannot claim the same issue. Different issues and read-only analysis can run concurrently.

### GitHub status in FreeHand’s right pane

Run [**`/github-status`**](.agents/skills/github-status/SKILL.md) with **no arguments**, even on `main`. Click **Open GitHub issue board** to open the canvas in FreeHand web/desktop’s right pane. It lists open issues and recently closed ones with their linked PRs. **Click an issue in the pane** to see each PR’s GitHub Actions workflows, run results, and jobs with queue/build times. No PR or no runs yet is shown explicitly.

Use **`/github-status --watch`** for a live board (about once a minute, up to 30 snapshots). For a focused card with review and packaging details, use **`/github-status 3`**. Both are read-only and require the .NET SDK and authenticated `gh`. The terminal-only UI has no side pane; generate the same board directly with `dotnet run --file scripts/github_status.cs -- --output /path/to/board.html`.

## Using the app

The **+** button opens the default profile; **⌄** chooses a profile. Each tab keeps its live sessions when you switch away. Split a pane to run another instance of its profile, drag the divider to resize, and click a pane to focus it. The accent outline identifies the active pane. The tab title follows the focused shell's OSC title. A successful shell exit closes just that pane; a failed process leaves its output and status visible. Closing a tab with its × ends all its panes.

| Action | Shortcut |
| --- | --- |
| New window / tab | ⌘N / ⌘T |
| Split right / down | ⌘D / ⇧⌘D |
| Focus next pane | ⌥⌘→ |
| Previous / next tab | ⇧⌘[ / ⇧⌘] |
| Close pane / window | ⌘W / ⇧⌘W |
| Command palette | ⇧⌘P |
| Find in active terminal | ⌘F |
| Copy / paste | ⌘C / ⌘V |
| Settings | ⌘, |

**Settings** controls the default profile, scheme, font size and renderer. Save applies appearance changes to running panes without restarting their processes. The default profile uses the account login shell; zsh and bash are also offered when installed. All 16 stable-release schemes are included, with Campbell selected by default. Terminal history is 9,001 lines per pane. The font is Cascadia Mono if installed, otherwise the system monospace font.

For custom profiles choose **Settings → Edit JSON…**, edit `~/Library/Application Support/TeBeCoTerm/settings.json`, then select **Reload JSON**. Invalid JSON or invalid profiles leave the last loaded configuration in memory. Example complete configuration:

```json
{
  "profiles": [
    { "name": "Zsh", "executable": "/bin/zsh", "arguments": ["-l"], "startingDirectory": "~" },
    { "name": "Bash", "executable": "/bin/bash", "arguments": ["-l"], "startingDirectory": "/tmp", "colorScheme": "Solarized Dark" }
  ],
  "defaultProfile": "Zsh",
  "colorScheme": "Campbell",
  "fontSize": 12,
  "preferMetal": true
}
```

Executables are absolute paths and arguments are passed as an array, not evaluated as shell text. A profile's optional `colorScheme` overrides the global scheme. The JSON is **not** a drop-in Windows Terminal settings file.

## Implementation and scope

AppKit owns windows, tabs, split views, settings and the command palette. [SwiftTerm](https://github.com/migueldeicaza/SwiftTerm) supplies VT emulation, macOS PTYs, text input/selection, search, scrollback and rendering. The app prefers Metal and falls back to Core Graphics if Metal cannot initialize; uncheck **Prefer Metal** to use Core Graphics explicitly. No Windows binaries or web view are involved.

This version implements the interactive local-terminal workflow, not every Windows Terminal feature. It does not implement Windows-specific hosts such as ConPTY/WSL, the `wt.exe` CLI, Quake mode, session restoration or the full upstream settings/actions schema. Native menus use the Command key so Control shortcuts still reach shell programs.

See [Notices/Upstream.txt](Notices/Upstream.txt) for the exact reference commit and palette provenance, [Notices](Notices/) for upstream licenses, and [LICENSE](LICENSE) for this app.

## CI and releases

Pushes to branches in this repository report the required **macOS build and test** result for the pushed commit. For a topic branch, the Linux job compares the whole branch against its merge base with `main`, not just the most recent push. A push to `main` compares its before/after trees. The Linux job runs `make test-tools` for the C# repository tools. [The routing script](scripts/ci-scope.sh) selects the native checks, which use Xcode 26.2 on `macos-26` with the dependencies pinned in `Package.resolved`:

| Changed paths | Native validation |
| --- | --- |
| App sources/resources, SwiftPM manifests or lockfile, bundle metadata, license/notices, build or CI inputs, or any unrecognized path | `make ci-app`: Swift tests, release build, bundle and signature verification |
| `Tests/` only (possibly alongside docs/tools) | `make test-swift`: Swift tests on macOS, no release bundle |
| Known docs and tooling only (e.g. top-level Markdown, `docs/`, skills, or the listed repo scripts) | No macOS runner or app build |

Paths outside the docs, tooling and test exemptions get the full app check, even in a mixed change. A failed routing or tooling check blocks merging. `make ci` runs both the tooling and full app checks locally and for releases. Neither opening nor merging a PR publishes a release; publishing is a separate, explicit version-tag operation.

`main` uses semi-linear merges: the **Protect main** ruleset requires the PR branch to be up to date, so rebase a stale branch onto the latest `main` and let CI pass. **Allow merge commits** is the only enabled merge method: GitHub keeps the PR's commits and creates a merge commit. **Automatically delete head branches** removes eligible branches in this repository after merge, not local branches or branches in contributors' forks.

**GitHub native auto-merge is disabled.** [Internal auto-merge](docs/internal-auto-merge.md) is a trusted local opt-in for one exact, ready, same-repository PR revision. Fork PRs stay open until a maintainer explicitly merges the reviewed revision. Passing CI does not opt a PR in.

### Fork CI and intake

To build a fork branch, enable Actions in the fork and push the branch there. The run belongs to the fork and its **Fork branch build (informational)** result is not trusted merge evidence. Opening or updating a PR does not trigger the checked-in CI. There is no trusted fork verifier: hold fork PRs for maintainer intake unless there is trusted evidence for the exact revision against current `main`. Do not grant a check exemption or import the fork branch just to get a green badge.

Do **not** approve upstream fork runs. On a public repository GitHub requires run approval for external contributors but does not let us disable only fork PR workflows. A PR can propose a new trigger; leave unsolicited or legacy runs unapproved. [Review proposed Actions handlers as Git data](docs/workflow-policy.md), not by running the PR. This is a backstop, not isolation against an incorrect approval.

Dependabot checks Swift packages and GitHub Actions weekly; when updating SwiftTerm, also update its version, commit, and license in `Notices/` as applicable.

### Publishing a release

To publish a release:

1. Configure these **environment secrets** under **Settings → Environments → release**, not as repository secrets. The environment accepts `v*` tags only.

   | Secret | Value |
   | --- | --- |
   | `DEVELOPER_ID_P12_BASE64` | Base64-encoded password-protected `.p12` containing one **Developer ID Application** certificate and its private key |
   | `DEVELOPER_ID_P12_PASSWORD` | Export password for that `.p12` |
   | `ASC_KEY_P8_BASE64` | Base64-encoded `.p8` for an App Store Connect team API key authorized for notarization |
   | `ASC_KEY_ID` / `ASC_ISSUER_ID` | Key ID and team issuer ID for that API key |

2. Set `CFBundleShortVersionString` (`X.Y.Z`) and `CFBundleVersion` in `App/Info.plist`, and merge the change to `main` through CI.
3. Tag that commit `vX.Y.Z` and push the tag. The release workflow checks the version and ancestry, reruns `make ci`, signs with hardened runtime, notarizes, and staples the app. **Only then** does it publish the arm64 ZIP, its `.sha256` file, and generated notes to GitHub Releases. Missing credentials or failed signing/notarization stop publication; CI builds remain ad-hoc signed.

To verify a download, put both release assets in the same directory and run `shasum -a 256 -c TeBeCoTerm-vX.Y.Z-macOS-arm64.zip.sha256` with the actual version.
