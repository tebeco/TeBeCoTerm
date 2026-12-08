import io
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import call, patch

from scripts import github_status as widget


URL = f"https://github.com/{widget.REPO}"
NOW = "2026-02-01T10:01:25Z"
CREATED = "2026-02-01T10:00:00Z"
STARTED = "2026-02-01T10:00:10Z"
HEAD, MERGE = "a" * 40, "b" * 40


def refs(*nodes):
    return {"totalCount": len(nodes), "nodes": list(nodes)}


def issue(*prs):
    return {"__typename": "Issue", "number": 3, "url": URL + "/issues/3", "state": "OPEN",
            "title": "Resize panes", "assignees": refs({"login": "worker"}),
            "closedByPullRequestsReferences": refs(*prs)}


def pr(**changes):
    repo = {"nameWithOwner": widget.REPO}
    return {"__typename": "PullRequest", "number": 13, "url": URL + "/pull/13", "state": "OPEN",
            "isDraft": True, "title": "Fix sizing", "headRefName": "fix/issue-3-receipt", "baseRefName": "main",
            "repository": repo, "headRepository": repo, "headRefOid": HEAD, "mergeCommit": {"oid": MERGE},
            "reviewDecision": "REVIEW_REQUIRED", "mergeStateStatus": "BLOCKED", "autoMergeRequest": {"enabledAt": NOW},
            "closingIssuesReferences": refs(issue()), **changes}


def job(**changes):
    return {"name": "macOS build and test", "html_url": URL + "/actions/runs/50/job/27", "status": "completed",
            "conclusion": "failure", "created_at": CREATED, "started_at": STARTED,
            "completed_at": "2026-02-01T10:00:40Z", **changes}


def run(**changes):
    return {"name": "CI", "run_number": 4, "id": 50, "run_attempt": 2, "html_url": URL + "/actions/runs/50",
            "status": "completed", "conclusion": "success", "head_repository": {"full_name": widget.REPO},
            "pull_requests": [], **changes}


def release(tag="v1.2.3", sha=MERGE, **changes):
    archive = f"TeBeCoTerm-{tag}-macOS-arm64.zip"
    return {"tagName": tag, "url": URL + "/releases/tag/" + tag, "isDraft": False, "publishedAt": NOW,
            "tagCommit": {"oid": sha}, "releaseAssets": refs({"name": archive}, {"name": archive + ".sha256"}),
            **changes}


