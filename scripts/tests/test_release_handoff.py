from copy import deepcopy
from datetime import datetime, timezone
from pathlib import Path
import runpy
import unittest


verify = runpy.run_path(str(Path(__file__).resolve().parents[1] / 'check-release-handoff.py'))['verify']
REPOSITORY_ID = 1486960816
DIGEST = 'a' * 64
HEAD = 'b' * 40


class ReleaseHandoffTests(unittest.TestCase):
    def setUp(self):
        self.expected = dict(
            artifact_id=42, name='release-build-3', sha256=DIGEST,
            run_id=73, head_sha=HEAD, repository_id=REPOSITORY_ID,
            now=datetime(2026, 12, 9, tzinfo=timezone.utc),
        )
        self.artifact = {
            'id': 42,
            'name': 'release-build-3',
            'digest': f'sha256:{DIGEST}',
            'expired': False,
            'expires_at': '2026-12-10T00:00:00Z',
            'workflow_run': {
                'id': 73,
                'head_sha': HEAD,
                'repository_id': REPOSITORY_ID,
                'head_repository_id': REPOSITORY_ID,
            },
        }

    def test_accepts_both_digest_forms_for_each_handoff(self):
        for name in ('release-build-3', 'release-signed-3'):
            for uploaded in (DIGEST, f'sha256:{DIGEST}'):
                for reported in (DIGEST, f'sha256:{DIGEST}'):
                    with self.subTest(name=name, uploaded=uploaded, reported=reported):
                        verify(
                            dict(self.artifact, name=name, digest=reported),
                            **dict(self.expected, name=name, sha256=uploaded),
                        )

    def test_rejects_bad_artifact_metadata(self):
        for key, value in (
            ('id', '42'), ('id', 43), ('name', 'release-build-2'),
            ('name', 'release-signed-3'), ('digest', 'c' * 64),
            ('digest', DIGEST.upper()), ('digest', f'sha512:{DIGEST}'),
            ('digest', None), ('expired', True), ('expired', None),
            ('expires_at', '2026-12-09T00:00:00Z'),
            ('expires_at', '2026-12-10T00:00:00'),
            ('expires_at', None), ('workflow_run', None),
        ):
            with self.subTest(key=key, value=value):
                with self.assertRaises(ValueError):
                    verify(dict(self.artifact, **{key: value}), **self.expected)

    def test_rejects_other_run_commit_and_repository(self):
        for key, value in (
            ('id', 74), ('head_sha', 'c' * 40),
            ('repository_id', 1), ('head_repository_id', 1),
        ):
            with self.subTest(key=key):
                artifact = deepcopy(self.artifact)
                artifact['workflow_run'][key] = value
                with self.assertRaisesRegex(ValueError, key):
                    verify(artifact, **self.expected)

    def test_rejects_missing_or_malformed_producer_digest(self):
        for value in ('', f'sha256:{DIGEST.upper()}'):
            with self.subTest(value=value):
                with self.assertRaisesRegex(ValueError, 'lowercase SHA-256'):
                    verify(self.artifact, **dict(self.expected, sha256=value))

    def test_rejects_fork_even_if_run_and_source_match_it(self):
        artifact = deepcopy(self.artifact)
        artifact['workflow_run'].update(repository_id=1, head_repository_id=1)
        with self.assertRaisesRegex(ValueError, 'canonical repository'):
            verify(artifact, **dict(self.expected, repository_id=1))
