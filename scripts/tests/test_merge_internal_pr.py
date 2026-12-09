import json
import unittest
from unittest.mock import call, patch

from scripts import merge_internal_pr as gate


PR = "repos/tebeco/TeBeCoTerm/pulls/36"
REPO_ID = 1486960816
HEAD = "a" * 40
MERGED_SHA = "b" * 40


def pull(**overrides):
    return {
        "number": 36,
        "state": "open",
        "draft": False,
        "merged": False,
        "mergeable": True,
        "mergeable_state": "clean",
        "base": {"ref": "main", "repo": {"id": REPO_ID}},
        "head": {"sha": HEAD, "repo": {"id": REPO_ID}},
        **overrides,
    }


class MergeWhenReadyTests(unittest.TestCase):
    def setUp(self):
        self.api = self.start_patch(patch.object(gate, "api"))
        self.now = 0
        self.start_patch(patch.object(gate.time, "monotonic", self.monotonic))
        self.start_patch(patch.object(gate.time, "sleep", self.sleep))

    def start_patch(self, patcher):
        value = patcher.start()
        self.addCleanup(patcher.stop)
        return value

    def monotonic(self):
        return self.now

    def sleep(self, seconds):
        self.now += seconds

    def assert_only_reads(self):
        self.assertTrue(self.api.call_args_list)
        self.assertEqual(self.api.call_args_list,
                         [call("GET", PR)] * self.api.call_count)

    def test_polls_pending_then_merges_expected_head(self):
        for expected_head in (HEAD, "a" * 64):
            with self.subTest(head_length=len(expected_head)):
                self.api.reset_mock()
                head = {"sha": expected_head, "repo": {"id": REPO_ID}}
                self.api.side_effect = [
                    pull(head=head, mergeable_state="blocked"),
                    pull(head=head, mergeable_state="unknown", mergeable=None),
                    pull(head=head, mergeable_state="unstable"),
                    pull(head=head, mergeable=None),
                    pull(head=head),
                    {"merged": True, "sha": MERGED_SHA},
                ]
                self.assertEqual(gate.merge_when_ready(36, expected_head), MERGED_SHA)
                self.assertEqual(self.api.call_args_list, [
                    call("GET", PR),
                    call("GET", PR),
                    call("GET", PR),
                    call("GET", PR),
                    call("GET", PR),
                    call("PUT", f"{PR}/merge", sha=expected_head, merge_method="merge"),
                ])

    def test_rejects_ineligible_pull_requests_without_put(self):
        cases = {
            "same-owner fork": pull(
                base={"ref": "main", "repo": {"id": REPO_ID, "owner": {"login": "tebeco"}}},
                head={"sha": HEAD, "repo": {"id": 123, "owner": {"login": "tebeco"}}},
            ),
            "missing head repo": pull(head={"sha": HEAD}),
            "null head repo": pull(head={"sha": HEAD, "repo": None}),
            "draft": pull(draft=True),
            "unknown draft state": pull(draft=None),
            "other base repository": pull(base={"ref": "main", "repo": {"id": 123}}),
            "retargeted": pull(base={"ref": "release", "repo": {"id": REPO_ID}}),
            "closed": pull(state="closed"),
            "behind": pull(mergeable_state="behind"),
            "conflict": pull(mergeable_state="dirty", mergeable=False),
            "clean but not mergeable": pull(mergeable=False),
        }
        for label, payload in cases.items():
            with self.subTest(case=label):
                self.api.reset_mock()
                self.api.side_effect = [payload]
                with self.assertRaises(gate.Hold):
                    gate.merge_when_ready(36, HEAD)
                self.assert_only_reads()

    def test_rejects_revision_change_while_waiting(self):
        self.api.side_effect = [
            pull(mergeable_state="blocked"),
            pull(head={"sha": "c" * 40, "repo": {"id": REPO_ID}}),
        ]
        with self.assertRaises(gate.Hold):
            gate.merge_when_ready(36, HEAD)
        self.assertEqual(self.api.call_args_list, [call("GET", PR), call("GET", PR)])

    def test_times_out_without_put(self):
        self.api.return_value = pull(mergeable_state="unknown", mergeable=None)
        with self.assertRaises(gate.Hold):
            gate.merge_when_ready(36, HEAD, timeout=3, interval=1)
        self.assertGreater(self.api.call_count, 1)
        self.assert_only_reads()

    def test_does_not_retry_merge_denial_or_error(self):
        for result, exception in (
            ({"merged": False, "message": "merge denied"}, gate.Hold),
            (gate.Hold("API error"), gate.Hold),
        ):
            with self.subTest(result=result):
                self.api.reset_mock()
                self.api.side_effect = [pull(), result]
                with self.assertRaises(exception):
                    gate.merge_when_ready(36, HEAD)
                self.assertEqual(self.api.call_args_list, [
                    call("GET", PR),
                    call("PUT", f"{PR}/merge", sha=HEAD, merge_method="merge"),
                ])


class TransportTests(unittest.TestCase):
    def test_merge_transport_uses_a_head_bound_normal_rest_merge(self):
        data = {"merged": True, "sha": MERGED_SHA}
        with patch.object(gate.subprocess, "check_output", return_value=json.dumps(data).encode()) as run:
            self.assertEqual(gate.api("PUT", f"{PR}/merge", sha=HEAD, merge_method="merge"), data)
            run.assert_called_once_with([
                "gh", "api", "--hostname", "github.com", "--method", "PUT", f"{PR}/merge",
                "-f", f"sha={HEAD}", "-f", "merge_method=merge",
            ], timeout=30)

    def test_fork_url_is_not_an_opt_in(self):
        with patch.object(gate.sys, "argv", ["merge_internal_pr", "https://github.com/fork/TeBeCoTerm/pull/36", HEAD]), \
                patch.object(gate, "api") as api, patch.object(gate.sys, "stderr"):
            with self.assertRaises(SystemExit) as result:
                gate.main()
            self.assertEqual(result.exception.code, 2)
            api.assert_not_called()
