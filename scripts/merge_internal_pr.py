"""Wait to merge one explicitly selected upstream PR revision. Run from trusted main."""
import argparse
import json
import re
import subprocess
import sys
import time


REPO = 'tebeco/TeBeCoTerm'
REPO_ID = 1486960816
BASE = 'main'
URL = re.compile(r'https://github\.com/' + REPO + r'/pull/([1-9][0-9]*)')
SHA = re.compile(r'(?:[0-9a-f]{40}|[0-9a-f]{64})')
WAITING = {'unknown', 'blocked', 'unstable', 'clean'}


class Hold(RuntimeError):
    """Stop without attempting a merge or retrying a failed write."""


def api(method, endpoint, **fields):
    args = ['gh', 'api', '--hostname', 'github.com', '--method', method, endpoint]
    for key, value in fields.items():
        args.extend(('-f', f'{key}={value}'))
    try:
        data = json.loads(subprocess.check_output(args, timeout=30))
        if isinstance(data, dict):
            return data
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        raise Hold(f'GitHub {method} failed; check the PR before retrying') from error
    raise Hold(f'Unexpected GitHub {method} response; check the PR before retrying')


def require_internal(pr, number, expected_head):
    try:
        base, head = pr['base'], pr['head']
        if base['repo']['id'] != REPO_ID or head['repo']['id'] != REPO_ID:
            raise Hold('Fork and other cross-repository PRs must be merged manually')
        if pr['number'] != number or base['ref'] != BASE:
            raise Hold('PR identity or target branch changed')
        if head['sha'] != expected_head:
            raise Hold('PR head changed; review and opt in again for the new revision')
        if pr['state'] != 'open' or pr['draft'] is not False or pr['merged'] is not False:
            raise Hold('PR is not open and ready for review')
    except (KeyError, TypeError) as error:
        raise Hold('Cannot verify PR identity, revision, or readiness') from error


def merge_when_ready(number, expected_head, *, timeout=2700, interval=15):
    if (type(number) is not int or number <= 0 or not isinstance(expected_head, str)
            or not SHA.fullmatch(expected_head)):
        raise Hold('Supply a positive PR number and a full head commit ID')
    endpoint = f'repos/{REPO}/pulls/{number}'
    deadline = time.monotonic() + timeout
    while True:
        pr = api('GET', endpoint)
        require_internal(pr, number, expected_head)
        status = pr.get('mergeable_state')
        if status == 'behind':
            raise Hold('PR is behind main; rebase, let CI run again, then opt in for the new head')
        if (pr.get('mergeable') is False or not isinstance(status, str)
                or status not in WAITING):
            raise Hold('GitHub reports a conflict or an unrecognized merge state')
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise Hold('Timed out waiting for GitHub requirements; PR left open')
        if status == 'clean' and pr.get('mergeable') is True:
            # This endpoint does not enable native auto-merge or a merge queue.
            # GitHub compares sha and applies branch protection at the actual write.
            result = api('PUT', f'{endpoint}/merge', sha=expected_head, merge_method='merge')
            commit = result.get('sha')
            if result.get('merged') is True and isinstance(commit, str) and SHA.fullmatch(commit):
                return commit
            raise Hold('Merge not confirmed; check the PR before retrying')
        time.sleep(min(interval, remaining))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pr_url', help=f'canonical https://github.com/{REPO}/pull/NUMBER URL')
    parser.add_argument('head_sha', help='full SHA of the exact PR head you pushed or approved')
    args = parser.parse_args()
    match = URL.fullmatch(args.pr_url)
    if match is None or not SHA.fullmatch(args.head_sha):
        parser.error('supply the canonical upstream PR URL and full head commit ID')
    try:
        commit = merge_when_ready(int(match[1]), args.head_sha)
    except Hold as error:
        print(f'HOLD: {error}', file=sys.stderr)
        return 1
    print(f'Merged {args.pr_url} as {commit}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
