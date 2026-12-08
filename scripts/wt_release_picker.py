"""Pick stable FROM and TO releases in a terminal and print the release-planning skill invocation."""

import argparse
import curses
import sys

from .wt_release_notes import release_catalog, version_key
from .wt_stable_releases import fetch_releases, in_series, series_key


def matching(rows, query):
    series = series_key(query)
    if series is not None:
        return [row for row in rows if in_series(row["tag"], series)]
    needle = query.casefold()
    return [row for row in rows if needle in row["tag"].casefold()]


def version_line(row):
    return f"{row['tag']:<18}  {row['channel']:<10}  {row['published_at'][:10]}"


def choose(screen, title, rows):
    query, index = "", 0
    while True:
        matches = matching(rows, query)
        height, width = screen.getmaxyx()
        screen.erase()

        def line(y, text, style=0):
            if y < height and width > 1:
                screen.addnstr(y, 0, text, width - 1, style)

        line(0, title, curses.A_BOLD)
        line(1, "Up/Down: move   Enter: select   Type/Backspace: filter   Esc: cancel")
        line(2, f"Search ({len(matches)}): {query}")
        room = max(0, height - 3)
        first = max(0, index - room + 1)
        for i, row in enumerate(matches[first:first + room], first):
            line(3 + i - first, ("> " if i == index else "  ") + version_line(row),
                 curses.A_REVERSE if i == index else 0)
        if not room:
            line(0, "Resize terminal to see versions (Esc: cancel).")
        elif not matches:
            line(3, "No matching versions. Backspace to broaden the search.")
        screen.refresh()
        key = screen.getch()
        if key in (27, 3):  # Esc or Ctrl-C
            return None
        if key in (10, 13, curses.KEY_ENTER) and matches and room:
            return matches[index]["tag"]
        if key == curses.KEY_UP and index > 0:
            index -= 1
        elif key == curses.KEY_DOWN and index + 1 < len(matches):
            index += 1
        elif key in (8, 127, curses.KEY_BACKSPACE):
            query, index = query[:-1], 0
        elif 32 <= key <= 126:
            query, index = query + chr(key), 0
        # KEY_RESIZE redraws using the new dimensions on the next iteration.


def pick_range(screen, rows):
    # The catalog is newest first here. Don't offer a FROM with no possible TO.
    if not rows or version_key(rows[0]["tag"]) == version_key(rows[-1]["tag"]):
        raise ValueError("need two distinct published stable WT versions to plan a range")
    newest = version_key(rows[0]["tag"])
    starts = [r for r in rows if version_key(r["tag"]) < newest]
    start = choose(screen, "1/2  FROM - already accounted for (excluded)", starts)
    if start is None:
        return None
    lower = version_key(start)
    ends = [r for r in rows if version_key(r["tag"]) > lower]
    end = choose(screen, f"2/2  TO - include changes after {start} through:", ends)
    return (start, end) if end else None


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--list", nargs="?", const="", metavar="TEXT",
                        help="list a major or major.minor series (e.g. v1.x or 1.1.*), or search for literal text")
    args = parser.parse_args(argv)
    if args.list is None:
        if not (sys.stdin.isatty() and sys.stdout.isatty()):
            print("Open 'make wt-release-plan' in your terminal, list versions with "
                  "'python3 -B -m scripts.wt_release_picker --list [TEXT]', or pass FROM TO "
                  "directly to the wt-release-plan skill.", file=sys.stderr)
            return 2
        print("Fetching stable Windows Terminal versions...", file=sys.stderr, flush=True)
    try:
        rows = release_catalog(fetch_releases())[::-1]
        if args.list is not None:
            found = matching(rows, args.list)
            print("\n".join(map(version_line, found)) or "No matching published stable WT versions.")
            return 0
        pair = curses.wrapper(pick_range, rows)
    except KeyboardInterrupt:
        return 130
    except (curses.error, OSError, ValueError, TypeError, KeyError) as error:
        print(f"Cannot select WT versions: {error}", file=sys.stderr)
        return 1
    if pair is None:
        print("Selection cancelled.", file=sys.stderr)
        return 130
    start, end = pair
    print(f"Codex:       $wt-release-plan {start} {end}\nClaude Code: /wt-release-plan {start} {end}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
