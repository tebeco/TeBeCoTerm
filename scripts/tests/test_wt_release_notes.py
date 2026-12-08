import io
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest.mock import patch
from urllib.error import URLError

from scripts import wt_release_notes as wt


def release(tag, **fields):
    return {"tag_name": tag, "draft": False, "prerelease": False, "name": "Windows Terminal",
            "published_at": "2026-07-01T04:00:00Z", "body": "## Changes\n* Full note", **fields}


class ReleaseNotesTests(unittest.TestCase):
    def test_reads_the_whole_numeric_interval_once_including_previews(self):
        start, end = "v1.9.8.0", "v1.10.3.0"
        entries = [release(end), release("v1.10.2", prerelease=True), release("v1.9.10.0"),
                   release(start, body=None), release("v1.9.10.0"), release("v1.11.0.0"),
                   release("v1.9.9.0", name="Windows Terminal Preview"), release("v1.9.7.0"),
                   release("v1.10.1.0", draft=True), release("1904.29002", name="Color Tool")]
        rows = wt.notes_between(start[1:], end, entries)
        self.assertEqual([(r["tag"], r["channel"]) for r in rows],
                         [("v1.9.9.0", "prerelease"), ("v1.9.10.0", "stable"),
                          ("v1.10.2", "prerelease"), (end, "stable")])
        self.assertEqual(rows[-1]["body"], entries[0]["body"])
        self.assertEqual(rows[-1]["url"], f"{wt.RELEASES}/tag/{end}")

    def test_requires_two_ordered_published_endpoints(self):
        a, b = "v1.2.3.4", "v1.2.4.0"
        for start, end in [(b, a), (a, a), ("latest", b), (a, "v1.2.5.0"), ("v1.2.2.0", b)]:
            with self.subTest(start=start, end=end), self.assertRaises(ValueError):
                wt.notes_between(start, end, [release(a), release(b), release("v1.2.5.0", draft=True)])

    def test_missing_body_is_not_a_release_with_no_features(self):
        a, b = "v1.2.3.4", "v1.2.4.0"
        with self.assertRaisesRegex(ValueError, "missing release notes"):
            wt.notes_between(a, b, [release(a), release(b, body=" \n")])

    def test_failed_later_page_does_not_emit_partial_notes(self):
        def interrupted():
            yield release("v1.2.3.4")
            yield release("v1.2.4.0")
            raise URLError("offline")

        with patch.object(wt, "fetch_releases", interrupted), redirect_stdout(io.StringIO()) as out, \
             redirect_stderr(io.StringIO()) as err:
            self.assertNotEqual(wt.main(["v1.2.3.4", "v1.2.4.0"]), 0)
        self.assertEqual(out.getvalue(), "")
        self.assertIn("offline", err.getvalue())
