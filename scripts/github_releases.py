"""Read published GitHub releases and resolve numeric version selectors."""

import argparse
import json
import os
import re
from itertools import count
from urllib.request import Request, urlopen

NUMERIC_TAG = re.compile(r"v?[0-9]+(?:\.[0-9]+){0,3}")
NONSTABLE = re.compile(r"(?<![a-z])(?:pre[- ]?release|preview|canary|alpha|beta|release[- ]candidate|rc)\d*(?![a-z0-9])", re.I)


def repository(value):
    """Accept a GitHub owner/name, not a URL, query, or relative path."""
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]*/[A-Za-z0-9_.-]+", value) or value.split('/')[-1] in ('.', '..'):
        raise argparse.ArgumentTypeError("expected a GitHub ORG/NAME such as microsoft/terminal")
    return value


def fetch_releases(repo):
    # Walk all pages, not just /latest: old release branches and previews are interleaved.
    api = f"https://api.github.com/repos/{repository(repo)}/releases"
    for page in count(1):
        request = Request(f"{api}?per_page=100&page={page}", headers={
            "User-Agent": "TeBeCoTerm-release-plan", "Accept": "application/vnd.github+json",
        })
        token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
        if token:
            request.add_unredirected_header("Authorization", f"Bearer {token}")
        with urlopen(request, timeout=20) as response:
            releases = json.load(response)
            if not isinstance(releases, list):
                raise ValueError("unexpected GitHub response: expected a list of releases")
            yield from releases
            if 'rel="next"' not in response.headers.get("Link", ""):
                return


def is_published_stable(release):
    return not (release["draft"] or release["prerelease"] or NONSTABLE.search(release.get("name") or "")
                or NONSTABLE.search(release["tag_name"]))


def version(tag):
    return tuple(map(int, tag.removeprefix('v').split('.')))


def series_key(selector):
    match = re.fullmatch(r"v?([0-9]+(?:\.[0-9]+)?)(?:\.[*xX])?", selector)
    return tuple(map(int, match[1].split("."))) if match else None


def in_series(tag, series):
    return version(tag)[:len(series)] == series


def resolve_tag(selector, tags):
    """Keep the upstream spelling of an exact numeric tag or the latest in a series."""
    if selector in tags:
        return selector
    series = series_key(selector)
    if series is not None:
        matches = (tag for tag in tags if in_series(tag, series))
        latest = max(matches, key=lambda tag: (version(tag), tag), default=None)
        if latest is not None:
            return latest
    elif NUMERIC_TAG.fullmatch(selector):
        alternate = selector[1:] if selector.startswith('v') else 'v' + selector
        if alternate in tags:
            return alternate
    raise ValueError(f"no matching published stable release for {selector!r}")
