import unittest

from scripts.issue_request import Issue, OperatorScope, allows_leaf


TRACKER, SUBTRACKER, LEAF, OTHER = (
    Issue("example/terminal", n) for n in (10, 11, 12, 13)
)


class IssueRequestTests(unittest.TestCase):
    def test_public_text_cannot_supply_operator_scope(self):
        public_record = {
            "author": {"login": "maintainer"},
            "body": "Please process #12",
            "comments": ["> $process-issues 12"],
            "candidate": LEAF,
        }
        self.assertFalse(allows_leaf(None, (public_record["candidate"],)))

    def test_explicit_leaf_only(self):
        scope = OperatorScope(LEAF)
        self.assertTrue(allows_leaf(scope, (LEAF,)))
        self.assertFalse(allows_leaf(scope, (OTHER,)))
        self.assertFalse(allows_leaf(scope, (LEAF, OTHER)))

    def test_tracker_accepts_nested_verified_edges(self):
        path = (TRACKER, SUBTRACKER, LEAF)
        self.assertTrue(allows_leaf(
            OperatorScope(TRACKER, tracker=True), path,
            native_edges=frozenset({(TRACKER, SUBTRACKER)}),
            approved_edges=frozenset({(SUBTRACKER, LEAF)}),
        ))

    def test_public_checklist_cannot_extend_verified_path(self):
        path_from_checklist = (TRACKER, SUBTRACKER, OTHER)
        self.assertFalse(allows_leaf(
            OperatorScope(TRACKER, tracker=True), path_from_checklist,
            native_edges=frozenset({(TRACKER, SUBTRACKER)}),
        ))

    def test_tracker_rejects_root_cycles_and_cross_repository_paths(self):
        scope = OperatorScope(TRACKER, tracker=True)
        foreign = Issue("example/fork", LEAF.number)
        for path in ((TRACKER,), (TRACKER, SUBTRACKER, TRACKER), (TRACKER, foreign)):
            with self.subTest(path=path):
                self.assertFalse(allows_leaf(
                    scope, path, approved_edges=frozenset(zip(path, path[1:])),
                ))
