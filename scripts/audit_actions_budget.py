"""Audit recent TeBeCoTerm Actions jobs using read-only GitHub REST metadata."""

import json
import subprocess
import sys
from datetime import datetime, timedelta, timezone
from urllib.parse import urlencode


REPO = "repos/tebeco/TeBeCoTerm"
REPO_ID = 1486960816
PAGE_SIZE = 100
MAX_PAGES = 5
MAX_REQUESTS = 60
JOB_THRESHOLD = 30
MINUTE_THRESHOLD = 300


def read_api(endpoint):
    return json.loads(subprocess.check_output(
        ["gh", "api", "--hostname", "github.com", "--method", "GET", endpoint],
        timeout=10,
        stderr=subprocess.DEVNULL,
    ))


def timestamp(value):
    return datetime.strptime(value, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)


def positive_id(value):
    if type(value) is not int or value < 1:
        raise ValueError("invalid GitHub ID")
    return value


def collect(read, endpoint, key, **params):
    rows = {}
    expected = None
    for page in range(1, MAX_PAGES + 1):
        query = urlencode(dict(params, per_page=PAGE_SIZE, page=page))
        data = read(f"{endpoint}?{query}")
        total = data["total_count"]
        if type(total) is not int or not 0 <= total < PAGE_SIZE * MAX_PAGES:
            raise ValueError(f"{key} listing exceeds the audit limit or has an invalid count")
        if expected is not None and total != expected:
            raise ValueError(f"{key} count changed during pagination")
        expected = total
        batch = data[key]
        if not isinstance(batch, list) or len(batch) != min(PAGE_SIZE, total - len(rows)):
            raise ValueError(f"incomplete {key} page")
        for row in batch:
            item_id = positive_id(row["id"])
            if item_id in rows:
                raise ValueError(f"duplicate entry in {key} listing")
            rows[item_id] = row
        if len(rows) == total:
            return rows.values()
    raise ValueError(f"truncated {key} listing")


def expected_origin(run):
    head = run["head_repository"]
    ref = run["head_branch"]
    path = run["path"]
    return (
        head is not None and positive_id(head["id"]) == REPO_ID
        and run["event"] == "push" and isinstance(ref, str) and bool(ref)
        and (path == ".github/workflows/ci.yml"
             or (path == ".github/workflows/release.yml" and ref.startswith("v")))
    )


def job_usage(job, now):
    status = job["status"]
    conclusion = job["conclusion"]
    assigned = job["runner_id"]
    if assigned is not None and (type(assigned) is not int or assigned < 0):
        raise ValueError("invalid runner assignment")
    if status not in {
        "queued", "requested", "waiting", "pending", "in_progress", "completed",
    }:
        raise ValueError("unknown job status")
    start = job["started_at"]
    # Queued and skipped jobs can carry timestamps without executing.
    started = start is not None and (
        status == "in_progress"
        or (status == "completed" and conclusion in {
            "success", "failure", "timed_out", "neutral",
        })
    )
    if not assigned and not started:
        return None
    if start is None or status not in {"in_progress", "completed"}:
        return 0
    start = timestamp(start)
    end = timestamp(job["completed_at"]) if job["completed_at"] else now
    if end < start:
        raise ValueError("job completion precedes start")
    return max(0, (min(end, now) - start).total_seconds())


def audit(read_api_json, now):
    requests = 0

    def read(endpoint):
        nonlocal requests
        requests += 1
        if requests > MAX_REQUESTS:
            raise ValueError("audit request budget exceeded")
        return read_api_json(endpoint)

    window_start = now - timedelta(hours=24)
    created = "..".join(t.strftime("%Y-%m-%dT%H:%M:%SZ") for t in (window_start, now))
    count, seconds = 0, 0
    unexpected = []
    for run in collect(read, f"{REPO}/actions/runs", "workflow_runs", created=created):
        if positive_id(run["repository"]["id"]) != REPO_ID:
            raise ValueError("run belongs to a different repository")
        if not window_start <= timestamp(run["created_at"]) <= now:
            raise ValueError("run outside the requested window")
        run_id = run["id"]
        expected = expected_origin(run)
        endpoint = f"{REPO}/actions/runs/{run_id}/jobs"
        for job in collect(read, endpoint, "jobs", filter="all"):
            if positive_id(job["run_id"]) != run_id:
                raise ValueError("job belongs to a different run")
            usage = job_usage(job, now)
            if usage is None:
                continue
            count += 1
            seconds += usage
            if not expected:
                unexpected.append((run_id, job["id"]))
    return count, seconds, unexpected


def main():
    if len(sys.argv) != 1:
        print("Usage: python3 scripts/audit_actions_budget.py", file=sys.stderr)
        return 2
    try:
        count, seconds, unexpected = audit(
            read_api, datetime.now(timezone.utc).replace(microsecond=0)
        )
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as error:
        print(f"INCOMPLETE: {error}. Review upstream Actions manually.", file=sys.stderr)
        return 2
    print(f"Upstream runs created in the past 24h: {count} assigned/started jobs, "
          f"{seconds / 60:.1f} elapsed job minutes (not billing).")
    for run_id, job_id in unexpected:
        print(f"Unexpected origin or trigger: https://github.com/tebeco/TeBeCoTerm/"
              f"actions/runs/{run_id}/job/{job_id}")
    if unexpected or count >= JOB_THRESHOLD or seconds >= MINUTE_THRESHOLD * 60:
        print("REVIEW: Inspect upstream run provenance and recent activity. "
              "Cancel confirmed unwanted active runs and investigate the trigger.")
        return 1
    print("OK: No audit threshold reached or unexpected execution found.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
