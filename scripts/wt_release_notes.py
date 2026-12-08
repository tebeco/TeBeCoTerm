"""Read the full published Windows Terminal release notes in (FROM, TO], in version order."""

import argparse
import json
import re
import sys

from .wt_stable_releases import NONSTABLE, RELEASES, fetch_releases, version

# WT tags usually have four components; some older previews have three (v1.17.1023).
WT_TAG = re.compile(r"v[0-9]+(?:\.[0-9]+){2,3}")


def as_tag(value):
    tag = value if value.startswith("v") else "v" + value
    if not WT_TAG.fullmatch(tag):
        raise ValueError(f"expected a Windows Terminal release version, got {value!r}")
    return tag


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
    return [rows[tag] for tag in sorted(rows, key=version_key)]


def notes_between(start, end, releases):
    start, end = as_tag(start), as_tag(end)
    lower, upper = version_key(start), version_key(end)
    if lower >= upper:
        raise ValueError("FROM must be an older version than TO")

    rows = release_catalog(releases)
    published = {row["tag"] for row in rows}
    for tag in (start, end):
        if tag not in published:
            raise ValueError(f"{tag} was not found among published Windows Terminal releases")
    notes = [row for row in rows if lower < version_key(row["tag"]) <= upper]
    for row in notes:
        if not isinstance(row["body"], str) or not row["body"].strip():
            raise ValueError(f"missing release notes for {row['url']}")
    return notes


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("start", metavar="FROM")
    parser.add_argument("end", metavar="TO")
    args = parser.parse_args(argv)
    try:
        notes = notes_between(args.start, args.end, fetch_releases())
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Cannot read WT release notes: {error}", file=sys.stderr)
        return 1
    print(json.dumps(notes, indent=2, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
