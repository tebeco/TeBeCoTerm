# Checking fork PR workflows before run approval

Use a clean checkout of trusted, up-to-date `main` and its checker. Fetch the
**base repository's merge candidate** as data; do not check it out, install
anything from it, or use a checker supplied by the PR. For example, for PR 123:

```sh
git fetch --no-tags origin refs/pull/123/merge &&
  python3 -I scripts/check_workflow_policy.py "$(git rev-parse 'FETCH_HEAD^{commit}')"
```

Match the SHA to the proposed run, and repeat if either head or base changes.
If the merge ref is missing, the check fails, or the run revision cannot be
matched, **hold the run**. A pass checks the Actions handlers only: it is not
permission to run, merge, or release, proof of passing tests, or fork compute
isolation. A candidate's own CI result is not trusted evidence for this check.

The allowlist covers **every entry** in `.github/workflows`, by name, regular
file mode and SHA-256 of the raw Git blob. There are only two reviewed handlers:

- `ci.yml`: `pull_request` and pushes to `main`, read-only token, no secrets,
  OIDC, environment, self-hosted runner or private network. PR code can run in
  this unprivileged job. The runner expression selects only GitHub-hosted
  images; event values used by the diff step are data, not inline shell code.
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
not replace the independent pre-approval check. Review of code eventually
merged to `main` and authorization of release tags are separate controls.
