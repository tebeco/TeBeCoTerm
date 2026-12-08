"""Show the TeBeCoTerm issue board in FreeHand’s right pane, or focus on a numbered issue/PR."""

import argparse
from datetime import datetime, timezone
from html import escape
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import NamedTemporaryFile
import time
from typing import NamedTuple
from urllib.parse import urlsplit


REPO = "tebeco/TeBeCoTerm"
REPOSITORY = 'repository(owner:"tebeco", name:"TeBeCoTerm")'
ISSUE = "number title url state assignees(first:5){nodes{login}}"
PR = """number title url state isDraft reviewDecision mergeStateStatus autoMergeRequest{enabledAt}
        baseRefName headRefName headRefOid
        repository{nameWithOwner} headRepository{nameWithOwner} mergeCommit{oid}"""
RELEASE = """tagName url isDraft publishedAt tagCommit{oid} releaseAssets(first:100){nodes{name}}"""
SELECTION = f"""query($n:Int!) {{ {REPOSITORY} {{ latestRelease {{ {RELEASE} }}
  issueOrPullRequest(number:$n) {{ __typename
    ... on Issue {{ {ISSUE} closedByPullRequestsReferences(first:10, includeClosedPrs:true) {{
      totalCount nodes {{ {PR} }} }} }}
    ... on PullRequest {{ {PR} closingIssuesReferences(first:10) {{ totalCount nodes {{ {ISSUE} }} }} }}
  }} }} }}"""
BOARD_PAGE = f"""query($after:String, $first:Boolean!) {{ {REPOSITORY} {{
  latestRelease @include(if:$first) {{ {RELEASE} }}
  open: issues(states:OPEN, first:50, after:$after, orderBy:{{field:CREATED_AT, direction:DESC}}) {{
    pageInfo {{hasNextPage endCursor}} nodes {{...boardIssue}} }}
  recent: issues(states:CLOSED, first:10, orderBy:{{field:UPDATED_AT, direction:DESC}}) @include(if:$first) {{
    totalCount nodes {{...boardIssue}} }}
}} }}
fragment boardIssue on Issue {{ number title url closedByPullRequestsReferences(first:20, includeClosedPrs:true) {{
  totalCount nodes {{number title url state isDraft headRefName headRefOid repository{{nameWithOwner}}
    headRepository{{nameWithOwner}}}} }} }}"""
BY_TAG = f"query($tag:String!) {{ {REPOSITORY} {{ release(tagName:$tag) {{ {RELEASE} }} }} }}"
VERSION_TAG = re.compile(r"v[0-9]+\.[0-9]+\.[0-9]+")


class ReadError(Exception):
    pass


def api(*args):
    try:
        result = subprocess.run(["gh", "api", "--hostname", "github.com", *args], capture_output=True,
                                text=True, timeout=30, env={**os.environ, "GH_PROMPT_DISABLED": "1"})
    except subprocess.TimeoutExpired as error:
        raise ReadError("GitHub request timed out after 30 seconds") from error
    except OSError as error:
        raise ReadError(f"Cannot run gh: {error}") from error
    if result.returncode:
        raise ReadError(result.stderr.strip() or f"gh exited with status {result.returncode}")
    try:
        return json.loads(result.stdout)
    except ValueError as error:
        raise ReadError("GitHub returned invalid JSON") from error


def graphql(query, *variables):
    data = api("graphql", "-f", f"query={query}", *variables)
    if data.get("errors"):
        raise ReadError("; ".join(e["message"] for e in data["errors"]))
    return data["data"]["repository"]


def actions(path, **filters):
    fields = [arg for key, value in filters.items() for arg in ("-f", f"{key}={value}")]
    return api("--method", "GET", f"repos/{REPO}/actions/{path}", *fields)


class Row(NamedTuple):
    label: str
    value: str
    url: str = ""
    status: str = ""  # GitHub state, separate from free-form titles, timings and error messages.


def state(item):
    return (item.get("conclusion") or item["status"]).replace("_", " ").lower()


def elapsed(start, end):
    if not start or not end or start.startswith("0001-") or end.startswith("0001-"):
        return "—"
    start, end = (datetime.fromisoformat(stamp.replace("Z", "+00:00")) for stamp in (start, end))
    seconds = int((end - start).total_seconds())
    if seconds < 0:  # no usable start/end pair (e.g. a job cancelled before starting)
        return "—"
    minutes, seconds = divmod(seconds, 60)
    hours, minutes = divmod(minutes, 60)
    if hours:
        return f"{hours}h {minutes}m"
    return f"{minutes}m {seconds:02}s" if minutes else f"{seconds}s"


