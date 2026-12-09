import io
import json
from contextlib import redirect_stdout
import unittest
from unittest.mock import patch
from datetime import datetime, timezone
from urllib.parse import parse_qs, urlsplit

from scripts import audit_actions_budget as budget


NOW = datetime(2026, 12, 9, 12, tzinfo=timezone.utc)
REPO = "repos/tebeco/TeBeCoTerm"
UPSTREAM = {"id": 1486960816}
FORK = {"id": 123}


def run(run_id=10, **fields):
    return {
        "id": run_id, "repository": UPSTREAM, "head_repository": UPSTREAM,
        "head_branch": "main", "event": "push", "path": ".github/workflows/ci.yml",
        "created_at": "2026-12-09T10:00:00Z", **fields,
    }


def job(job_id=20, run_id=10, **fields):
    return {
        "id": job_id, "run_id": run_id, "runner_id": 5, "status": "completed",
        "conclusion": "success", "started_at": "2026-12-09T10:00:00Z",
        "completed_at": "2026-12-09T10:02:30Z", **fields,
    }


def listing(key, rows, total=None):
    return json.dumps({key: rows, "total_count": len(rows) if total is None else total})


class BudgetAuditTests(unittest.TestCase):
    def audit(self, runs, jobs):
        def read(endpoint):
            path, query = urlsplit(endpoint).path, parse_qs(urlsplit(endpoint).query)
            if path == f"{REPO}/actions/runs":
                self.assertEqual(query, {
                    "created": ["2026-12-08T12:00:00Z..2026-12-09T12:00:00Z"],
                    "page": ["1"], "per_page": ["100"],
                })
                return json.loads(listing("workflow_runs", runs))
            self.assertEqual(query, {
                "filter": ["all"], "page": ["1"], "per_page": ["100"],
            })
            run_id = int(path.split("/")[-2])
            self.assertEqual(path, f"{REPO}/actions/runs/{run_id}/jobs")
            return json.loads(listing("jobs", jobs[run_id]))

        return budget.audit(read, NOW)

    def test_upstream_push_and_all_attempts(self):
        self.assertEqual(self.audit([run()], {10: [
            job(), job(21, status="in_progress", conclusion=None,
                       completed_at=None, started_at="2026-12-09T11:58:00Z"),
        ]}), (2, 270, []))

    def test_fork_execution_and_same_repo_pr_event(self):
        self.assertEqual(self.audit([
            run(head_repository=FORK), run(11, event="pull_request_target"),
        ], {10: [job()], 11: [job(21, 11)]}), (2, 300, [(10, 20), (11, 21)]))

    def test_approval_and_skipped_jobs_do_not_count(self):
        self.assertEqual(self.audit([run(head_repository=FORK)], {10: [
            job(status="waiting", runner_id=None, conclusion=None),
            job(21, runner_id=0, conclusion="skipped"),
        ]}), (0, 0, []))

    def test_unknown_origin_and_assigned_job(self):
        self.assertEqual(self.audit([run(head_repository=None)], {10: [
            job(status="queued", started_at=None, completed_at=None),
        ]}), (1, 0, [(10, 20)]))

    def test_other_repository_rejected(self):
        with self.assertRaisesRegex(ValueError, "different repository"):
            self.audit([run(repository=FORK)], {})

    def test_release_ref_must_match_expected_tag_pattern(self):
        release = ".github/workflows/release.yml"
        self.assertEqual(self.audit([
            run(path=release, head_branch="v1.0"), run(11, path=release),
        ], {10: [job()], 11: [job(21, 11)]}), (2, 300, [(11, 21)]))

    def test_pagination_and_duplicate_detection(self):
        rows = [job(i) for i in range(1, 101)]
        for last in (job(101), job(100)):
            with self.subTest(last=last["id"]):
                pages = iter([listing("jobs", rows, 101), listing("jobs", [last], 101)])

                def read(endpoint):
                    return json.loads(next(pages))

                if last["id"] == 101:
                    self.assertEqual(len(budget.collect(read, "jobs", "jobs")), 101)
                else:
                    with self.assertRaisesRegex(ValueError, "duplicate"):
                        budget.collect(read, "jobs", "jobs")

    def test_truncation_and_caps_fail_closed(self):
        for total, message in ((101, "incomplete"), (500, "audit limit")):
            with self.subTest(total=total), self.assertRaisesRegex(ValueError, message):
                budget.collect(lambda _: json.loads(listing("jobs", [], total)), "jobs", "jobs")

    def test_changed_page_count_fails_closed(self):
        pages = iter([
            listing("jobs", [job(i) for i in range(1, 101)], 101),
            listing("jobs", [job(101), job(102)], 102),
        ])
        with self.assertRaisesRegex(ValueError, "count changed"):
            budget.collect(lambda _: json.loads(next(pages)), "jobs", "jobs")

    def test_request_budget_fails_closed(self):
        runs_read = 0

        def read(endpoint):
            nonlocal runs_read
            runs_read += 1
            if "/jobs?" in endpoint:
                return json.loads(listing("jobs", []))
            return json.loads(listing("workflow_runs", [run(i) for i in range(1, 61)]))

        with self.assertRaisesRegex(ValueError, "request budget"):
            budget.audit(read, NOW)
        self.assertEqual(runs_read, 60)

    def test_operator_alert_thresholds_and_exact_unexpected_job(self):
        for counters, expected_code, details in (
            ((29, 299 * 60, []), 0, "OK:"),
            ((30, 0, []), 1, "REVIEW:"),
            ((1, 300 * 60, []), 1, "REVIEW:"),
            ((1, 0, [(10, 20)]), 1, "/actions/runs/10/job/20"),
        ):
            with self.subTest(counters=counters), patch.object(budget, 'audit', return_value=counters):
                output = io.StringIO()
                with patch.object(budget.sys, 'argv', ['audit_actions_budget.py']), redirect_stdout(output):
                    self.assertEqual(budget.main(), expected_code)
                self.assertIn(details, output.getvalue())
