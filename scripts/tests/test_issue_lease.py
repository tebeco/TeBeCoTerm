"""Exercise the real Git compare-and-swap against a temporary bare origin."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import subprocess
import tempfile
import threading
import unittest


LEASE = Path(__file__).resolve().parents[1] / 'issue-lease.sh'


def run(cwd, *args, check=True):
    return subprocess.run(args, cwd=cwd, text=True, capture_output=True, check=check)


class IssueLeaseTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        run(self.root, 'git', 'init', '--bare', 'remote.git')
        self.workers = []
        for name in ('a', 'b'):
            run(self.root, 'git', 'clone', 'remote.git', name)
            worker = self.root / name
            for key, value in [('user.name', 'Same worker'), ('user.email', 'worker@example.test'), ('commit.gpgsign', 'false')]:
                run(worker, 'git', 'config', key, value)
            self.workers.append(worker)

    def test_only_one_winner_and_stale_release_cannot_unlock_successor(self):
        barrier = threading.Barrier(2)

        def contend(worker):
            barrier.wait(timeout=10)
            return run(worker, LEASE, 'acquire', 'issue-42', check=False)

        with ThreadPoolExecutor(max_workers=2) as pool:
            results = list(pool.map(contend, self.workers))
        self.assertCountEqual([r.returncode for r in results], [0, 3], [r.stderr for r in results])
        idx = next(i for i, r in enumerate(results) if r.returncode == 0)
        first, second = self.workers[idx], self.workers[1-idx]
        old = results[idx].stdout.strip()
        # Unrelated work and the short triage publishing lock remain available.
        for key in ('issue-43', 'triage'):
            other = run(second, LEASE, 'acquire', key).stdout.strip()
            run(second, LEASE, 'release', key, other)
        run(first, LEASE, 'release', 'issue-42', old)
        new = run(second, LEASE, 'acquire', 'issue-42').stdout.strip()
        self.assertNotEqual(old, new)
        self.assertNotEqual(run(first, LEASE, 'release', 'issue-42', old, check=False).returncode, 0)
        head = run(first, 'git', 'ls-remote', 'origin', 'refs/heads/agents/leases/issue-42').stdout.split()[0]
        self.assertEqual(head, new)
        run(second, LEASE, 'release', 'issue-42', new)

    def test_failure_is_not_reported_as_contention(self):
        worker = self.workers[0]
        self.assertEqual(run(worker, LEASE, 'acquire', 'main', check=False).returncode, 2)
        run(worker, 'git', 'remote', 'remove', 'origin')
        result = run(worker, LEASE, 'acquire', 'triage', check=False)
        self.assertEqual(result.returncode, 1)
        self.assertEqual(result.stdout, '')