def job_row(job, now):
    status = job["status"]
    waiting = status in ("queued", "waiting", "pending", "requested")
    start = None if waiting or job.get("conclusion") == "skipped" else job.get("started_at")
    queue = elapsed(job.get("created_at"), now if waiting else start)
    build = elapsed(start, now if status == "in_progress" else job.get("completed_at"))
    return Row(job["name"], f"Queue {queue} · Build {build}", job["html_url"], state(job))


def run_rows(run, now, errors=None):
    attempt = run["run_attempt"]
    rows = [Row(f"{run['name']} #{run['run_number']} · attempt {attempt}", "", run["html_url"], state(run))]
    try:
        data = actions(f"runs/{run['id']}/attempts/{attempt}/jobs", per_page=100)
    except ReadError as error:
        if errors is None:
            raise
        errors.append(f"{run['name']} #{run['run_number']}: {error}")
        return rows + [Row("Jobs unavailable", str(error))]
    jobs = data["jobs"]
    rows.extend(job_row(job, now) for job in jobs)
    if data.get("total_count", 0) > len(jobs):
        rows.append(Row("Jobs", f"Showing {len(jobs)} of {data['total_count']} jobs"))
    if not jobs:
        note = "Not reported yet"
        if attempt == 1 and run["status"] == "queued":
            note += " · Queue " + elapsed(run.get("created_at"), now)
        rows.append(Row("Jobs", note))
    return rows


def pr_action_rows(pr, now, errors):
    # Across workflows (not just ci.yml); even a completed or not-yet-started run is useful here.
    data = actions("runs", head_sha=pr["headRefOid"], branch=pr["headRefName"], per_page=100)
    rows = []
    for run in data["workflow_runs"]:
        refs = run["pull_requests"]
        if refs:
            matches = any(ref["number"] == pr["number"] for ref in refs)
        else:
            # GitHub sometimes omits pull_requests (e.g. after merge). The query already pins SHA + branch;
            # also require the same head repository so an unrelated fork's build is never displayed.
            owner = (pr["headRepository"] or {}).get("nameWithOwner")
            matches = owner and owner.lower() == (run.get("head_repository") or {}).get("full_name", "").lower()
        if matches:
            rows.extend(run_rows(run, now, errors))
    if not rows:
        rows.append(Row("Actions", f"No matching runs for PR head {pr['headRefOid'][:7]}"))
    if data.get("total_count", 0) > len(data["workflow_runs"]):
        rows.append(Row("History", "Checked the 100 most recent runs on this head"))
    return rows


def packaged(release):
    if not release or release["isDraft"] or not release["publishedAt"]:
        return False
    tag = release["tagName"]
    archive = f"TeBeCoTerm-{tag}-macOS-arm64.zip"
    assets = {asset["name"] for asset in release["releaseAssets"]["nodes"]}
    return bool(VERSION_TAG.fullmatch(tag)) and {archive, archive + ".sha256"} <= assets


def publication(release):
    if not release or release["isDraft"] or not release["publishedAt"]:
        return "Not published", ""
    tag = release["tagName"]
    if not packaged(release):
        return f"{tag} · ZIP/checksum pair not found", release["url"]
    return f"{tag} · arm64 ZIP + SHA-256 · {release['publishedAt'][:10]}", release["url"]


def includes_merge(release, merge):
    # The version bump/tag often lands *after* this PR. Check ancestry, not publication time.
    tip = release["tagCommit"]["oid"]
    if tip == merge:
        return True
    comparison = api(f"repos/{REPO}/compare/{merge}...{tip}?per_page=1")
    return comparison["status"] in ("ahead", "identical")


def package_rows(pr, latest, now):
    sha = (pr["mergeCommit"] or {}).get("oid") if pr["state"] == "MERGED" else pr["headRefOid"]
    if not sha:
        return [Row("Package", "Merge commit unavailable")]
    runs = actions("workflows/release.yml/runs", event="push", head_sha=sha, per_page=100)["workflow_runs"]
    run = next((r for r in runs if VERSION_TAG.fullmatch(r["head_branch"] or "")), None)
    release = latest
    rows = []
    if run:
        tag = run["head_branch"]
        rows = [Row("Package tag", tag)] + run_rows(run, now)
        if not release or release["tagName"] != tag:
            release = graphql(BY_TAG, "-f", f"tag={tag}")["release"]
    if release and (release["tagCommit"] or {}).get("oid") == sha:
        rows.append(Row(f"Package at {sha[:7]}", *publication(release)))
    else:
        rows.append(Row(f"Package at {sha[:7]}", "No published package found for this commit"))
    return rows


