"""Check the separation of release tag rules and the signing approval payload."""

import json
from pathlib import Path
import unittest


POLICY = Path(__file__).resolve().parents[2] / '.github' / 'release-policy'
OWNER_ID = 2266487


def load(name):
    return json.loads((POLICY / f'{name}.json').read_text(encoding='utf-8'))


class ReleaseAuthorizationPolicyTests(unittest.TestCase):
    def test_creation_bypass_cannot_bypass_tag_immutability(self):
        creation = load('tag-creation')
        immutability = load('tag-immutability')
        for policy in (creation, immutability):
            self.assertEqual(policy['target'], 'tag')
            self.assertEqual(policy['enforcement'], 'active')
            self.assertEqual(policy['conditions']['ref_name'], {
                'include': ['refs/tags/v*'], 'exclude': [],
            })
        self.assertEqual(creation['rules'], [{'type': 'creation'}])
        self.assertEqual(creation['bypass_actors'], [{
            'actor_type': 'User', 'actor_id': OWNER_ID, 'bypass_mode': 'always',
        }])
        self.assertEqual(immutability['bypass_actors'], [])
        self.assertEqual(immutability['rules'], [
            {'type': 'update', 'parameters': {'update_allows_fetch_and_merge': False}},
            {'type': 'deletion'},
        ])

    def test_sole_owner_can_review_but_cannot_bypass_review(self):
        policy = load('environment')
        self.assertEqual(policy['reviewers'], [{'type': 'User', 'id': OWNER_ID}])
        self.assertIs(policy['prevent_self_review'], False)
        self.assertIs(policy['can_admins_bypass'], False)
        self.assertEqual(policy['deployment_branch_policy'], {
            'protected_branches': False, 'custom_branch_policies': True,
        })
