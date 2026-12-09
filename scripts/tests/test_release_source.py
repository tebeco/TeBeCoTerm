import os
from pathlib import Path
import subprocess
import tempfile
import unittest


CHECKER = Path(__file__).resolve().parents[1] / 'check-release-source.sh'
VERSION = '0.0.987654'
TAG = f'v{VERSION}'


class ReleaseSourceTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.env = {
            'PATH': os.environ['PATH'],
            'GIT_CONFIG_NOSYSTEM': '1',
            'GIT_CONFIG_GLOBAL': os.devnull,
            'GITHUB_REPOSITORY_ID': '1486960816',
            'GITHUB_EVENT_NAME': 'push',
            'GITHUB_REF': f'refs/tags/{TAG}',
            'GITHUB_REF_NAME': TAG,
        }
        self.git('init', '-q', '-b', 'main')
        self.git('config', 'user.name', 'Release fixture')
        self.git('config', 'user.email', 'fixture@example.test')
        self.git('commit', '-qm', 'Tagged source', '--allow-empty')
        self.event_commit = self.git('rev-parse', 'HEAD')
        self.env['GITHUB_SHA'] = self.event_commit
        self.git('tag', TAG)
        self.git('commit', '-qm', 'Later main commit', '--allow-empty')
        self.git('update-ref', 'refs/remotes/origin/main', 'HEAD')
        self.checkout('refs/tags/' + TAG)

    def git(self, *args):
        return subprocess.check_output(
            ['git', *args], cwd=self.root, env=self.env, text=True,
        ).strip()

    def checkout(self, ref):
        self.git('checkout', '-q', '--detach', ref)

    def check(self, version=VERSION, **overrides):
        return subprocess.run(
            ['bash', CHECKER, version], cwd=self.root, env=self.env | overrides,
            text=True, capture_output=True,
        )

    def assert_rejected(self, result, message):
        self.assertNotEqual(result.returncode, 0)
        self.assertIn(message, result.stderr)

    def test_accepts_lightweight_and_annotated_tags_on_main(self):
        result = self.check()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.git('tag', '-fa', TAG, '-m', 'Fixture tag')
        for event_sha in (self.event_commit, self.git('rev-parse', f'refs/tags/{TAG}')):
            with self.subTest(event_sha=event_sha):
                result = self.check(GITHUB_SHA=event_sha)
                self.assertEqual(result.returncode, 0, result.stderr)

    def test_rejects_wrong_repository_event_ref_or_version(self):
        for overrides, message in (
            ({'GITHUB_REPOSITORY_ID': '1'}, 'canonical repository'),
            ({'GITHUB_EVENT_NAME': 'workflow_dispatch'}, 'push event'),
            ({'GITHUB_REF': f'refs/heads/{TAG}'}, 'match App/Info.plist'),
            ({'GITHUB_REF_NAME': 'v0.0.1'}, 'match App/Info.plist'),
            ({'version': VERSION + '-preview'}, 'match App/Info.plist'),
        ):
            with self.subTest(overrides=overrides):
                self.assert_rejected(self.check(**overrides), message)

    def test_rejects_event_checkout_or_tag_mismatch(self):
        main = self.git('rev-parse', 'refs/remotes/origin/main')
        message = 'must resolve to the same commit'
        self.assert_rejected(self.check(GITHUB_SHA=main), message)
        self.checkout(main)
        self.assert_rejected(self.check(), message)
        self.checkout(self.event_commit)
        self.git('tag', '-f', TAG, main)
        self.assert_rejected(self.check(), message)

    def test_rejects_source_outside_main(self):
        self.git('commit', '-qm', 'Commit outside main', '--allow-empty')
        self.git('tag', '-f', TAG)
        self.assert_rejected(
            self.check(GITHUB_SHA=self.git('rev-parse', 'HEAD')), 'Tag a commit on main',
        )