def work_rows(item):
    if item["__typename"] == "Issue":
        refs = item["closedByPullRequestsReferences"]
        issues, prs = [item], refs["nodes"]
    else:
        refs = item["closingIssuesReferences"]
        issues, prs = refs["nodes"], [item]
    rows = []
    for issue in issues:
        owners = ", ".join("@" + n["login"] for n in issue["assignees"]["nodes"])
        rows.append(Row(f"Issue #{issue['number']}", issue["title"] + (f" · {owners}" if owners else ""),
                        issue["url"], issue["state"].lower() + " issue"))
    if not issues:
        rows.append(Row("Issue", "No linked closing issue"))
    for pr in prs:
        rows.append(pr_row(pr))
    if not prs:
        rows.append(Row("Pull request", "No linked fixing PR yet"))
    if refs["totalCount"] > len(refs["nodes"]):
        rows.append(Row("Linked work", f"Showing {len(refs['nodes'])} of {refs['totalCount']} links"))
    if len(prs) > 1:
        rows.append(Row("Select a PR", "Use its number to see its build and package"))
    elif prs and prs[0]["repository"]["nameWithOwner"].lower() == REPO.lower():
        pr = prs[0]
        rows.append(Row("Branch", f"{pr['headRefName']} → {pr['baseRefName']} · {pr['headRefOid'][:7]}"))
        if pr["reviewDecision"]:
            rows.append(Row("Review", pr["reviewDecision"].lower().replace("_", " ")))
        if pr["state"] == "OPEN":
            merge = pr["mergeStateStatus"].lower().replace("_", " ")
            if pr["autoMergeRequest"]:
                merge += " · auto-merge enabled"
            rows.append(Row("Merge", merge))
        return rows, pr
    elif prs:
        rows.append(Row("CI", "Linked PR belongs to another repository"))
    return rows, None


class Board(NamedTuple):
    open_issues: list
    recent: dict
    workflows: dict
    latest: dict


def issue_board(now):
    issues = {}  # Stable issue numbers also deduplicate issues that move during pagination.
    after = None
    while True:
        variables = ["-F", "first=true" if after is None else "first=false"]
        if after is not None:
            variables += ["-f", f"after={after}"]
        data = graphql(BOARD_PAGE, *variables)
        if after is None:
            recent, latest = data["recent"], data["latestRelease"]
        page = data["open"]
        issues.update((i["number"], i) for i in page["nodes"])
        if not page["pageInfo"]["hasNextPage"]:
            break
        cursor = page["pageInfo"]["endCursor"]
        if not cursor or cursor == after:
            raise ReadError("GitHub did not advance the open-issues page")
        after = cursor

    workflows, errors = {}, []
    for issue in [*issues.values(), *recent["nodes"]]:
        for pr in issue["closedByPullRequestsReferences"]["nodes"]:
            if pr["url"] in workflows:  # Multiple issues may link the same PR.
                continue
            if pr["repository"]["nameWithOwner"].lower() != REPO.lower():
                rows = [Row("Actions", "Not queried: linked PR is in another repository")]
            else:
                try:
                    rows = pr_action_rows(pr, now, errors)
                except ReadError as error:
                    errors.append(f"PR #{pr['number']}: {error}")
                    rows = [Row("Actions unavailable", str(error))]
            workflows[pr["url"]] = rows
    return Board(list(issues.values()), recent, workflows, latest), errors


