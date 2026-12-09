"""Local consistency checks for the reviewed workflows and selected-actions payload."""
import json
from pathlib import Path
import re
import unittest


GITHUB = Path(__file__).resolve().parents[2] / '.github'


class TrustedActionsTests(unittest.TestCase):
    def setUp(self):
        self.payload = json.loads((GITHUB / 'trusted-actions.json').read_text())

    def test_selected_actions_are_exact_pins(self):
        self.assertEqual(self.payload.keys(), {
            'github_owned_allowed', 'verified_allowed', 'patterns_allowed',
        })
        self.assertIs(self.payload['github_owned_allowed'], False)
        self.assertIs(self.payload['verified_allowed'], False)
        pins = self.payload['patterns_allowed']
        self.assertEqual(len(pins), 3)
        self.assertEqual({pin.split('@')[0] for pin in pins}, {
            'actions/checkout', 'actions/upload-artifact', 'actions/download-artifact',
        })
        for pin in pins:
            with self.subTest(pin=pin):
                self.assertIsNotNone(re.fullmatch(r'actions/[a-z-]+@[0-9a-f]{40}', pin))

    def test_reviewed_workflow_references_are_listed(self):
        # Match the checked-in block syntax only. Workflow integrity is checked
        # separately against the reviewed Git blobs.
        for name in ('ci.yml', 'release.yml'):
            with self.subTest(workflow=name):
                workflow = (GITHUB / 'workflows' / name).read_text()
                references = re.findall(r'^[ \t]*(?:- )?uses: *(\S+)', workflow, re.M)
                self.assertTrue(references)
                self.assertLessEqual(set(references), set(self.payload['patterns_allowed']))
