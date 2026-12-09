"""Report an advisory fork PR snapshot for maintainer intake."""

import argparse
import json
import re
import subprocess
import sys


REPO = "tebeco/TeBeCoTerm"
REPO_ID = 1486960816
PR_URL = re.compile(r"https://github\.com/" + REPO + r"/pull/([1-9][0-9]*)")
MAIN_REF = f"repos/{REPO}/git/ref/heads/main"
SHA = re.compile(r"(?:[0-9a-f]{40}|[0-9a-f]{64})")


class Hold(RuntimeError):
    """Intake metadata could not be validated."""


def read_api(endpoint):
    try:
        return json.loads(subprocess.check_output(
            ["gh", "api", "--hostname", "github.com", "--method", "GET", endpoint],
            timeout=30,
            stderr=subprocess.DEVNULL,
        ))
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        raise Hold("GitHub API read failed") from error


def full_sha(value):
    return isinstance(value, str) and SHA.fullmatch(value) is not None


def snapshot(pr_url):
    match = PR_URL.fullmatch(pr_url)
    if match is None:
        raise Hold("Supply a canonical upstream PR URL")
    number = match[1]
    pr = read_api(f"repos/{REPO}/pulls/{number}")
    try:
        base, head = pr["base"], pr["head"]
        if (type(pr["number"]) is not int or str(pr["number"]) != number
                or type(base["repo"]["id"]) is not int
                or base["repo"]["id"] != REPO_ID or base["ref"] != "main"):
            raise Hold("PR identity or target does not match upstream main")
        if pr["state"] != "open":
            raise Hold("PR is not open")
        source_id = head["repo"]["id"]
        if type(source_id) is not int or source_id <= 0:
            raise Hold("Missing or invalid source repository ID")
        if source_id == REPO_ID:
            raise Hold("Same-repository PRs are outside fork intake")
        head_sha = head["sha"]
        if not full_sha(head_sha):
            raise Hold("Missing or invalid fork head SHA")
    except (KeyError, TypeError) as error:
        raise Hold("Missing or invalid PR metadata") from error

    ref = read_api(MAIN_REF)
    try:
        main_sha = ref["object"]["sha"]
        if (ref["ref"] != "refs/heads/main" or ref["object"]["type"] != "commit"
                or not full_sha(main_sha)):
            raise Hold("Invalid upstream main ref")
    except (KeyError, TypeError) as error:
        raise Hold("Missing or invalid upstream main ref") from error
    return head_sha, main_sha


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pr_url", help=f"canonical https://github.com/{REPO}/pull/NUMBER URL")
    args = parser.parse_args(argv)
    try:
        head, main_sha = snapshot(args.pr_url)
    except Hold as error:
        print(f"HOLD: {error}", file=sys.stderr)
        return 2
    print(f"HOLD: {args.pr_url} remains on maintainer intake. All fork results are advisory.")
    print(f"Observed fork head SHA: {head}")
    print(f"Observed current main SHA: {main_sha}")
    return 1  # A snapshot never authorizes a merge.


if __name__ == "__main__":
    sys.exit(main())