class GitHubStatusTests(unittest.TestCase):
    def test_selects_linked_work_in_both_directions(self):
        for target in [issue(pr()), pr()]:
            with self.subTest(target=target["__typename"]):
                work, selected = widget.work_rows(target)
                self.assertEqual(selected["number"], 13)
                self.assertIn(widget.Row("PR #13", "Fix sizing", URL + "/pull/13", "draft"), work)
                self.assertIn(widget.Row("Issue #3", "Resize panes · @worker", URL + "/issues/3", "open issue"), work)
                self.assertIn(widget.Row("Review", "review required"), work)
                self.assertIn(widget.Row("Merge", "blocked · auto-merge enabled"), work)

    def test_no_pr_ambiguous_pr_or_external_pr_never_uses_unrelated_build(self):
        for target in [issue(), issue(pr(), pr(number=14)), issue(pr(repository={"nameWithOwner": "other/repo"}))]:
            with patch.object(widget, "graphql", return_value={"issueOrPullRequest": target, "latestRelease": None}), \
                 patch.object(widget, "actions") as actions:
                sections, errors = widget.snapshot(3, NOW)
                self.assertEqual([title for title, _ in sections], ["Work", "Repository"])
                self.assertEqual(errors, [])
                actions.assert_not_called()
        self.assertIn("No linked fixing PR", str(widget.work_rows(issue())[0]))
        self.assertIn("Select a PR", str(widget.work_rows(issue(pr(), pr(number=14)))[0]))

    def test_job_clock_uses_only_applicable_timestamps(self):
        for fields, expected in [({}, "failure · Queue 10s · Build 30s"),
                                 ({"status": "queued", "conclusion": None}, "queued · Queue 1m 25s · Build —"),
                                 ({"status": "in_progress", "conclusion": None}, "in progress · Queue 10s · Build 1m 15s"),
                                 ({"conclusion": "skipped"}, "skipped · Queue — · Build —"),
                                 ({"conclusion": "cancelled", "started_at": None}, "cancelled · Queue — · Build —"),
                                 ({"started_at": "0001-01-01T00:00:00Z"}, "failure · Queue — · Build —"),
                                 ({"completed_at": None}, "failure · Queue 10s · Build —")]:
            with self.subTest(fields=fields):
                row = widget.job_row(job(**fields), NOW)
                self.assertEqual((row.status, row.value), tuple(expected.split(" · ", 1)))

    def test_ci_is_head_scoped_and_uses_jobs_from_selected_attempt(self):
        runs = [run(id=78, pull_requests=[{"number": 14}]), run(id=79, head_repository={"full_name": "fork/repo"}),
                run()]
        with patch.object(widget, "actions", side_effect=[{"workflow_runs": runs}, {"jobs": [job()]}]) as api:
            rows = widget.pr_action_rows(pr(), NOW, [])
        self.assertEqual(api.call_args_list, [call("runs", head_sha=HEAD,
                                                   branch="fix/issue-3-receipt", per_page=100),
                                              call("runs/50/attempts/2/jobs", per_page=100)])
        self.assertIn("attempt 2", rows[0].label)
        self.assertIn("Build 30s", rows[1].value)

    def test_queue_before_first_job_exists_does_not_count_time_since_original_run_on_retry(self):
        with patch.object(widget, "actions", return_value={"jobs": []}):
            for attempt, expected in [(1, "Not reported yet · Queue 1m 25s"), (2, "Not reported yet")]:
                rows = widget.run_rows(run(run_attempt=attempt, status="queued", conclusion=None, created_at=CREATED), NOW)
                self.assertEqual(rows[1].value, expected)

    def test_package_shows_published_assets_on_merge_commit_not_unrelated_latest(self):
        tagged = run(name="Release", head_branch="v1.2.3")
        with patch.object(widget, "actions", side_effect=[{"workflow_runs": [tagged]}, {"jobs": []}]) as api, \
             patch.object(widget, "graphql", return_value={"release": release()}) as fetch:
            rows = widget.package_rows(pr(state="MERGED"), release("v2.0.0", sha="unrelated"), NOW)
        api.assert_any_call("workflows/release.yml/runs", event="push", head_sha=MERGE, per_page=100)
        fetch.assert_called_once_with(widget.BY_TAG, "-f", "tag=v1.2.3")
        self.assertIn("v1.2.3 · arm64 ZIP + SHA-256", rows[-1].value)
        self.assertNotIn("v2.0.0", str(rows))

    def test_draft_tag_missing_assets_and_unrelated_commit_do_not_imply_packaging(self):
        no_checksum = release()
        no_checksum["releaseAssets"]["nodes"].pop()
        for candidate in [None, release(isDraft=True), release(publishedAt=None), no_checksum, release("nightly")]:
            with self.subTest(candidate=candidate):
                self.assertNotIn("arm64 ZIP + SHA-256", widget.publication(candidate)[0])
        with patch.object(widget, "actions", return_value={"workflow_runs": []}) as api:
            rows = widget.package_rows(pr(), release(), NOW)
            api.assert_called_once_with("workflows/release.yml/runs", event="push", head_sha=HEAD, per_page=100)
            self.assertNotIn("v1.2.3", str(rows))

    def test_later_release_only_includes_the_pr_if_its_tag_contains_the_merge(self):
        for status, expected in [("ahead", "Yes"), ("behind", "No"), ("diverged", "No")]:
            with self.subTest(status=status), patch.object(widget, "graphql", return_value={
                    "issueOrPullRequest": pr(state="MERGED"), "latestRelease": release(sha=HEAD)}), \
                 patch.object(widget, "actions", return_value={"workflow_runs": []}), \
                 patch.object(widget, "api", return_value={"status": status}) as compare:
                sections, errors = widget.snapshot(13, NOW)
                compare.assert_called_once_with(f"repos/{widget.REPO}/compare/{MERGE}...{HEAD}?per_page=1")
                self.assertIn(widget.Row("v1.2.3 includes PR #13?", expected), dict(sections)["Repository"])
                self.assertEqual(errors, [])

    def test_partial_read_failure_is_not_an_empty_queue(self):
        with patch.object(widget, "graphql", return_value={"issueOrPullRequest": pr(), "latestRelease": release()}), \
             patch.object(widget, "actions", side_effect=[widget.ReadError("rate limited"), {"workflow_runs": []}]):
            sections, errors = widget.snapshot(13, NOW)
        self.assertEqual(errors, ["rate limited"])
        self.assertEqual(dict(sections)["GitHub Actions"], [widget.Row("Unavailable", "rate limited")])
        self.assertIn("PR #13", str(dict(sections)["Work"]))
        self.assertIn("v1.2.3", str(dict(sections)["Repository"]))

    def test_markup_is_escaped_and_only_github_sources_are_shown(self):
        text = widget.render(3, NOW, [("Work", [widget.Row("</dt>", "<img src=x>", "javascript:alert(1)")])])
        self.assertIn("&lt;img src=x&gt;", text)
        self.assertIn("&lt;/dt&gt;", text)
        self.assertNotIn("javascript:", text)
        self.assertNotIn("http-equiv", text)

    def test_board_and_card_render_labeled_states_with_the_same_local_theme(self):
        merged = pr(state="MERGED")
        with patch.object(widget, "actions", return_value={"jobs": [job(), job(status="queued", conclusion=None)]}):
            checks = widget.run_rows(run(), NOW)
        work, _ = widget.work_rows(merged)
        card = widget.render(13, NOW, [("Work", work), ("Actions", checks)])
        board = widget.render(None, NOW, widget.Board([issue(merged)], refs(), {merged["url"]: checks}, None))
        self.assertIn('<span class="badge done">PR #13 · merged</span>', board)
        for page in [board, card]:
            for tone, label in [("done", "merged"), ("success", "success"), ("danger", "failure"), ("attention", "queued")]:
                self.assertIn(f'<span class="badge {tone}">{label}</span>', page)
            self.assertIn("Queue 10s · Build 30s", page)
            self.assertIn("@media (prefers-color-scheme: dark)", page)
            self.assertNotIn('rel="stylesheet"', page)  # FreeHand previews need no stylesheet request.

    def test_only_explicit_states_are_badges_and_unknown_states_are_neutral_text(self):
        for value in ("success", "merged", "failure"):
            self.assertNotIn('class="badge', widget.display(widget.Row("Title", value)))
        self.assertIn('<span class="badge neutral">draft</span>', widget.display(widget.pr_row(pr())))
        for state in ("cancelled", "skipped", "<unexpected>"):
            markup = widget.display(widget.Row("Run", "", status=state))
            self.assertIn('class="badge neutral"', markup)
            self.assertNotIn("<unexpected>", markup)
        self.assertIn("&lt;unexpected&gt;", markup)

    def test_watch_error_writes_private_session_card_and_stops(self):
        with TemporaryDirectory() as session, patch.dict("os.environ", FREEHAND_SESSION=session), \
             patch.object(widget, "snapshot", side_effect=widget.ReadError("auth required")), \
             patch.object(widget.time, "sleep") as sleep, redirect_stdout(io.StringIO()) as out, \
             redirect_stderr(io.StringIO()) as err:
            self.assertEqual(widget.main(["3", "--watch"]), 1)
            path = Path(out.getvalue().strip())
            self.assertEqual(path, Path(session) / "github-status" / "3.html")
            self.assertIn("Unavailable", path.read_text())
            self.assertIn("auth required", err.getvalue())
            self.assertNotIn("http-equiv", path.read_text())
            sleep.assert_not_called()

    def test_watch_stop_freezes_the_card_without_another_github_read(self):
        with TemporaryDirectory() as folder, redirect_stdout(io.StringIO()):
            path = Path(folder) / "status.html"
            def stop(seconds):
                self.assertEqual(seconds, 60)
                self.assertIn('http-equiv="refresh"', path.read_text())
                path.with_suffix(".stop").touch()
            with patch.object(widget.time, "sleep", side_effect=stop), \
                 patch.object(widget, "snapshot", return_value=([], [])) as fetch:
                self.assertEqual(widget.main(["3", "--watch", "--output", str(path)]), 0)
                self.assertEqual(fetch.call_count, 1)
            self.assertNotIn('http-equiv="refresh"', path.read_text())


