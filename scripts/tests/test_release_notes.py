import io
import json
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest.mock import patch
from urllib.error import URLError

from scripts import release_notes as notes

WT = "microsoft/terminal"
OTHER = "Example/tool-kit"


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
        rows = notes.ReleaseCatalog(WT, entries).interval(start[1:], end)[2]
        self.assertEqual([(r["tag"], r["channel"]) for r in rows],
                         [("v1.9.10.0", "stable"), (end, "stable")])
        self.assertEqual(rows[-1]["body"], entries[0]["body"])
        self.assertEqual(rows[-1]["url"], f"https://github.com/{WT}/releases/tag/{end}")

    def test_series_endpoints_use_the_highest_stable_build_in_each_series(self):
        start, end = "v1.24.12.0", "v1.25.10"
        entries = [release(end), release("v1.25.9.1"), release("v1.250.0.0"),
                   release("v1.25.11.0", prerelease=True), release("v1.24.13.0", name="Preview"),
                   release(start, body=None), release("v1.24.9.0"), release("v1.25.12.0", draft=True)]
        for lower, upper in [("1.24", "1.25.*"), ("v1.24.*", "v1.25")]:
            with self.subTest(lower=lower, upper=upper), \
                 patch.object(notes, "fetch_releases", return_value=iter(entries)), \
                 redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
                self.assertEqual(notes.main([WT, lower, upper]), 0)
                self.assertEqual([row["tag"] for row in json.loads(out.getvalue())], ["v1.25.9.1", end])
                self.assertIn(f"({start}, {end}]", err.getvalue())

    def test_major_selector_is_latest_stable_at_either_endpoint(self):
        tags = ["v1.1.5.0", "v1.10.1.0", "v2.0.1.0", "v11.1.1.0"]
        entries = [release(tag) for tag in tags] + [release("v1.10.2", prerelease=True), release("v1.11.1.0", draft=True)]
        for lower, upper, first, last in [("v1.1.x", "1", tags[0], tags[1]),
                                          ("1.*", "v2.x", tags[1], tags[2])]:
            with self.subTest(lower=lower, upper=upper):
                start, end, rows = notes.ReleaseCatalog(WT, entries).interval(lower, upper)
                self.assertEqual((start, end), (first, last))
                self.assertEqual(rows[-1]["tag"], end)
                self.assertNotIn(start, [r["tag"] for r in rows])

    def test_unknown_malformed_and_collapsed_series_fail(self):
        entries = [release("v1.25.9.0"), release("v1.26.1.0")]
        for lower, upper in [("1.2", "1.26"), ("1.25.9", "1.26"), ("1.*.x", "1.26"), ("3.x", "1.26"),
                             ("1.25", "1.26*"), ("1.25", "1.26.*.0"), ("1.25", "1.25.*"),
                             ("1.26.*", "1.25")]:
            with self.subTest(lower=lower, upper=upper), self.assertRaises(ValueError):
                notes.ReleaseCatalog(WT, entries).interval(lower, upper)

    def test_preview_endpoints_and_series_without_a_stable_build_are_rejected(self):
        preview, stable = "v1.26.9.0", "v1.25.3.0"
        entries = [release(stable), release(preview, prerelease=True), release("v1.27.1.0", name="WT Beta"),
                   release("v2.0.1.0")]
        for start, end in [("1.0.0", preview), (preview, "v2"), (stable, "1.26.x"), (stable, "1.27")]:
            with self.subTest(start=start, end=end), patch.object(notes, "fetch_releases", return_value=entries), \
                 redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
                self.assertNotEqual(notes.main([WT, "--list", start, end]), 0)
                self.assertEqual(out.getvalue(), "")
                self.assertIn("no matching published stable release", err.getvalue())
                self.assertIn(preview if start == preview else end, err.getvalue())

    def test_requires_two_ordered_published_endpoints(self):
        a, b = "v1.2.3.4", "v1.2.4.0"
        for start, end in [(b, a), (a, a), ("latest", b), (a, "v1.2.5.0"), ("v1.2.2.0", b)]:
            with self.subTest(start=start, end=end), self.assertRaises(ValueError):
                notes.ReleaseCatalog(WT, [release(a), release(b), release("v1.2.5.0", draft=True)]).interval(start, end)

    def test_series_floor_lists_every_stable_release_through_exact_or_wildcard_to(self):
        expected = ["v1.0.1401.0", "v1.0.1811.0", "v1.9.9.0", "v1.25.2733.0", "v1.25.3131.0"]
        entries = [release(tag) for tag in reversed(expected)] + [
            release("v0.11.1333.0"), release("v1.26.1.0"), release("v1.250.1.0"),
            release("v1.25.4000.0", draft=True), release("v1.17.1023", prerelease=True)]
        for start, end in [("v1.0.0", expected[-1]), ("1.0.0", "1.25.x"), ("v1.0.0", "v1.25.x")]:
            with self.subTest(start=start, end=end):
                rows = notes.ReleaseCatalog(WT, iter(entries)).interval(start, end)[2]
                self.assertEqual([row["tag"] for row in rows], expected)
                self.assertTrue(all(row["channel"] == "stable" for row in rows))

    def test_list_mode_does_not_require_release_bodies(self):
        entries = [release("v1.25.3131.0", body=None), release("v1.0.1401.0"),
                   release("v1.25.4000.0", prerelease=True, body=None)]
        with patch.object(notes, "fetch_releases", return_value=entries), redirect_stdout(io.StringIO()) as out, \
             redirect_stderr(io.StringIO()):
            self.assertEqual(notes.main([WT, "--list", "1.0.0", "1.25.x"]), 0)
        self.assertEqual(out.getvalue().splitlines(), [
            f"{tag}\t2026-07-01\tstable\thttps://github.com/{WT}/releases/tag/{tag}"
            for tag in ["v1.0.1401.0", "v1.25.3131.0"]])

    def test_missing_body_is_not_a_release_with_no_features(self):
        a, b = "v1.2.3.4", "v1.2.4.0"
        for body in (None, " \n"):
            with self.subTest(body=body), patch.object(notes, "fetch_releases", return_value=[release(a), release(b, body=body)]), \
                 redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
                self.assertNotEqual(notes.main([WT, a, b]), 0)
                self.assertEqual(out.getvalue(), "")
                self.assertIn("missing release notes", err.getvalue())

    def test_failed_later_page_does_not_emit_partial_notes(self):
        def interrupted(repo):
            yield release("v1.2.3.4")
            yield release("v1.2.4.0")
            raise URLError("offline")

        with patch.object(notes, "fetch_releases", interrupted), redirect_stdout(io.StringIO()) as out, \
             redirect_stderr(io.StringIO()) as err:
            self.assertNotEqual(notes.main([WT, "v1.2.3.4", "v1.2.4.0"]), 0)
        self.assertEqual(out.getvalue(), "")
        self.assertIn("offline", err.getvalue())

    def test_other_repository_uses_its_own_api_on_every_page_and_its_actual_tags_in_links(self):
        def page(entries, link=''):
            body = io.BytesIO(json.dumps(entries).encode())
            body.headers = {'Link': link}
            return body

        pages = [page([release('1.10.0'), release('1.11.0-beta.1')], '<next>; rel="next"'),
                 page([release('1.9.0'), release('v1.8.0'), release('1.12.0', draft=True)])]
        with patch('scripts.github_releases.urlopen', side_effect=pages) as fetch, redirect_stdout(io.StringIO()) as out, \
             redirect_stderr(io.StringIO()) as err:
            self.assertEqual(notes.main([OTHER, 'v1.8.0', '1.x']), 0, err.getvalue())
        rows = json.loads(out.getvalue())
        self.assertIn(f'{OTHER} range (FROM, TO]: (v1.8.0, 1.10.0]', err.getvalue())
        self.assertEqual([(r['tag'], r['url'], r['body']) for r in rows],
                         [(t, f'https://github.com/{OTHER}/releases/tag/{t}', '## Changes\n* Full note')
                          for t in ('1.9.0', '1.10.0')])
        self.assertEqual([call.args[0].full_url for call in fetch.call_args_list],
                         [f'https://api.github.com/repos/{OTHER}/releases?per_page=100&page={i}' for i in [1, 2]])

    def test_named_tags_use_publication_order_and_exact_bounds(self):
        entries = [release('release/summer', published_at='2026-07-01T04:00:00Z'),
                   release('release/winter', published_at='2026-01-01T04:00:00Z'),
                   release('1.0.0', published_at='2026-04-01T04:00:00Z'), release('nightly', prerelease=True)]
        catalog = notes.ReleaseCatalog(OTHER, entries)
        self.assertEqual([r['tag'] for r in catalog.interval('release/winter', 'release/summer')[2]],
                         ['1.0.0', 'release/summer'])
        with self.assertRaisesRegex(ValueError, 'exact tag'):
            catalog.interval('release/winter', '1.x')
        with patch.object(notes, 'fetch_releases', return_value=entries) as fetch, redirect_stdout(io.StringIO()) as out:
            self.assertEqual(notes.main([OTHER, '--list']), 0)
        fetch.assert_called_once_with(OTHER)
        self.assertEqual(out.getvalue().splitlines(), [
            f'release/winter\t2026-01-01\tstable\thttps://github.com/{OTHER}/releases/tag/release%2Fwinter',
            f'1.0.0\t2026-04-01\tstable\thttps://github.com/{OTHER}/releases/tag/1.0.0',
            f'release/summer\t2026-07-01\tstable\thttps://github.com/{OTHER}/releases/tag/release%2Fsummer'])

    def test_invalid_repo_or_arguments_do_not_fetch_or_default_to_wt(self):
        for args in [[], ['--list'], ['https://github.com/acme/tool', '--list'], ['acme/..', '--list'],
                     ['acme', '--list'], ['1.0.0', '1.x'], ['a/b/c', '--list'], [OTHER, '1.1.1', '--list'],
                     [OTHER, '--create-backlog'], [OTHER, '--li']]:
            with self.subTest(args=args), patch.object(notes, 'fetch_releases') as fetch, \
                 self.assertRaises(SystemExit), redirect_stderr(io.StringIO()):
                notes.main(args)
            fetch.assert_not_called()

    def test_numeric_floor_cannot_stand_in_for_an_excluded_prerelease(self):
        catalog = notes.ReleaseCatalog(OTHER, [release('v1.0.0', prerelease=True), release('1.0.1')])
        for lower in ('v1.0.0', '1.0.0'):
            with self.subTest(lower=lower), self.assertRaisesRegex(ValueError, 'no matching published stable release'):
                catalog.interval(lower, '1.0.1')

    def test_equal_numeric_tags_keep_the_full_inventory_and_the_selected_upper_bound(self):
        catalog = notes.ReleaseCatalog(OTHER, [release(tag) for tag in ('1.2.0', 'v1.2.0', '1.2.0.0')])
        start, end, rows = catalog.interval('1.0.0', '1.2.0')
        self.assertEqual((start, end), ('1.0.0', '1.2.0'))
        self.assertEqual(rows[-1]['tag'], end)
        self.assertCountEqual([row['tag'] for row in rows], ['1.2.0', 'v1.2.0', '1.2.0.0'])
