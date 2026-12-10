## Repository scripts

Write new repository tooling and tooling tests in C# as .NET file-based apps.
Run them with `dotnet run --file path/to/tool.cs -- <arguments>` using the SDK
selected by `global.json`. Do not add Python scripts or a Python runtime
dependency for repository tooling. This convention does not change the app's
stack or the shell commands used to assemble and sign the macOS bundle.

## Publishing an agent-created pull request

When you open a ready-for-review PR from a branch in this repository (not a
fork), capture the URL printed by `gh pr create` and the full commit ID you just
pushed. Opt in **only that PR and that revision** to the trusted local merge
waiter. Run it from freshly fetched `origin/main`, never from the PR's code:

```bash
(
  set -e
  git fetch origin refs/heads/main:refs/remotes/origin/main
  helper=$(mktemp -d)
  trap 'rm -rf "$helper"' EXIT
  trusted=$(git rev-parse refs/remotes/origin/main)
  git show "$trusted:global.json" > "$helper/global.json"
  git show "$trusted:scripts/merge_internal_pr.cs" > "$helper/merge_internal_pr.cs"
  cd "$helper"
  export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

  dotnet run --file merge_internal_pr.cs -- "$pr_url" "$pr_head"
)
```

GitHub native auto-merge is off. The local process waits for branch protection
and asks GitHub to create a merge commit; keep it running until it finishes. If
your branch falls behind `main`, rebase it onto the latest `origin/main`, push
with `--force-with-lease`, and opt in again with the **new** commit ID. Never
bypass protection or remove checks. If the waiter fails or times out, verify
live PR state, leave an unmerged PR open and report the reason.

Respect an explicit hold for review. Do not opt in to merging a draft, a fork
PR, or a PR you did not create. Agents and humans share credentials here: the
author login or a branch prefix is not proof of authorship. See
[internal auto-merge](docs/internal-auto-merge.md) for the trust boundary.
