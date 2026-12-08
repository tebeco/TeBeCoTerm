"""List stable WT releases newer than TeBeCoTerm's upstream pin, or look up a stable release."""

import argparse
import json
import os
import re
import sys
from itertools import count
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen

NOTICES = Path(__file__).resolve().parents[1] / "Notices" / "Upstream.txt"
RELEASES = "https://github.com/microsoft/terminal/releases"
API = "https://api.github.com/repos/microsoft/terminal/releases"
STABLE_TAG = r"v[0-9]+(?:\.[0-9]+){3}"
# Some historical WT releases (notably previews) omit the fourth component.
WT_TAG = re.compile(r"v[0-9]+(?:\.[0-9]+){2,3}")
NONSTABLE = re.compile(r"\b(pre[- ]?release|preview|canary|alpha|beta|release candidate|rc\d*)\b", re.I)


def pinned_tag(text):
    pins = re.findall(rf"^Tag:[ \t]+{re.escape(RELEASES)}/tag/({STABLE_TAG})[ \t]*$", text, re.M)
    if len(pins) != 1:
        raise ValueError("expected one Windows Terminal release Tag: URL in Notices/Upstream.txt")
    return pins[0]


def fetch_releases():
    # Walk all pages, not just /latest: old release branches and previews are interleaved.
    for page in count(1):
        request = Request(f"{API}?per_page=100&page={page}", headers={
            "User-Agent": "TeBeCoTerm-wt-stable-releases", "Accept": "application/vnd.github+json",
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


def version(tag):
    return tuple(map(int, tag[1:].split(".")))


def series_key(selector):
    """Return the one or two numeric components of a series, or None for other input."""
    match = re.fullmatch(r"v?([0-9]+(?:\.[0-9]+)?)(?:\.[*xX])?", selector)
    return tuple(map(int, match[1].split("."))) if match else None


def in_series(tag, series):
    return version(tag)[:len(series)] == series


def resolve_tag(selector, tags):
    """Resolve an exact tag or the highest matching version among the eligible tags."""
    series = series_key(selector)
    if series is not None:
        matches = (tag for tag in tags if in_series(tag, series))
        latest = max(matches, key=version, default=None)
        if latest is not None:
            return latest
    else:
        tag = selector if selector.startswith("v") else "v" + selector
        if not WT_TAG.fullmatch(tag):
            raise ValueError(f"expected a WT tag or MAJOR[.MINOR] with optional .* or .x, got {selector!r}")
        if tag in tags:
            return tag
    raise ValueError(f"no matching published stable WT release for {selector!r}")


def is_published_stable(release):
    return not (release["draft"] or release["prerelease"] or NONSTABLE.search(release.get("name") or ""))


def stable_dates(releases):
    stable = {}
    for release in releases:
        tag = release["tag_name"]
        if not re.fullmatch(STABLE_TAG, tag) or not is_published_stable(release):
            continue
        stable[tag] = release["published_at"][:10]
    return stable


def release_line(tag, date):
    return f"- {tag} ({date})  {RELEASES}/tag/{tag}"


def report(pin, releases):
    cutoff = version(pin)
    stable = stable_dates(releases)
    if pin not in stable:
        raise ValueError(f"pinned release {pin} was not found among published stable WT releases")
    lines = [f"TeBeCoTerm's Windows Terminal baseline: {pin}"]
    newer = sorted((tag for tag in stable if version(tag) > cutoff), key=version, reverse=True)
    if newer:
        lines.append("Newer stable releases (newest version first):")
        lines.extend(release_line(tag, stable[tag]) for tag in newer)
    else:
        lines.append("No newer stable Windows Terminal releases.")
    return "\n".join(lines)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("selector", nargs="?", metavar="VERSION",
                        help="look up an exact stable tag or the latest in a series (e.g. 1, v1.x, 1.1, v1.1.*)")
    args = parser.parse_args(argv)
    try:
        if args.selector is None:
            pin = pinned_tag(NOTICES.read_text(encoding="utf-8"))
            print(report(pin, fetch_releases()))
        else:
            stable = stable_dates(fetch_releases())
            tag = resolve_tag(args.selector, stable)
            print(release_line(tag, stable[tag]))
    except HTTPError as error:
        hint = " If rate-limited, retry later or set GH_TOKEN." if error.code in (403, 429) else ""
        print(f"Cannot list stable WT releases: GitHub HTTP {error.code}.{hint}", file=sys.stderr)
        return 1
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Cannot list stable WT releases: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
