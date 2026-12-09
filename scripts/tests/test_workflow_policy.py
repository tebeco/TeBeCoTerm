"""Inert Git trees only; no fixture is loaded by Actions or executed as a workflow."""
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
CHECK = ROOT / 'scripts/check_workflow_policy.py'


class WorkflowPolicyTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.workflows = self.root / '.github/workflows'
        self.git('init', '-q')
        self.git('config', 'user.name', 'Policy tests')
        self.git('config', 'user.email', 'tests@example.test')
        self.git('config', 'commit.gpgsign', 'false')
        shutil.copytree(ROOT / '.github/workflows', self.workflows, symlinks=True)

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.root, text=True).strip()

    def result(self, sha=None):
        if sha is None:
            self.git('add', '-A')
            self.git('commit', '-qm', 'Inert fixture')
            sha = self.git('rev-parse', 'HEAD')
        return subprocess.run([sys.executable, '-I', CHECK, sha], cwd=self.root,
                              text=True, capture_output=True)

    def test_checked_in_workflows_are_reviewed(self):
        (self.root / 'README.md').write_text('ordinary PR change')
        result = self.result()
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_no_new_event_or_indirect_handler_can_opt_itself_in(self):
        (self.root / 'scripts').mkdir()
        (self.root / 'scripts/check_workflow_policy.py').write_text('# candidate copy, not policy')
        for event in ('pull_request_target', 'issue_comment', 'label', 'workflow_run', 'workflow_call'):
            with self.subTest(event=event):
                (self.workflows / 'extra.yaml').write_text(f'on: {event}\njobs: {{}}\n')
                result = self.result()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn('unreviewed workflow entry', result.stderr)

    def test_changes_inside_reviewed_handlers_also_require_intake(self):
        cases = [('ci.yml', 'contents: read', 'contents: write'),
                 ('ci.yml', 'contents: read', 'id-token: write'),
                 ('ci.yml', 'ubuntu-latest', 'self-hosted'),
                 ('ci.yml', 'make test-tools', 'echo "${{ github.event.pull_request.title }}"'),
                 ('ci.yml', 'cache-mode: none\n\n', ''),
                 ('release.yml', 'cache-mode: none\n\n', ''),
                 ('release.yml', '    runs-on: macos-26',
                  '    cache-mode: write\n    runs-on: macos-26'),
                 ('release.yml', 'run: make ci', 'uses: actions/download-artifact@fixture')]
        for name, old, new in cases:
            with self.subTest(name=name, change=new):
                original = (ROOT / '.github/workflows' / name).read_text()
                self.assertIn(old, original)
                (self.workflows / name).write_text(original.replace(old, new, 1))
                result = self.result()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(name, result.stderr)
                (self.workflows / name).write_text(original)

    def test_missing_workflow_symlink_and_unavailable_commit_fail_closed(self):
        release = self.workflows / 'release.yml'
        release.unlink()
        self.assertIn('missing reviewed workflow', self.result().stderr)
        release.symlink_to('ci.yml')
        self.assertIn('unreviewed workflow entry', self.result().stderr)
        for rev in ('HEAD', '0' * 40):
            self.assertNotEqual(self.result(rev).returncode, 0)
