# Fork PR intake

All fork PRs remain on maintainer intake while there is no independently
trusted fork verifier. Check results, skipped checks, app badges, repository
names, and verification claims grant no permission. Apply no check exemptions
and do not import untrusted fork code during intake.

Run the helper from a trusted checkout of upstream `main` using an existing
authenticated GitHub CLI session.

```bash
dotnet run --file scripts/fork_intake.cs -- https://github.com/tebeco/TeBeCoTerm/pull/NUMBER
```

Replace `NUMBER` with the upstream PR number. The helper reads the PR and the
upstream `refs/heads/main` through GitHub REST API GET requests. It checks the
PR number, the base repository ID (`1486960816`), and the `main` target.
A valid report shows `HOLD` and the full observed fork head and current main
SHAs and exits with status 1 (held, with a snapshot). Missing or invalid
metadata, API failures, and same-repository PRs exit with status 2. There
is no success exit that a caller could interpret as merge authorization.

The two API reads are separate observations. Either SHA can change during
or after the report. Rerun the helper for a fresh observation. The helper
records metadata only and has no effect on GitHub settings, checks, or PR
state.
