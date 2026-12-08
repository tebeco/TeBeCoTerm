import io
import json
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest.mock import patch
from urllib.error import URLError

from scripts import wt_release_notes as wt


def release(tag, **fields):
    return {"tag_name": tag, "draft": False, "prerelease": False, "name": "Windows Terminal",
            "published_at": "2026-07-01T04:00:00Z", "body": "## Changes\n* Full note", **fields}


class ReleaseNotesTests(unittest.TestCase):
    def test_reads_the_whole_stable_interval_once_without_requiring_preview_notes(self):
        start, end = "v1.9.8.0", "v1.10.3.0"
        entries = [release(end), release("v1.10.2", prerelease=True, body=None), release("v1.9.10.0"),
                   release(start, body=None), release("v1.9.10.0"), release("v1.11.0.0"),
                   release("v1.9.9.0", name="Windows Terminal Preview"), release("v1.9.7.0"),
                   release("v1.10.0.0", name="Windows Terminal Canary", body=None),
                   release("v1.10.1.0", draft=True), release("1904.29002", name="Color Tool")]
        rows = wt.notes_between(start[1:], end, entries)
        self.assertEqual([(r["tag"], r["channel"]) for r in rows],
                         [("v1.9.10.0", "stable"), (end, "stable")])
        self.assertEqual(rows[-1]["body"], entries[0]["body"])
        self.assertEqual(rows[-1]["url"], f"{wt.RELEASES}/tag/{end}")

    def test_series_endpoints_use_the_highest_stable_build_in_each_series(self):
        start, end = "v1.24.12.0", "v1.25.10"
        entries = [release(end), release("v1.25.9.1"), release("v1.250.0.0"),
                   release("v1.25.11.0", prerelease=True), release("v1.24.13.0", name="Preview"),
                   release(start, body=None), release("v1.24.9.0"), release("v1.25.12.0", draft=True)]
        for lower, upper in [("1.24", "1.25.*"), ("v1.24.*", "v1.25")]:
            with self.subTest(lower=lower, upper=upper), \
                 patch.object(wt, "fetch_releases", return_value=iter(entries)), \
                 redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
                self.assertEqual(wt.main([lower, upper]), 0)
                self.assertEqual([row["tag"] for row in json.loads(out.getvalue())], ["v1.25.9.1", end])
                self.assertIn(f"({start}, {end}]", err.getvalue())

    def test_major_selector_is_latest_stable_at_either_endpoint(self):
        tags = ["v1.1.5.0", "v1.10.1.0", "v2.0.1.0", "v11.1.1.0"]
        entries = [release(tag) for tag in tags] + [release("v1.10.2", prerelease=True), release("v1.11.1.0", draft=True)]
        for lower, upper, first, last in [("v1.1.x", "1", tags[0], tags[1]),
                                          ("1.*", "v2.x", tags[1], tags[2])]:
            with self.subTest(lower=lower, upper=upper):
                start, end, rows = wt.resolved_notes(lower, upper, entries)
                self.assertEqual((start, end), (first, last))
                self.assertEqual(rows[-1]["tag"], end)
                self.assertNotIn(start, [r["tag"] for r in rows])

    def test_unknown_malformed_and_collapsed_series_fail(self):
        entries = [release("v1.25.9.0"), release("v1.26.1.0")]
        for lower, upper in [("1.2", "1.26"), ("1.25.9", "1.26"), ("1.*.x", "1.26"), ("3.x", "1.26"),
                             ("1.25", "1.26*"), ("1.25", "1.26.*.0"), ("1.25", "1.25.*"),
                             ("1.26.*", "1.25")]:
            with self.subTest(lower=lower, upper=upper), self.assertRaises(ValueError):
                wt.notes_between(lower, upper, entries)

    def test_preview_endpoints_and_series_without_a_stable_build_are_rejected(self):
        preview, stable = "v1.26.9.0", "v1.25.3.0"
        entries = [release(stable), release(preview, prerelease=True), release("v1.27.1.0", name="WT Beta"),
                   release("v2.0.1.0")]
        for start, end in [("1.0.0", preview), (preview, "v2"), (stable, "1.26.x"), (stable, "1.27")]:
            with self.subTest(start=start, end=end), patch.object(wt, "fetch_releases", return_value=entries), \
                 redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
                self.assertNotEqual(wt.main(["--list", start, end]), 0)
                self.assertEqual(out.getvalue(), "")
                self.assertIn("no matching published stable WT release", err.getvalue())
                self.assertIn(preview if start == preview else end, err.getvalue())

    def test_requires_two_ordered_published_endpoints(self):
        a, b = "v1.2.3.4", "v1.2.4.0"
        for start, end in [(b, a), (a, a), ("latest", b), (a, "v1.2.5.0"), ("v1.2.2.0", b)]:
            with self.subTest(start=start, end=end), self.assertRaises(ValueError):
                wt.notes_between(start, end, [release(a), release(b), release("v1.2.5.0", draft=True)])

    def test_series_floor_lists_every_stable_release_through_exact_or_wildcard_to(self):
        expected = ["v1.0.1401.0", "v1.0.1811.0", "v1.9.9.0", "v1.25.2733.0", "v1.25.3131.0"]
        entries = [release(tag) for tag in reversed(expected)] + [
            release("v0.11.1333.0"), release("v1.26.1.0"), release("v1.250.1.0"),
            release("v1.25.4000.0", draft=True), release("v1.17.1023", prerelease=True)]
        for start, end in [("v1.0.0", expected[-1]), ("1.0.0", "1.25.x"), ("v1.0.0", "v1.25.x")]:
            with self.subTest(start=start, end=end):
                rows = wt.notes_between(start, end, iter(entries))
                self.assertEqual([row["tag"] for row in rows], expected)
                self.assertTrue(all(row["channel"] == "stable" for row in rows))

    def test_list_mode_does_not_require_release_bodies(self):
        entries = [release("v1.25.3131.0", body=None), release("v1.0.1401.0"),
                   release("v1.25.4000.0", prerelease=True, body=None)]
        with patch.object(wt, "fetch_releases", return_value=entries), redirect_stdout(io.StringIO()) as out, \
             redirect_stderr(io.StringIO()):
            self.assertEqual(wt.main(["--list", "1.0.0", "1.25.x"]), 0)
        self.assertEqual(out.getvalue().splitlines(), [
            f"{tag}\t2026-07-01\tstable\t{wt.RELEASES}/tag/{tag}"
            for tag in ["v1.0.1401.0", "v1.25.3131.0"]])
        with self.assertRaisesRegex(ValueError, "missing release notes"):
            wt.notes_between("1.0.0", "1.25.x", entries)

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
