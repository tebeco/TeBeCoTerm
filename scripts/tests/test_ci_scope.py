"""Exercise the CI path filter against Git trees, not a mock list of filenames."""
from pathlib import Path
import subprocess
import tempfile
import unittest


SCOPE = Path(__file__).resolve().parents[1] / 'ci-scope.sh'


class ScopeTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.git('init', '-b', 'main')
        self.git('config', 'user.name', 'CI test')
        self.git('config', 'user.email', 'ci@example.test')
        self.git('config', 'commit.gpgsign', 'false')
        self.start = self.commit('README.md', 'Sources/Terminal.swift')

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.root, text=True).strip()

    def commit(self, *names):
        for name in names:
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            with path.open('a') as f:
                f.write(name + '\n')
        self.git('add', '-A')
        self.git('commit', '-qm', 'change')
        return self.git('rev-parse', 'HEAD')

    def scope(self, rev):
        return subprocess.check_output([SCOPE, rev], cwd=self.root, text=True).strip()

    def test_docs_skills_and_tooling_need_no_app(self):
        self.commit('.agents/skills/process-issues/SKILL.md', '.claude/skills/process-issues',
                    'README.md', 'AGENTS.md', 'docs/build.md', '.gitignore', '.github/dependabot.yml',
                    'scripts/issue-lease.sh', 'scripts/tests/test_lease.py', 'scripts/github_status.py',
                    'scripts/github_status.css', 'scripts/github_releases.py', 'scripts/release_notes.py',
                    'scripts/release_picker.py', 'scripts/wt_stable_releases.py')
        self.assertEqual(self.scope('HEAD^...HEAD'), 'tooling')

    def test_tests_only_and_mixed_changes(self):
        self.commit('Tests/Example/test.swift', 'README.md')
        self.assertEqual(self.scope('HEAD^...HEAD'), 'tests')
        self.commit('Sources/TeBeCoTerm/Resources/schemes.json', '.agents/new-skill')
        self.assertEqual(self.scope(self.start + '...HEAD'), 'app')

    def test_packaging_and_build_inputs(self):
        for path in ('Package.swift', 'Package@swift-6.2.swift', 'Package.resolved', 'Makefile',
                     'Sources/TeBeCoTerm/App.swift', 'Sources/TeBeCoTerm/Resources/Help.md', 'App/Info.plist',
                     'App/AppIcon.icns', 'LICENSE', 'Notices/MIT.txt', 'scripts/build-app.sh',
                     'scripts/verify-app.sh', 'scripts/package-release.sh', 'scripts/ci-scope.sh',
                     '.github/workflows/ci.yml', '.github/workflows/release.yml'):
            with self.subTest(path=path):
                self.commit(path)
                self.assertEqual(self.scope('HEAD^...HEAD'), 'app')

    def test_new_build_input_alongside_swift_tests_requires_full_app(self):
        self.commit('Tests/Example/test.swift', 'Build/TeBeCoTerm.entitlements')
        self.assertEqual(self.scope('HEAD^...HEAD'), 'app')

    def test_moving_a_file_out_of_sources_counts_as_a_deletion(self):
        self.git('mv', 'Sources/Terminal.swift', 'example.md')
        self.commit()
        self.assertEqual(self.scope('HEAD^...HEAD'), 'app')

    def test_pr_merge_base_and_full_push_range(self):
        self.git('checkout', '-qb', 'skills')
        self.commit('README.md')
        self.git('checkout', '-q', 'main')
        self.commit('App/Info.plist')
        self.commit('README.md')
        self.assertEqual(self.scope('main...skills'), 'tooling') # app change on base only
        self.assertEqual(self.scope(self.start + '..main'), 'app') # not just the tip commit

    def test_an_unavailable_base_is_an_error_not_an_exemption(self):
        result = subprocess.run([SCOPE, 'missing...HEAD'], cwd=self.root, capture_output=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(result.stdout, b'')

    def push_scope(self, branch, before, head):
        return subprocess.check_output(
            [SCOPE, '--push', f'refs/heads/{branch}', before, head],
            cwd=self.root, text=True,
        ).strip()

    def test_topic_readme_followup_keeps_prior_app_change_in_scope(self):
        self.git('update-ref', 'refs/remotes/origin/main', self.start)
        self.git('checkout', '-qb', 'topic')
        before = self.commit('Sources/Terminal.swift')
        head = self.commit('README.md')
        self.assertEqual(self.push_scope('topic', before, head), 'app')

    def test_topic_uses_merge_base_with_origin_main(self):
        upstream = self.commit('App/Info.plist')
        self.git('update-ref', 'refs/remotes/origin/main', upstream)
        self.git('checkout', '-qb', 'topic', self.start)
        tooling = self.commit('README.md', 'scripts/issue-lease.sh')
        tests = self.commit('Tests/Example/test.swift')
        self.assertEqual(self.push_scope('topic', self.start, tooling), 'tooling')
        self.assertEqual(self.push_scope('topic', tooling, tests), 'tests')

    def test_main_push_uses_all_commits_since_before(self):
        app = self.commit('Sources/Terminal.swift')
        head = self.commit('README.md')
        self.assertEqual(self.push_scope('main', self.start, head), 'app')
        self.assertEqual(self.push_scope('main', app, head), 'tooling')

    def test_push_with_missing_baseline_requires_full_app(self):
        head = self.commit('README.md')
        self.assertEqual(self.push_scope('main', '0' * 40, head), 'app')
        self.assertEqual(self.push_scope('main', 'f' * 40, head), 'app')
        self.assertEqual(self.push_scope('topic', self.start, head), 'app')

    def test_push_rejects_invalid_head_and_non_branch_ref(self):
        for ref, head in (('refs/heads/main', 'f' * 40),
                          ('refs/heads/topic', 'f' * 40),
                          ('refs/tags/topic', self.start)):
            with self.subTest(ref=ref, head=head):
                result = subprocess.run(
                    [SCOPE, '--push', ref, self.start, head],
                    cwd=self.root, capture_output=True,
                )
                self.assertNotEqual(result.returncode, 0)
                self.assertEqual(result.stdout, b'')