def snapshot(number, now):
    if number is None:
        return issue_board(now)
    data = graphql(SELECTION, "-F", f"n={number}")
    if not data["issueOrPullRequest"]:
        raise ReadError(f"No accessible issue or PR #{number} in {REPO}")
    work, pr = work_rows(data["issueOrPullRequest"])
    sections = [("Work", work)]
    errors = []
    if pr:
        for title, fetch, args in [("GitHub Actions", pr_action_rows, (pr, now, errors)),
                                   ("Packaging", package_rows, (pr, data["latestRelease"], now))]:
            try:
                rows = fetch(*args)
            except ReadError as error:
                errors.append(str(error))
                rows = [Row("Unavailable", str(error))]
            sections.append((title, rows))
    latest = data["latestRelease"]
    repo_rows = [Row("Latest release (repo-wide)", *publication(latest))]
    if pr and pr["state"] == "MERGED" and pr["mergeCommit"] and packaged(latest) and latest["tagCommit"]:
        try:
            contains = "Yes" if includes_merge(latest, pr["mergeCommit"]["oid"]) else "No"
        except ReadError as error:
            errors.append(str(error))
            contains = f"Unavailable: {error}"
        repo_rows.append(Row(f"{latest['tagName']} includes PR #{pr['number']}?", contains))
    sections.append(("Repository", repo_rows))
    return sections, errors


STATUS_TONES = {
    "open": "success", "open issue": "success", "success": "success",
    "merged": "done", "closed issue": "done",
    "closed": "danger", "failure": "danger", "timed out": "danger", "startup failure": "danger",
    "queued": "attention", "pending": "attention", "requested": "attention", "waiting": "attention",
    "in progress": "attention", "action required": "attention",
}


def badge(status, text=None):
    # Draft, cancelled/skipped and unknown states keep their label and use the neutral palette.
    tone = STATUS_TONES.get(status, "neutral")
    return f'<span class="badge {tone}">{escape(text or status)}</span>'


def display(row):
    value = escape(row.value)
    if row.status:
        value = (badge(row.status) + " " + value).rstrip()
    addr = urlsplit(row.url)
    if addr.scheme == "https" and addr.netloc == "github.com":
        # The sandbox doesn't allow opening new windows. Reveal a source URL the reader can copy instead.
        value = f"<details><summary>{value}</summary><code>{escape(row.url)}</code></details>"
    return f"<dt>{escape(row.label)}</dt><dd>{value}</dd>"


def pr_state(pr):
    return "draft" if pr["state"] == "OPEN" and pr["isDraft"] else pr["state"].lower()


def pr_row(pr):
    return Row(f"PR #{pr['number']}", pr["title"], pr["url"], pr_state(pr))


def issue_panel(issue, workflows):
    links = issue["closedByPullRequestsReferences"]
    badges, pulls = [], []
    for pr in links["nodes"]:
        row = pr_row(pr)
        badges.append(badge(row.status, f"{row.label} · {row.status}"))
        source = display(row)
        jobs = "".join(display(row) for row in workflows[pr["url"]])
        pulls.append(f'<article><dl>{source}</dl><h4>GitHub Actions · {escape(pr["headRefOid"][:7])}</h4>'
                     f'<dl>{jobs}</dl></article>')
    if links["totalCount"] > len(badges):
        badges.append(f'<span>Showing {len(badges)} of {links["totalCount"]} linked PRs</span>')
    number = issue["number"]
    return (f'<details class="issue" id="issue-{number}"><summary><strong>#{number}</strong> {escape(issue["title"])}'
            f'<span class="links">{" ".join(badges) or "No linked PR"}</span></summary>'
            f'{"".join(pulls) or "<p>No linked pull request to show Actions for.</p>"}'
            f'<small><code>{escape(issue["url"])}</code></small></details>')


def board_html(board):
    def panels(issues, empty):
        return "".join(issue_panel(i, board.workflows) for i in issues) or f'<p>{empty}</p>'
    # Keep active work at the top without dropping unlinked issues.
    opened = sorted(board.open_issues, key=lambda i: not any(
        p["state"] == "OPEN" for p in i["closedByPullRequestsReferences"]["nodes"]))
    recent = board.recent
    return (f'<p>Select an issue to see its linked PRs and their Actions runs and jobs.</p>'
            f'<section><h2>Open issues ({len(opened)})</h2>{panels(opened, "No open issues.")}</section>'
            f'<section><h2>Recently closed ({len(recent["nodes"])} of {recent["totalCount"]})</h2>'
            f'{panels(recent["nodes"], "No closed issues.")}</section>'
            f'<section><dl>{display(Row("Latest release (repo-wide)", *publication(board.latest)))}</dl></section>')


