"""List stable WT releases newer than TeBeCoTerm's upstream pin, or look up a stable release."""

import argparse
import re
import sys
from pathlib import Path
from urllib.error import HTTPError

if __package__:
    from .github_releases import fetch_releases, is_published_stable, resolve_tag, version
else:  # Keep the standalone WT baseline script usable, too.
    from github_releases import fetch_releases, is_published_stable, resolve_tag, version

WT_REPO = "microsoft/terminal"
NOTICES = Path(__file__).resolve().parents[1] / "Notices" / "Upstream.txt"
RELEASES = f"https://github.com/{WT_REPO}/releases"
STABLE_TAG = r"v[0-9]+(?:\.[0-9]+){3}"


def pinned_tag(text):
    pins = re.findall(rf"^Tag:[ \t]+{re.escape(RELEASES)}/tag/({STABLE_TAG})[ \t]*$", text, re.M)
    if len(pins) != 1:
        raise ValueError("expected one Windows Terminal release Tag: URL in Notices/Upstream.txt")
    return pins[0]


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
            print(report(pin, fetch_releases(WT_REPO)))
        else:
            stable = stable_dates(fetch_releases(WT_REPO))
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