class IssueBoardTests(unittest.TestCase):
    def page(self, opened=(), closed=(), *, after=None):
        return {"open": {"nodes": list(opened), "pageInfo": {"hasNextPage": bool(after), "endCursor": after}},
                "recent": refs(*closed), "latestRelease": None}

    def test_default_board_pages_open_issues_and_expands_every_linked_pr(self):
        other = pr(number=14, url=URL + "/pull/14", title="Second PR", state="MERGED")
        foreign = pr(number=13, url="https://github.com/other/repo/pull/13", repository={"nameWithOwner": "other/repo"})
        unlinked = dict(issue(), number=5, title="<unfinished>")
        shared = dict(issue(pr(), foreign), number=2)
        first = self.page([unlinked], [shared], after="next")
        second = self.page([issue(pr(), other)])
        with TemporaryDirectory() as session, patch.dict("os.environ", FREEHAND_SESSION=session), \
             patch.object(widget, "graphql", side_effect=[first, second]) as query, \
             patch.object(widget, "pr_action_rows", side_effect=lambda p, n, e: [widget.Row(
                 "Actions", f"result for PR {p['number']}")]) as runs, redirect_stdout(io.StringIO()) as out:
            self.assertEqual(widget.main([]), 0)
            path = Path(out.getvalue().strip())
            self.assertEqual(path, Path(session) / "github-status" / "board.html")
            html = path.read_text()
        self.assertEqual(query.call_args_list, [call(widget.BOARD_PAGE, "-F", "first=true"),
                                               call(widget.BOARD_PAGE, "-F", "first=false", "-f", "after=next")])
        self.assertEqual([c.args[0]["url"] for c in runs.call_args_list], [URL + "/pull/13", URL + "/pull/14"])
        self.assertIn("Open issues (2)", html)
        self.assertIn("Recently closed (1 of 1)", html)
        active, unlinked = html.split('<details class="issue" id="issue-3">')[1].split('id="issue-5"')
        self.assertIn('PR #13 · draft', active.split('</summary>')[0])
        self.assertIn('PR #14 · merged', active.split('</summary>')[0])
        self.assertIn('result for PR 13', active)
        self.assertIn('result for PR 14', active)
        self.assertIn('No linked PR', unlinked.split('</summary>')[0])
        self.assertIn('&lt;unfinished&gt;', unlinked)
        self.assertIn('another repository', html)

    def test_multiple_workflows_keep_run_and_job_states_separate_on_partial_failure(self):
        runs = [run(name="Lint", id=100), run(name="Build", id=101, status="in_progress", conclusion=None),
                run(name="Checks", id=102, status="queued", conclusion=None)]
        with patch.object(widget, "actions", side_effect=[{"workflow_runs": runs}, widget.ReadError("forbidden"),
                                                          {"jobs": [job(status="in_progress", conclusion=None)]},
                                                          {"jobs": []}]):
            errors = []
            rows = widget.pr_action_rows(pr(), NOW, errors)
        self.assertEqual(errors, ["Lint #4: forbidden"])
        self.assertEqual([(row.status, row.value) for row in rows], [
            ("success", ""), ("", "forbidden"), ("in progress", ""),
            ("in progress", "Queue 10s · Build 1m 15s"), ("queued", ""), ("", "Not reported yet"),
        ])

    def test_no_runs_unavailable_and_empty_board_are_distinct(self):
        with patch.object(widget, "actions", return_value={"workflow_runs": []}):
            self.assertIn("No matching runs", widget.pr_action_rows(pr(), NOW, [])[0].value)
        with patch.object(widget, "graphql", return_value=self.page([issue(pr())])), \
             patch.object(widget, "actions", side_effect=widget.ReadError("rate limit")):
            board, errors = widget.snapshot(None, NOW)
        self.assertEqual(errors, ["PR #13: rate limit"])
        html = widget.render(None, NOW, board)
        self.assertIn("Actions unavailable", html)
        self.assertNotIn("No matching runs", html)
        with patch.object(widget, "graphql", return_value=self.page()), patch.object(widget, "actions") as reads:
            board, errors = widget.snapshot(None, NOW)
            self.assertEqual(errors, [])
            reads.assert_not_called()
        self.assertIn("No open issues.", widget.render(None, NOW, board))
        self.assertIn("No closed issues.", widget.render(None, NOW, board))
