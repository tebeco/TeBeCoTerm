# GitHub Actions budget

| Workflow job | Hosted runner | Timeout |
| --- | --- | --- |
| CI classifier and repository tools | `ubuntu-latest` | 10 minutes |
| CI required verification | `macos-26` for native checks, `ubuntu-latest` otherwise | 30 minutes |
| Release build | `macos-26` | 30 minutes |
| Release signing and notarization | `macos-26` | 45 minutes |
| Release publication | `ubuntu-latest` | 10 minutes |

These are per-job limits.
CI cancels superseded runs for the same ref. Different branch refs can run
concurrently, so this setting provides no repository-wide cap.

The repository currently retains Actions logs and artifacts for 90 days,
the verified repository cap. GitHub also applies this setting to runs, checks,
and commit statuses. Keep the existing cap for now so a retention change
does not discard required-check evidence earlier than expected. Any shorter
per-artifact limit in the release workflow still applies.

Both reviewed workflows use `cache-mode: none`. GitHub's default cache
storage limit is 10 GB per repository, and entries unused for more than seven
days are eligible for eviction. See [Actions cache policy](actions-cache.md).

## On-demand operator audit

From a trusted checkout, run `dotnet run --file scripts/audit_actions_budget.cs` with
`gh` authenticated to github.com using an existing session or a low-scoped
token with Actions read access. The helper uses only REST GET requests for
workflow runs and jobs in `tebeco/TeBeCoTerm`.

The audit looks at upstream runs created in the past 24 hours and includes jobs
from all attempts for those runs. A retry of an older run falls outside this
window. It counts jobs with a runner assignment or evidence of execution.
Approval requests and ordinary jobs running in forks are informational.
An assigned or started upstream job is flagged when its head repository ID
differs from upstream or is unavailable, or when the run falls outside the
expected push workflows. For release pushes, the reported ref name must start
with `v`. The REST head ref name alone cannot establish its namespace. During
the cutover from PR events to branch pushes, older internal PR runs can appear
as unexpected triggers; check the trigger and repository separately.

Review at **30 jobs or 300 elapsed job minutes** in the window, or for any
unexpected execution. These deliberately low review thresholds surface sustained
activity and expensive bursts. Elapsed job minutes sum observed start-to-finish
times across runners, count running jobs through the snapshot time, and assign
zero minutes when execution time is unavailable. Use these totals as an activity
signal. Billing uses separate runner rates and accounting rules.

Exit status 0 indicates a complete audit with no findings, 1 calls for review,
and 2 calls for manual inspection because the audit is incomplete. Each listing
is capped below 500 entries, with up to 60 GET requests overall and a 10-second
timeout per request. Inconsistent or truncated listings suppress the totals.
GitHub can change the live listings during the audit. Review identified runs in
upstream Actions, confirm their origin and trigger, and cancel any confirmed
unwanted runs that are still active.
