# Reviewing proposed Actions handlers

See [Trusted Actions inputs](trusted-inputs.md) for action pins and independent
maintainer review before an upstream push or run.

Use a clean checkout of trusted, up-to-date `main` and its checker. Fetch the
**base repository's merge candidate** as data; do not check it out, install
anything from it, or use a checker supplied by the PR. For example, for PR 123:

```sh
(
  set -e
  repo=$(git rev-parse --show-toplevel)
  git fetch origin refs/heads/main:refs/remotes/origin/main
  trusted=$(git rev-parse refs/remotes/origin/main)
  git fetch --no-tags origin refs/pull/123/merge
  candidate=$(git rev-parse 'FETCH_HEAD^{commit}')
  tmp=$(mktemp -d)
  trap 'rm -rf "$tmp"' EXIT
  git show "$trusted:global.json" > "$tmp/global.json"
  git show "$trusted:scripts/check_workflow_policy.cs" > "$tmp/check_workflow_policy.cs"
  cd "$tmp"
  export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

  dotnet run --file check_workflow_policy.cs -- --repo "$repo" "$candidate"
)
```

The checker builds in the temporary directory using only trusted source and
SDK configuration, and examines the candidate commit as Git objects.

Match the candidate SHA to the current PR head and base, and repeat if either
changes. If the merge ref is missing or the check fails, hold for maintainer
intake. Do not approve fork-origin runs: normal CI uses branch pushes,
not PR events. GitHub's all-external-contributor approval gate on this public
repository is a backstop, not a way to isolate an approved run. A pass here
checks Actions handlers only; it is not permission to run, merge, or release,
proof of passing tests, or fork compute isolation.

The allowlist covers **every entry** in `.github/workflows`, by name, regular
file mode and SHA-256 of the raw Git blob. There are only two reviewed handlers:

- `ci.yml`: branch pushes only, read-only token, no secrets, OIDC, environment,
  self-hosted runner or private network. Trusted upstream branch checks use the
  required check name; a contributor's branch push is built inside their fork
  with an informational name. The runner expression selects only GitHub-hosted
  images; the push's previous commit is data, not inline shell code.
- `release.yml`: `v*` tag pushes only, checks version and `main` ancestry;
  it builds the tagged source and does not take inputs from PR events, public
  comments, labels, workflow completions, or fork artifacts.

New or edited handlers are **not** judged safe by matching an event name or
scanning for shell keywords. Even a comment-only workflow edit will be held.
For intentional changes, a maintainer must audit the complete event-to-job
path (including called actions/workflows, scripts, artifact producers, runner,
permissions, secrets, and expression interpolation) and update the reviewed
inventory from trusted intake. Never take replacement hashes from a fork as
approval. `make test-tools` detects drift in the checked-in inventory; it does
not replace the independent intake check. Review of code eventually
merged to `main` and authorization of release tags are separate controls.
