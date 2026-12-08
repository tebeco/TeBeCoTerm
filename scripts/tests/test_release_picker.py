import io
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest.mock import Mock, patch

from scripts import release_picker as picker

WT = "microsoft/terminal"


def release(tag, **fields):
    return {"tag_name": tag, "draft": False, "prerelease": False,
            "published_at": "2026-07-01T04:00:00Z", **fields}


def screen(*keys):
    window = Mock()
    window.getmaxyx.return_value = (5, 80)  # Only two visible rows; exercise scrolling.
    window.getch.side_effect = keys
    return window


class PickerTests(unittest.TestCase):
    def setUp(self):
        self.releases = [release("v1.20.8.0"), release("v2.3.120.0"),
                         release("v2.3.20"), release("v10.0.0.0"),
                         release("v3.20.0.0", draft=True), release("v2.3.20"),
                         release("v2.3.201", prerelease=True), release("v4.20.0.0", name="WT Preview"),
                         release("1904.29002", name="Color Tool")]
        self.catalog = picker.ReleaseCatalog(WT, self.releases)
        self.rows = self.catalog.rows[::-1]

    def test_noninteractive_list_searches_for_literal_text_anywhere_in_tags(self):
        with patch.object(picker, "fetch_releases", return_value=self.releases), \
             patch.object(picker.curses, "wrapper") as tui, redirect_stdout(io.StringIO()) as out:
            self.assertEqual(picker.main([WT, "--list", ".20"]), 0)
        self.assertEqual([line.split()[:2] for line in out.getvalue().splitlines()],
                         [["v2.3.20", "stable"], ["v1.20.8.0", "stable"]])
        tui.assert_not_called()

    def test_series_filters_match_components_and_offer_the_newest_first(self):
        entries = [release(tag) for tag in ("v1.25.9.0", "v1.250.1.0", "v11.25.50.0", "v1.25.10.0", "v1.25.10")]
        rows = picker.ReleaseCatalog(WT, entries).rows[::-1]
        for query in ("1.25", "v1.25.*"):
            with self.subTest(query=query):
                self.assertEqual([r["tag"] for r in picker.matching(rows, query)],
                                 ["v1.25.10.0", "v1.25.10", "v1.25.9.0"])
                self.assertEqual(picker.choose(screen(*map(ord, query), 10), "Select", rows), "v1.25.10.0")

    def test_major_filter_matches_a_whole_component_not_a_substring(self):
        tags = ["v1.1.10.0", "v1.10.2.0", "v10.1.1.0", "v11.0.0.0"]
        rows = picker.ReleaseCatalog(WT, [release(tag) for tag in tags]).rows[::-1]
        for query in ("1", "1.*", "1.x", "v1", "v1.*", "v1.x"):
            with self.subTest(query=query):
                self.assertEqual([r["tag"] for r in picker.matching(rows, query)], [tags[1], tags[0]])
                self.assertEqual(picker.choose(screen(*map(ord, query), 10), "Select", rows), tags[1])

    def test_filter_backspace_and_arrows_select_both_endpoints(self):
        # Enter on zero matches does not choose anything; Backspace restores both candidates.
        keys = [*map(ord, ".20x"), 10, 127, picker.curses.KEY_DOWN, 10, *map(ord, ".20"), 10]
        self.assertEqual(picker.pick_range(screen(*keys), self.catalog), ("v1.20.8.0", "v2.3.20"))

    def test_scrolling_and_moving_back_up(self):
        down = picker.curses.KEY_DOWN
        window = screen(down, down, down, picker.curses.KEY_UP, 10)
        self.assertEqual(picker.choose(window, "Select", self.rows), "v2.3.20")

    def test_only_strictly_newer_versions_can_be_selected_as_to(self):
        catalog = picker.ReleaseCatalog(WT, self.releases + [release("v2.3.20.0")])
        with patch.object(picker, "choose", side_effect=["v2.3.20", "v10.0.0.0"]) as choose:
            picker.pick_range(None, catalog)
        self.assertNotIn("v10.0.0.0", [r["tag"] for r in choose.call_args_list[0].args[2]])
        self.assertEqual([r["tag"] for r in choose.call_args_list[1].args[2]],
                         ["v10.0.0.0", "v2.3.120.0"])

    def test_cancel_at_either_prompt_and_insufficient_catalog(self):
        for keys in [(27,), (10, 27)]:
            self.assertIsNone(picker.pick_range(screen(*keys), self.catalog))
        for entries in [[], self.releases[:1]]:
            with self.assertRaisesRegex(ValueError, "two distinct"):
                picker.pick_range(screen(), picker.ReleaseCatalog(WT, entries))

    def test_no_terminal_fails_without_fetching_or_printing_a_selection(self):
        with patch('sys.stdin', io.StringIO()), patch.object(picker, "fetch_releases") as fetch, \
             redirect_stdout(io.StringIO()) as out, redirect_stderr(io.StringIO()) as err:
            self.assertNotEqual(picker.main([WT]), 0)
        fetch.assert_not_called()
        self.assertEqual(out.getvalue(), "")
        self.assertIn("--list", err.getvalue())

    def test_bare_repository_picker_emits_repo_first_read_only_invocations(self):
        repo = 'Example/Another'
        entries = [release('spring', published_at='2026-04-01T00:00:00Z'), release('fall')]
        with patch('sys.stdin.isatty', return_value=True), redirect_stdout(io.StringIO()) as out, \
             patch.object(out, 'isatty', return_value=True), redirect_stderr(io.StringIO()), \
             patch.object(picker, 'fetch_releases', return_value=entries) as fetch, \
             patch.object(picker.curses, 'wrapper', side_effect=lambda fn, cat: fn(screen(10, 10), cat)):
            self.assertEqual(picker.main([repo]), 0)
        fetch.assert_called_once_with(repo)
        self.assertEqual(out.getvalue().splitlines(), [f'Codex:       $release-plan {repo} spring fall',
                                                       f'Claude Code: /release plan {repo} spring fall'])
