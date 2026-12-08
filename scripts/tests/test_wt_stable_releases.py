import io
import json
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest.mock import patch
from urllib.error import URLError

from scripts import wt_stable_releases as wt


def release(tag, name="Windows Terminal", **flags):
    return dict({"tag_name": tag, "name": name, "published_at": "2026-07-01T04:00:00Z",
                 "draft": False, "prerelease": False}, **flags)


class WTReleasesTests(unittest.TestCase):
    def test_baseline_is_the_upstream_windows_terminal_tag(self):
        notice = f"SwiftTerm v1.99.5\nTag: {wt.RELEASES}/tag/v1.9.9.0\n"
        self.assertEqual(wt.pinned_tag(notice), "v1.9.9.0")
        for invalid in ["SwiftTerm v1.99.5", notice + notice]:
            with self.assertRaises(ValueError):
                wt.pinned_tag(invalid)

    def test_stable_versions_only_and_in_numeric_order(self):
        pin = "v1.9.9.0"
        releases = [release(pin), release("v1.9.8.0"), release("v1.9.10.0"),
                    release("v1.10.1.0"), release("v1.10.1.0"),
                    release("v1.11.0.1", draft=True), release("v1.12.0.0", prerelease=True),
                    release("v1.13.0.0", "Windows Terminal Preview"),
                    release("v1.14.0.0", "Windows Terminal Canary"), release("v2.0.0.0-rc1")]
        rows = [line for line in wt.report(pin, releases).splitlines() if line.startswith("- ")]
        self.assertEqual(rows, [f"- {tag} (2026-07-01)  {wt.RELEASES}/tag/{tag}"
                                for tag in ["v1.10.1.0", "v1.9.10.0"]])

    def test_series_lookup_returns_the_highest_matching_stable_tag(self):
        latest = "v1.25.10.12"
        older = "v1.25.9.0"
        entries = [release(older), release("v1.250.99.0"), release(latest), release("v1.25.10.9"),
                   release("v1.25.99.0", draft=True), release("v1.25.30.0", prerelease=True),
                   release("v1.25.40.0", "Windows Terminal Preview")]
        for selector, expected in [("1.25", latest), ("1.25.*", latest), ("v1.25", latest),
                                   ("v1.25.*", latest), (older[1:], older)]:
            with self.subTest(selector=selector), patch.object(wt, "fetch_releases", return_value=entries), \
                 redirect_stdout(io.StringIO()) as out:
                self.assertEqual(wt.main([selector]), 0)
                self.assertEqual(out.getvalue().strip(),
                                 f"- {expected} (2026-07-01)  {wt.RELEASES}/tag/{expected}")

    def test_all_major_and_minor_aliases_select_the_latest_stable_in_that_series(self):
        entries = [release(tag) for tag in ["v10.1.1.0", "v1.9.50.0", "v1.10.2.0", "v1.1.9.0", "v1.1.12.0"]]
        entries += [release("v1.11.1.0", prerelease=True), release("v1.1.20.0", draft=True)]
        for selectors, expected in [(("1", "1.*", "1.x", "v1", "v1.*", "v1.x"), "v1.10.2.0"),
                                    (("1.1", "1.1.*", "1.1.x", "v1.1", "v1.1.*", "v1.1.x"), "v1.1.12.0")]:
            for selector in selectors:
                with self.subTest(selector=selector), patch.object(wt, "fetch_releases", return_value=entries), \
                     redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()):
                    self.assertEqual(wt.main([selector]), 0)
                    self.assertEqual(out.getvalue().split()[1], expected)

    def test_no_matching_stable_release_is_an_error(self):
        with patch.object(wt, "fetch_releases", return_value=[release("v1.25.99.0", prerelease=True)]), \
             redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
            self.assertNotEqual(wt.main(["1.25.*"]), 0)
        self.assertEqual(out.getvalue(), "")
        self.assertIn("1.25.*", err.getvalue())

    def test_no_updates_is_distinct_from_an_invalid_pin(self):
        pin = "v1.2.3.4"
        self.assertIn("No newer stable", wt.report(pin, [release(pin)]))
        with self.assertRaisesRegex(ValueError, "not found"):
            wt.report(pin, [])

    def test_follows_pagination_even_after_seeing_the_pin(self):
        def page(tag, link):
            body = io.BytesIO(json.dumps([release(tag)]).encode())
            body.headers = {"Link": link}
            return body

        pin = "v1.2.0.0"
        with patch.object(wt, "urlopen", side_effect=[page(pin, '<next>; rel="next"'),
                                                      page("v1.10.0.0", "")]) as fetch:
            self.assertIn("v1.10.0.0", wt.report(pin, wt.fetch_releases()))
            self.assertEqual([call.args[0].full_url for call in fetch.call_args_list],
                             [f"{wt.API}?per_page=100&page={i}" for i in [1, 2]])

    def test_network_failure_is_not_an_empty_report(self):
        with patch.object(wt, "urlopen", side_effect=URLError("offline")), \
             redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
            self.assertNotEqual(wt.main([]), 0)
        self.assertEqual(out.getvalue(), "")
        self.assertIn("offline", err.getvalue())