# For a live board, reread only the local preview. Keep the person's expanded issues and keyboard focus;
# the opaque FreeHand frame has no localStorage, and it must never call GitHub with the person's credentials.
BOARD_REFRESH = """<script>
async function refreshBoard() {
  const old = document.querySelector('main');
  if (location.protocol === 'file:') { location.reload(); return; }
  try {
    const response = await fetch(location.href, {cache: 'no-store'});
    if (!response.ok) throw Error();
    const fresh = new DOMParser().parseFromString(await response.text(), 'text/html').querySelector('main');
    if (!fresh) throw Error();
    if (old.dataset.checked !== fresh.dataset.checked || old.dataset.live !== fresh.dataset.live) {
      const focused = document.activeElement?.closest('details.issue')?.id;
      for (const panel of old.querySelectorAll('.issue[open]')) {
        const next = fresh.querySelector('#' + panel.id);
        if (next) next.open = true;
      }
      old.replaceWith(fresh);
      if (focused) document.getElementById(focused)?.querySelector('summary')?.focus({preventScroll:true});
    }
    document.querySelector('#notice').textContent = '';
  } catch { document.querySelector('#notice').textContent = 'Preview refresh unavailable; showing the last snapshot.'; }
  if (document.querySelector('main').dataset.live === 'yes') setTimeout(refreshBoard, 30000);
}
setTimeout(refreshBoard, 30000);
</script>"""


def render(number, now, sections, watching=False):
    board = number is None
    title = "Issue board" if board else f"#{number}"
    if isinstance(sections, Board):
        cards = board_html(sections)
    else:
        cards = "\n".join(f"<section><h2>{escape(title)}</h2><dl>{''.join(map(display, rows))}</dl></section>"
                          for title, rows in sections)
    refresh = '<meta http-equiv="refresh" content="30">' if watching and not board else ""
    mode = "Watching · checks every minute" if watching else "Snapshot"
    style = Path(__file__).with_suffix(".css").read_text(encoding="utf-8")
    return f'''<!doctype html><html lang="en"><head><meta charset="utf-8">{refresh}
<meta name="viewport" content="width=device-width, initial-scale=1"><title>GitHub status · {title}</title>
<style>{style}</style>
</head><body><main data-checked="{escape(now)}" data-live="{'yes' if watching else 'no'}">
<header><p>{REPO}</p><h1>{title}</h1><p>{mode}<br>Checked {escape(now)}</p></header>
{cards}<footer>Expand a status to copy its GitHub URL.</footer></main><p id="notice" role="status"></p>
{BOARD_REFRESH if board and watching else ""}</body></html>'''


def write_card(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False)
    try:
        with tmp:
            tmp.write(text)
        os.replace(tmp.name, path)  # the preview never reads half of a refresh
    finally:
        Path(tmp.name).unlink(missing_ok=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("number", nargs="?", type=int, help="optional issue/PR number; default: repository issue board")
    parser.add_argument("--output", type=Path, help="HTML file (default: in the FreeHand session)")
    parser.add_argument("--watch", action="store_true", help="refresh every minute, up to 30 snapshots; Ctrl-C to stop")
    args = parser.parse_args(argv)
    if args.number is not None and args.number < 1:
        parser.error("expected a positive issue or PR number")
    path = args.output
    if path is None:
        if not os.environ.get("FREEHAND_SESSION"):
            parser.error("outside FreeHand, supply --output FILE.html")
        path = Path(os.environ["FREEHAND_SESSION"]) / "github-status" / (f"{args.number}.html" if args.number else "board.html")
    if path.suffix.lower() != ".html":
        parser.error("choose an .html output file")
    path = path.absolute()
    count = 30 if args.watch else 1
    last_live = None
    try:
        for i in range(count):
            if i:
                time.sleep(60)
                if path.with_suffix(".stop").exists():
                    break
            now = datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")
            try:
                sections, errors = snapshot(args.number, now)
            except ReadError as error:
                sections, errors = [("GitHub", [Row("Unavailable", str(error))])], [str(error)]
            follow = i + 1 < count and not errors
            write_card(path, render(args.number, now, sections, follow))
            last_live = (now, sections) if follow else None
            if i == 0:
                print(path, flush=True)
            if errors:
                print("\n".join(errors), file=sys.stderr)
                return 1
        if last_live:
            write_card(path, render(args.number, *last_live))
    except KeyboardInterrupt:
        if last_live:
            write_card(path, render(args.number, *last_live))
        return 130
    except OSError as error:
        print(f"Cannot write status card: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
