"""Pure scope check for a local issue-agent leaf handoff."""

from __future__ import annotations

import argparse
import re
import sys
from dataclasses import dataclass


@dataclass(frozen=True)
class Issue:
    repository: str
    number: int


@dataclass(frozen=True)
class OperatorScope:
    root: Issue
    tracker: bool = False


def allows_leaf(
    scope: OperatorScope | None,
    path: tuple[Issue, ...],
    *,
    native_edges: frozenset[tuple[Issue, Issue]] = frozenset(),
    approved_edges: frozenset[tuple[Issue, Issue]] = frozenset(),
) -> bool:
    """Check a path to a verified leaf using independently verified inputs.

    The caller authenticates the operator, verifies issue roles and canonical
    repository names, and supplies current native edges or trusted approvals.
    Public text is useful for proposing paths, never for populating these inputs.
    """
    if scope is None or not path or path[0] != scope.root:
        return False
    if not scope.tracker:
        return len(path) == 1
    if len(path) < 2 or len(set(path)) != len(path):
        return False
    if any(issue.repository != scope.root.repository for issue in path):
        return False
    return all(
        edge in native_edges or edge in approved_edges
        for edge in zip(path, path[1:])
    )


REPO = "tebeco/TeBeCoTerm"


def issue_number(value):
    if not re.fullmatch(r"[1-9][0-9]{0,15}", value):
        raise argparse.ArgumentTypeError("expected a canonical issue number")
    return Issue(REPO, int(value))


def edge(value):
    left, separator, right = value.partition(":")
    if not separator:
        raise argparse.ArgumentTypeError("expected PARENT:CHILD")
    return issue_number(left), issue_number(right)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    request = parser.add_mutually_exclusive_group(required=True)
    request.add_argument("--leaf", type=issue_number, help="verified operator's requested leaf")
    request.add_argument("--tracker", type=issue_number, help="verified operator's requested tracker")
    parser.add_argument("--native-edge", action="append", type=edge, default=[])
    parser.add_argument("--approved-edge", action="append", type=edge, default=[])
    parser.add_argument("path", nargs="+", type=issue_number, help="root through current leaf")
    args = parser.parse_args(argv)
    scope = OperatorScope(args.leaf or args.tracker, tracker=args.tracker is not None)
    if allows_leaf(scope, tuple(args.path), native_edges=frozenset(args.native_edge),
                   approved_edges=frozenset(args.approved_edge)):
        return 0
    print("HOLD: proposed leaf is outside the verified operator scope", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main())
