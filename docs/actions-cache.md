# GitHub Actions cache policy

CI and release set [`cache-mode: none`][cache-mode] at workflow scope. GitHub Actions
scopes the job's runtime token so it cannot read or write the Actions cache
service. A job-level `cache-mode` can override the workflow default, so keep
both reviewed workflows free of job-level overrides and cache actions.
GitHub exposes `ACTIONS_CACHE_MODE` only inside JavaScript and Docker actions.
Use the reviewed workflow policy to verify the setting, since shell `run`
steps cannot inspect it through that variable.

A successful fork check badge is informational and provides no basis for
trusting a fork's build outputs or caches. Rolling back workflow YAML does
not undo earlier cache writes or establish that a previous run was safe.
The public repository's external-contributor approval gate is a backstop.
Approval alone does not establish a cache boundary for an approved run.

Issue #17 may use locked sources only in a separately reviewed, trusted
context. Review the source lock and the execution context together before
authorizing that use.

[cache-mode]: https://docs.github.com/en/actions/reference/workflows-and-actions/workflow-syntax#cache-mode
