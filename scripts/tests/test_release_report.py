"""Exercise the report workflow offline using the same two inputs as the skill."""

import csv
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


RENDER = Path(__file__).resolve().parents[2] / '.agents/skills/release-plan/render_report.py'
RELEASE = 'https://github.com/microsoft/terminal/releases/tag/'


class ReleaseReportTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.out = self.root / 'out'
        self.tags = ['v1.2.9.0', 'v1.2.10.0', 'v1.3.1.0']
        self.notes = [{'tag': tag, 'channel': 'stable', 'published_at': '2026-03-01T10:00:00Z',
                       'url': RELEASE + tag, 'body': 'Full notes.'} for tag in self.tags]
        fix = {'feature': 'Title', 'kind': 'fix', 'text': 'Keep the <old> title.'}
        self.preview = RELEASE + 'v1.3.0.0'
        self.change = 'https://github.com/microsoft/terminal/pull/42'
        self.review = {'repository': 'microsoft/terminal', 'from': 'v1.1.0', 'to': self.tags[-1],
                       'features': {'Title': 'Set a title.', 'Clipboard': 'Copy and paste.'},
                       'releases': {self.tags[0]: [dict(fix, changes=[self.change])], self.tags[1]: [],
                                    self.tags[2]: [dict(fix, supporting=[self.preview]),
                                                   {'feature': 'Clipboard', 'kind': 'breaking',
                                                    'text': 'Formerly accepted writes are rejected.'},
                                                   {'feature': 'Clipboard', 'kind': 'qualification',
                                                    'text': 'A paste fix is unconfirmed.'}]}}

    def generate(self):
        args = []
        for file, data in [('notes.json', self.notes), ('review.json', self.review)]:
            path = self.root / file
            path.write_text(json.dumps(data), encoding='utf-8')
            args.append(path)
        return subprocess.run([sys.executable, '-B', RENDER, *args, self.out], text=True, capture_output=True)

    def rows(self, name):
        with (self.out / (name + '.tsv')).open(encoding='utf-8', newline='') as f:
            return list(csv.DictReader(f, delimiter='\t'))

    def test_release_and_feature_views_share_evidence_but_group_backports_only_in_pivot(self):
        self.out.mkdir()
        (self.out / 'local-comparison.md').write_text('Source review only.')
        run = self.generate()
        self.assertEqual(run.returncode, 0, run.stderr)
        self.assertIn('3 stable releases in (v1.1.0, v1.3.1.0]; 2 named features', run.stdout)
        releases = self.rows('releases')
        self.assertEqual([r['tag'] for r in releases], self.tags)
        self.assertEqual(releases[1]['Upstream bug fixes'], 'None reported in these notes.')
        self.assertNotIn(self.preview, releases[0]['Upstream bug fixes'])
        self.assertIn(self.preview, releases[-1]['Upstream bug fixes'])
        self.assertIn(self.change, releases[0]['Upstream bug fixes'])
        names = self.rows('feature-names')
        self.assertEqual([r['feature_name'] for r in names], ['Clipboard', 'Title'])
        self.assertEqual(names[1]['Upstream bug fixes'], '1')
        self.assertEqual(names[1]['Feature details'], '0')  # Fix-only feature.
        self.assertEqual(names[0]['Breaking changes'], '1')
        self.assertEqual(names[0]['Known issues and qualifications'], '1')
        self.assertEqual(names[0]['Upstream bug fixes'], '0')
        fixes = self.rows('features')[1]['Upstream bug fixes']
        self.assertEqual(fixes.count('Keep the <old> title.'), 1)
        for tag in (self.tags[0], self.tags[2]):
            self.assertIn(RELEASE + tag, fixes)
        self.assertEqual([r['stable_tag'] for r in self.rows('events')], [self.tags[0]] + [self.tags[2]] * 3)
        for name in ('features', 'releases'):
            html = (self.out / (name + '.html')).read_text()
            self.assertIn('Keep the &lt;old&gt; title.', html)
            self.assertIn('href="local-comparison.md"', html)
            self.assertIn(self.change, (self.out / (name + '.md')).read_text())

    def test_missing_or_foreign_tags_are_not_silently_rendered_as_reviewed(self):
        self.review['releases']['v1.3.0.0'] = self.review['releases'].pop(self.tags[1])
        run = self.generate()
        self.assertNotEqual(run.returncode, 0)
        self.assertIn('full stable inventory', run.stderr)
        self.assertFalse(self.out.exists())

    def test_rejects_missing_bodies_unknown_kinds_names_and_invalid_sources(self):
        fix = self.review['releases'][self.tags[0]][0]
        for obj, key, value in [(self.notes[0], 'body', ''), (fix, 'feature', 'TYPO'), (fix, 'kind', 'maybe fixed'),
                                (fix, 'changes', ['#42']), (self.review, 'from', '1.x'), (self.review, 'to', '1.x')]:
            old = obj[key]
            with self.subTest(key=key):
                obj[key] = value
                self.assertNotEqual(self.generate().returncode, 0)
                self.assertFalse(self.out.exists())
            obj[key] = old

    def test_other_repository_is_identified_in_both_views_and_cannot_reuse_a_foreign_review(self):
        repo = 'example/editor'
        for row in self.notes:
            row['url'] = row['url'].replace('microsoft/terminal', repo)
        self.assertNotEqual(self.generate().returncode, 0)
        self.assertFalse(self.out.exists())
        self.review.update(repository=repo, **{'from': 'spring-release'})
        run = self.generate()
        self.assertEqual(run.returncode, 0, run.stderr)
        for view in ('features', 'releases'):
            for ext in ('html', 'md'):
                contents = (self.out / f'{view}.{ext}').read_text()
                self.assertIn(f'{repo} by ', contents)
                self.assertNotIn('Windows Terminal by ', contents)
