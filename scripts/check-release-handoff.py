"""Verify release artifact REST metadata against the producing job and current run."""

import json
import os
import re
import sys
from datetime import datetime, timezone


REPOSITORY_ID = 1486960816


def positive_id(value):
    if not re.fullmatch(r'[1-9][0-9]*', value):
        raise ValueError('expected a positive numeric ID')
    return int(value)


def digest(value):
    match = re.fullmatch(r'(?:sha256:)?([a-f0-9]{64})', value) if isinstance(value, str) else None
    if not match:
        raise ValueError('expected a lowercase SHA-256 digest')
    return match[1]


def verify(artifact, *, artifact_id, name, sha256, run_id, head_sha, repository_id, now):
    if repository_id != REPOSITORY_ID:
        raise ValueError('release requires the canonical repository')
    if not isinstance(artifact, dict):
        raise ValueError('expected an artifact metadata object')
    run = artifact.get('workflow_run')
    if not isinstance(run, dict):
        raise ValueError('artifact is missing workflow run metadata')

    for data, key, expected in (
        (artifact, 'id', artifact_id),
        (artifact, 'name', name),
        (run, 'id', run_id),
        (run, 'head_sha', head_sha),
        (run, 'repository_id', repository_id),
        (run, 'head_repository_id', repository_id),
    ):
        actual = data.get(key)
        if type(actual) is not type(expected) or actual != expected:
            raise ValueError(f'artifact metadata mismatch for {key}')

    if digest(artifact.get('digest')) != digest(sha256):
        raise ValueError('artifact digest mismatch')
    if artifact.get('expired') is not False:
        raise ValueError('artifact is expired or missing expiry status')
    expires_at = artifact.get('expires_at')
    if not isinstance(expires_at, str):
        raise ValueError('artifact is missing its expiration time')
    expires = datetime.fromisoformat(expires_at.replace('Z', '+00:00'))
    if expires.tzinfo is None or expires <= now:
        raise ValueError('artifact expiration must be in the future')


def main():
    try:
        artifact = json.load(sys.stdin)
        verify(
            artifact,
            artifact_id=positive_id(os.environ['ARTIFACT_ID']),
            name=os.environ['ARTIFACT_NAME'],
            sha256=os.environ['ARTIFACT_DIGEST'],
            run_id=positive_id(os.environ['GITHUB_RUN_ID']),
            head_sha=os.environ['GITHUB_SHA'],
            repository_id=positive_id(os.environ['GITHUB_REPOSITORY_ID']),
            now=datetime.now(timezone.utc),
        )
    except (KeyError, ValueError) as error:
        print(f'Release handoff rejected: {error}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
