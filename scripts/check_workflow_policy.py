"""Check a candidate commit as Git data. Run this copy from trusted main, not the PR."""
import argparse
import hashlib
import re
import subprocess
import sys


# SHA-256 of raw file bytes, independent of the repository's Git object format.
# See docs/workflow-policy.md before changing the reviewed inventory.
REVIEWED = {
    b'ci.yml': 'b4de62a840b030fd7c207c1750fd11be3c0e013d726fc849580094ae900b23d3',
    b'release.yml': '634d0ce5528cd3306d2aa3c0a991ad659ca900c45daaa34a6bef0e31f90e4e83',
}


def check(commit):
    if not re.fullmatch(r'(?:[0-9a-f]{40}|[0-9a-f]{64})', commit):
        raise ValueError('supply the full candidate commit ID')
    git = ['git', '--no-replace-objects']
    entries = subprocess.check_output(git + ['ls-tree', '-lz', f'{commit}^{{commit}}:.github/workflows'])
    seen = set()
    errors = []
    for entry in entries.split(b'\0'):
        if not entry:
            continue
        metadata, name = entry.split(b'\t', 1)
        mode, kind, oid, size = metadata.split()
        seen.add(name)
        if name not in REVIEWED or mode != b'100644' or kind != b'blob':
            errors.append(f'unreviewed workflow entry: {name!r}')
            continue
        # No filters, checkout, includes, or YAML evaluation. Bound the raw read too.
        if int(size) <= 1024 * 1024:
            data = subprocess.check_output(git + ['cat-file', 'blob', oid])
            if hashlib.sha256(data).hexdigest() == REVIEWED[name]:
                continue
        errors.append(f'unreviewed workflow contents: {name!r}')
    errors.extend(f'missing reviewed workflow: {name!r}' for name in sorted(REVIEWED.keys() - seen))
    return errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('commit')
    commit = parser.parse_args().commit
    try:
        errors = check(commit)
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        errors = [str(error)]
    if errors:
        print('HOLD: ' + '\n'.join(errors), file=sys.stderr)
        return 1
    print(f'{commit}: only reviewed Actions handlers present')
    return 0


if __name__ == '__main__':
    sys.exit(main())
