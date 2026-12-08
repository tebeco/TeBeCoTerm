"""Render both release report views from a reviewed ledger. Offline; never files issues."""

import argparse
import csv
import json
import re
import sys
from collections import defaultdict
from html import escape
from pathlib import Path
from urllib.parse import urlsplit


KINDS = {'detail': 'Feature details', 'fix': 'Upstream bug fixes', 'breaking': 'Breaking changes',
         'behavior': 'Other behavior and defaults', 'qualification': 'Known issues and qualifications'}
NONE = 'None reported in these notes.'
CAVEAT = ('FROM is excluded and can be an unpublished numeric boundary. Fixes are upstream reports, '
          'not confirmed downstream defects. An empty category means '
          'none reported in these notes. Backports count once per outcome in the feature view.')


def text(value):
    if not isinstance(value, str) or not value.strip() or len(value.splitlines()) != 1 or '\t' in value:
        raise ValueError(f'expected nonempty single-line text, got {value!r}')
    return value.strip()


def url(value):
    parts = urlsplit(text(value))
    if parts.scheme != 'https' or not parts.netloc or re.search(r'[\s<>"\\]', value):
        raise ValueError(f'expected a full HTTPS source URL: {value!r}')
    return value


def source_list(entry, key):
    values = entry.get(key, [])
    if not isinstance(values, list):
        raise ValueError(f'{key} must be a list of URLs')
    return [url(value) for value in values]


def build_views(notes, ledger):
    # The notes helper owns stable filtering and catalog ordering. Require explicit review
    # of each of its rows: an omitted release must never turn into a reassuring empty row.
    tags = [r['tag'] for r in notes]
    reviewed = ledger['releases']
    if not isinstance(reviewed, dict):
        raise ValueError('releases must map reviewed stable tags to lists of findings')
    expected, actual = set(tags), set(reviewed)
    if not tags or len(expected) != len(tags) or expected != actual:
        raise ValueError(f'review must match the full stable inventory; missing={sorted(expected - actual)}, '
                         f'extra={sorted(actual - expected)}')
    if re.fullmatch(r'v?[0-9]+(?:\.[0-9]+)?\.[xX*]', text(ledger['from'])):
        raise ValueError('review.from must be a resolved tag or numeric boundary, not a series')
    if tags[-1] != ledger['to']:
        raise ValueError('review.to must be the resolved final tag of the notes inventory')
    definitions = ledger['features']
    feature_names = sorted(definitions, key=str.casefold)
    if len({s.casefold() for s in feature_names}) != len(feature_names):
        raise ValueError('canonical feature names must be distinct, ignoring case')
    # For each category, group an outcome's version-specific citations in inventory order.
    features = {name: defaultdict(dict) for name in feature_names}
    releases, events = {}, []
    for r in notes:
        tag, date, stable_url = r['tag'], r['published_at'][:10], url(r['url'])
        if not stable_url.startswith(f"https://github.com/{ledger['repository']}/releases/tag/"):
            raise ValueError('release notes must come from the reviewed repository')
        if r['channel'] != 'stable' or not (r.get('body') or '').strip():
            raise ValueError(f'{tag}: expected full published stable notes')
        cells = defaultdict(dict)
        releases[tag] = ([tag, date, 'stable', stable_url], cells)
        if not isinstance(reviewed[tag], list):
            raise ValueError(f'{tag}: expected a list of reviewed findings (possibly empty)')
        for entry in reviewed[tag]:
            name, kind, summary = entry['feature'], entry['kind'], text(entry['text'])
            if name not in features or kind not in KINDS:
                raise ValueError(f'{tag}: unknown feature or category: {name!r}, {kind!r}')
            supporting, changes = source_list(entry, 'supporting'), source_list(entry, 'changes')
            refs = [(tag, stable_url)]
            refs.extend(('supporting notes', u) for u in supporting)
            refs.extend(('upstream change', u) for u in changes)
            outcome = (name, summary)
            if outcome in cells[kind]:
                raise ValueError(f'{tag}: duplicate {kind} for {name}; combine its sources')
            cells[kind][outcome] = refs
            features[name][kind].setdefault(('', summary), []).extend(refs)
            events.append([name, KINDS[kind], summary, tag, date, 'stable', stable_url, ' '.join(supporting), ' '.join(changes)])
    if any(not cells for cells in features.values()):
        raise ValueError('feature index contains names with no versioned findings')
    pivot = {name: ([text(name), text(definitions[name])], cells) for name, cells in features.items()}
    return releases, pivot, events


def tsv(path, headers, rows):
    # The spreadsheet exports contain human-authored and upstream text, not formulas.
    def cell(v):
        return "'" + v if isinstance(v, str) and v.startswith(('=', '+', '-', '@')) else v
    with path.open('w', encoding='utf-8', newline='') as f:
        writer = csv.writer(f, delimiter='\t', lineterminator='\n')
        writer.writerow(headers)
        writer.writerows(map(cell, row) for row in rows)


