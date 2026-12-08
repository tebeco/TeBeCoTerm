"""Read the full published Windows Terminal release notes in (FROM, TO], in version order."""

import argparse
import json
import re
import sys

from .wt_stable_releases import NONSTABLE, RELEASES, WT_TAG, fetch_releases, resolve_tag, version


def version_key(tag):
    return (version(tag) + (0,))[:4]  # A missing revision compares as zero.


def release_catalog(releases):
    """One row per published WT tag, oldest version first, shared with the picker."""
    rows = {}
    for release in releases:
        tag = release["tag_name"]
        if release["draft"] or not WT_TAG.fullmatch(tag):
            continue
        preview = release["prerelease"] or NONSTABLE.search(release.get("name") or "")
        rows[tag] = {"tag": tag, "channel": "prerelease" if preview else "stable",
                     "url": f"{RELEASES}/tag/{tag}", "published_at": release["published_at"],
                     "body": release.get("body")}
    # Match resolve_tag's tie-break: the explicit .0 sorts after a missing revision.
    return [rows[tag] for tag in sorted(rows, key=version)]


def resolved_range(start, end, releases):
    """Return canonical endpoints and the notes in (start, end] from one catalog."""
    rows = release_catalog(releases)
    published = {row["tag"] for row in rows}
    # MAJOR.MINOR.0 can be a numeric lower bound rather than a published build.
    # Don't round it up to the first tag: FROM is excluded and we'd lose that release.
    if re.fullmatch(r"v?[0-9]+\.[0-9]+\.0", start):
        start = start if start.startswith("v") else "v" + start
    else:
        start = resolve_tag(start, published)
    end = resolve_tag(end, published)
    lower, upper = version_key(start), version_key(end)
    if lower >= upper:
        raise ValueError(f"FROM ({start}) must be an older version than TO ({end})")

    notes = [row for row in rows if lower < version_key(row["tag"]) <= upper]
    return start, end, notes


def resolved_notes(start, end, releases):
    start, end, notes = resolved_range(start, end, releases)
    for row in notes:
        if not isinstance(row["body"], str) or not row["body"].strip():
            raise ValueError(f"missing release notes for {row['url']}")
    return start, end, notes


def notes_between(start, end, releases):
    return resolved_notes(start, end, releases)[2]


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--list", action="store_true", help="list tags, dates, channels and URLs instead of notes")
    parser.add_argument("start", metavar="FROM", help="excluded tag, release series or MAJOR.MINOR.0 numeric floor")
    parser.add_argument("end", metavar="TO", help="inclusive tag or series (e.g. v1, 1.*, or 1.1.x)")
    args = parser.parse_args(argv)
    try:
        resolve = resolved_range if args.list else resolved_notes
        start, end, notes = resolve(args.start, args.end, fetch_releases())
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Cannot read WT release notes: {error}", file=sys.stderr)
        return 1
    print(f"WT range (FROM, TO]: ({start}, {end}]", file=sys.stderr)
    if args.list:
        for row in notes:
            print(row["tag"], row["published_at"][:10], row["channel"], row["url"], sep="\t")
    else:
        print(json.dumps(notes, indent=2, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
