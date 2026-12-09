import io
import json
import subprocess
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest.mock import call, patch

from scripts import fork_intake


URL = "https://github.com/tebeco/TeBeCoTerm/pull/38"
HEAD = "a" * 40
MAIN = "b" * 40


def pull(**overrides):
    return {
        "number": 38,
        "state": "open",
        "base": {"ref": "main", "repo": {"id": 1486960816}},
        "head": {"sha": HEAD, "repo": {"id": 123}},
        **overrides,
    }


def main_ref(sha=MAIN):
    return {"ref": "refs/heads/main", "object": {"type": "commit", "sha": sha}}


class ForkIntakeTests(unittest.TestCase):
    def setUp(self):
        patcher = patch("scripts.fork_intake.subprocess.check_output")
        self.command = patcher.start()
        self.addCleanup(patcher.stop)

    def run_intake(self, *responses, url=URL):
        self.command.reset_mock()
        self.command.side_effect = [
            item if isinstance(item, Exception) else json.dumps(item) for item in responses
        ]
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            status = fork_intake.main([url])
        return status, stdout.getvalue(), stderr.getvalue()

    def test_green_fork_only_produces_advisory_hold_and_reads_fixed_endpoints(self):
        status, stdout, stderr = self.run_intake(
            pull(mergeable=True, mergeable_state="clean", verified=True), main_ref()
        )
        self.assertEqual(status, 1)
        self.assertEqual(stderr, "")
        self.assertIn("HOLD", stdout)
        self.assertIn("All fork results are advisory", stdout)
        self.assertIn(f"Observed fork head SHA: {HEAD}", stdout)
        self.assertIn(f"Observed current main SHA: {MAIN}", stdout)
        self.assertEqual(self.command.call_args_list, [
            call(["gh", "api", "--hostname", "github.com", "--method", "GET", endpoint],
                 timeout=30, stderr=subprocess.DEVNULL)
            for endpoint in (
                "repos/tebeco/TeBeCoTerm/pulls/38",
                "repos/tebeco/TeBeCoTerm/git/ref/heads/main",
            )
        ])

    def test_green_wrong_source_is_rejected_even_with_trusted_name(self):
        pr = pull(
            head={"sha": HEAD, "repo": {"id": 1486960816, "full_name": "tebeco/TeBeCoTerm"}},
            mergeable=True,
            mergeable_state="clean",
        )
        self.assert_hold_error(pr, reason="Same-repository", reads=1)

    def test_changed_head_and_main_are_reported_on_next_run(self):
        self.assertEqual(self.run_intake(pull(), main_ref())[0], 1)
        head, main = "c" * 40, "d" * 40
        status, stdout, _ = self.run_intake(
            pull(head={"sha": head, "repo": {"id": 123}}), main_ref(main)
        )
        self.assertEqual(status, 1)
        self.assertIn(head, stdout)
        self.assertIn(main, stdout)
        self.assertNotIn(HEAD, stdout)
        self.assertNotIn(MAIN, stdout)

    def test_changed_base_repository_or_branch_is_rejected(self):
        for base in (
            {"ref": "release", "repo": {"id": 1486960816}},
            {"ref": "main", "repo": {"id": 999, "full_name": "tebeco/TeBeCoTerm"}},
        ):
            with self.subTest(base=base):
                self.assert_hold_error(pull(base=base), reason="target", reads=1)

    def test_missing_source_or_api_state_fails_closed(self):
        for pr in (
            {}, pull(head={"sha": HEAD, "repo": None}),
            pull(head={"sha": HEAD, "repo": {"id": "123"}}),
            pull(head={"repo": {"id": 123}}),
            subprocess.CalledProcessError(1, ["gh", "api"]),
        ):
            with self.subTest(pr=pr):
                self.assert_hold_error(pr, reads=1)
        self.assert_hold_error(pull(), {}, reads=2)
        self.assert_hold_error(pull(), main_ref("short"), reads=2)

    def test_noncanonical_urls_never_call_gh(self):
        for url in (URL + "?tab=checks", URL + "/merge", URL + ";echo", URL.replace("github.com", "example.com")):
            with self.subTest(url=url):
                self.assert_hold_error(url=url, reads=0)

    def assert_hold_error(self, *responses, reason="HOLD", reads, url=URL):
        status, stdout, stderr = self.run_intake(*responses, url=url)
        self.assertEqual(status, 2)
        self.assertEqual(stdout, "")
        self.assertTrue(stderr.startswith("HOLD"))
        self.assertIn(reason, stderr)
        self.assertEqual(self.command.call_count, reads)
        for invocation in self.command.call_args_list:
            self.assertEqual(invocation.args[0][:6],
                             ["gh", "api", "--hostname", "github.com", "--method", "GET"])
