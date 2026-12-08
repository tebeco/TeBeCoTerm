"""List stable GitHub releases or read their full release notes in (FROM, TO]."""

import argparse
import json
import re
import sys
from urllib.parse import quote

from .github_releases import NUMERIC_TAG, fetch_releases, is_published_stable, repository, resolve_tag, version
from .wt_stable_releases import WT_REPO

# microsoft/terminal also publishes unrelated tools. Keep the original WT product filter.
WT_TAG = re.compile(r"v[0-9]+(?:\.[0-9]+){2,3}")


class ReleaseCatalog:
    def __init__(self, repo, releases):
        self.repo = repo
        self.tags = {}
        self.excluded = set()
        for release in releases:
            tag = release['tag_name']
            if repo.lower() == WT_REPO and not WT_TAG.fullmatch(tag):
                continue
            if not is_published_stable(release):
                self.excluded.add(tag)
                continue
            self.tags[tag] = {'tag': tag, 'channel': 'stable', 'published_at': release['published_at'],
                              'url': f"https://github.com/{repo}/releases/tag/{quote(tag, safe='')}",
                              'body': release.get('body')}
        self.numeric = all(NUMERIC_TAG.fullmatch(tag) for tag in self.tags)
        # If versions compare equal, keep the short spelling before an explicit revision.
        order = version if self.numeric else self.key
        self.rows = [self.tags[tag] for tag in sorted(self.tags, key=lambda tag: (order(tag), tag))]

    def key(self, tag):
        if self.numeric:
            parts = version(tag)
            return parts + (0,) * (4 - len(parts))
        # Non-versioned and mixed catalogs have no common version scale. Keep every
        # published stable tag and order by publication time (tag breaks ties).
        return self.tags[tag]['published_at'], tag

    def resolve(self, selector, *, lower=False):
        if selector in self.tags:
            return selector
        if selector in self.excluded:
            raise ValueError(f"no matching published stable release for {selector!r}")
        if not self.numeric:
            raise ValueError(f"no matching published stable release for {selector!r}; use an exact tag for {self.repo}")
        if lower and re.fullmatch(r"v?[0-9]+\.[0-9]+\.0", selector):
            alternate = selector[1:] if selector.startswith('v') else 'v' + selector
            if alternate in self.tags:
                return alternate
            if alternate in self.excluded:
                raise ValueError(f"no matching published stable release for {selector!r}")
            return 'v' + selector.lstrip('v') if self.repo.lower() == WT_REPO else selector
        return resolve_tag(selector, self.tags)

    def interval(self, start, end):
        start, end = self.resolve(start, lower=True), self.resolve(end)
        lower, upper = self.key(start), self.key(end)
        if lower >= upper:
            raise ValueError(f"FROM ({start}) must precede TO ({end})")
        # Keep all equivalent numeric spellings, but end the inventory on the
        # selected TO tag so the report can verify its inclusive upper bound.
        rows = [r for r in self.rows if r['tag'] != end and lower < self.key(r['tag']) <= upper]
        rows.append(self.tags[end])
        return start, end, rows


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument('repo', type=repository, metavar='ORG/NAME', help='GitHub repository to read')
    parser.add_argument('start', nargs='?', metavar='FROM', help='excluded lower bound')
    parser.add_argument('end', nargs='?', metavar='TO', help='inclusive upper bound')
    parser.add_argument('--list', action='store_true', help='list tags, dates, channels and URLs; omit both bounds to list all')
    args = parser.parse_intermixed_args(argv)
    if args.end is None and (args.start is not None or not args.list):
        parser.error('pass both FROM and TO, or use --list without bounds for the full inventory')
    try:
        catalog = ReleaseCatalog(args.repo, fetch_releases(args.repo))
        if not catalog.rows:
            raise ValueError('no published stable releases')
        if args.start is not None:
            start, end, rows = catalog.interval(args.start, args.end)
            print(f"{args.repo} range (FROM, TO]: ({start}, {end}]", file=sys.stderr)
        else:
            rows = catalog.rows
        if args.list:
            for row in rows:
                print(row['tag'], row['published_at'][:10], row['channel'], row['url'], sep='\t')
        else:
            for row in rows:
                if not isinstance(row['body'], str) or not row['body'].strip():
                    raise ValueError(f"missing release notes for {row['url']}")
            print(json.dumps(rows, indent=2, ensure_ascii=False))
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Cannot read {args.repo} release notes: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