def md(value):
    return re.sub(r'([\\`*_\[\]#|~])', r'\\\1', escape(value, quote=False))


def content(outcome, refs, quote, link):
    name, summary = outcome
    body = quote(f'{name}: {summary}' if name else summary)
    return body + ' — ' + ' · '.join(link(label, u) for label, u in refs)


def write_view(out, view, rows, caption, has_local, repo):
    by_tag = view == 'releases'
    title = f"{repo} by {'stable release' if by_tag else 'feature'}"
    other = 'features' if by_tag else 'releases'
    headers = ['tag', 'published', 'channel', 'stable_release_notes'] if by_tag else ['feature_name', 'what_it_does']

    labels = dict(KINDS, detail='Features added or extended') if by_tag else KINDS

    def tabular():
        for meta, cells in rows.values():
            result = list(meta)
            for kind in labels:
                entries = (content(k, refs, str, lambda label, u: f'{label}: {u}')
                           for k, refs in cells.get(kind, {}).items())
                result.append(' • '.join(entries) or NONE)
            yield result

    tsv(out / f'{view}.tsv', headers + list(labels.values()), tabular())

    for ext in ('html', 'md'):
        html = ext == 'html'
        quote = escape if html else md

        def link(label, u):
            return f'<a href="{escape(u, quote=True)}">{quote(label)}</a>' if html else f'[{quote(label)}](<{u}>)'

        links = [(f'By {other}', f'{other}.{ext}'), ('This table (TSV)', f'{view}.tsv'),
                 ('Feature names', 'feature-names.tsv'), ('Versioned events', 'events.tsv')]
        if has_local:
            links.append(('TeBeCoTerm comparison', 'local-comparison.md'))
        nav = ' · '.join(link(label, u) for label, u in links)
        index = ' · '.join(link(name, f'#entry-{i}') for i, name in enumerate(rows, 1))
        if html:
            parts = ['<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">',
                     f'<title>{quote(title)}</title><style>body{{font:1rem/1.5 system-ui;max-width:76rem;margin:auto;padding:1rem}} h2{{border-top:1px solid;padding-top:1rem}}</style>',
                     f'<h1>{quote(title)}</h1>', f'<p>{quote(caption)}</p><p>{CAVEAT}</p><nav>{nav}</nav><p>{index}</p>']
        else:
            parts = [f'# {quote(title)}', quote(caption), CAVEAT, nav, index]
        for i, (name, (meta, cells)) in enumerate(rows.items(), 1):
            heading = link(name, meta[3]) if by_tag else quote(name)
            sub = f'{meta[1]} · {meta[2]}' if by_tag else meta[1]
            parts += ([f'<h2 id="entry-{i}">{heading}</h2>', f'<p>{quote(sub)}</p>'] if html
                      else [f'<a id="entry-{i}"></a>', f'## {heading}', quote(sub)])
            for kind, label in labels.items():
                parts.append(f'<h3>{label}</h3>' if html else f'### {label}')
                items = [content(k, refs, quote, link) for k, refs in cells.get(kind, {}).items()]
                if not items:
                    parts.append(f'<p>{NONE}</p>' if html else NONE)
                elif html:
                    parts.append('<ul>' + ''.join(f'<li>{item}</li>' for item in items) + '</ul>')
                else:
                    parts.append('\n'.join('- ' + item for item in items))
        (out / f'{view}.{ext}').write_text('\n\n'.join(parts) + '\n', encoding='utf-8')


def render(notes, review, out):
    releases, pivot, events = build_views(notes, review)
    caption = f"{len(releases)} stable releases in ({text(review['from'])}, {review['to']}]; {len(pivot)} named features."
    out.mkdir(parents=True, exist_ok=True)
    for view, rows in [('releases', releases), ('features', pivot)]:
        write_view(out, view, rows, caption, (out / 'local-comparison.md').is_file(), review['repository'])
    tsv(out / 'feature-names.tsv', ['feature_name', 'what_it_does', *KINDS.values()],
        ([*meta, *(len(cells.get(kind, {})) for kind in KINDS)] for meta, cells in pivot.values()))
    tsv(out / 'events.tsv', ['feature_name', 'category', 'description', 'stable_tag', 'published', 'channel',
                             'stable_release_notes', 'supporting_release_notes', 'upstream_changes'], events)
    print(caption, f'Reports: {out / "releases.html"} and {out / "features.html"}', sep='\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ('notes', 'review', 'out'):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    try:
        render(json.loads(args.notes.read_text(encoding='utf-8')), json.loads(args.review.read_text(encoding='utf-8')), args.out)
    except (OSError, ValueError, KeyError, TypeError) as error:
        parser.exit(1, f'Cannot render release report: {error}\n')


if __name__ == '__main__':
    main()
