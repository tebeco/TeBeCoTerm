#!/bin/bash
# Check the bundle a user gets, not just the executable SwiftPM built.
set -euo pipefail
cd "$(dirname "$0")/.."
app=dist/TeBeCoTerm.app/Contents
test -x "$app/MacOS/TeBeCoTerm"
plutil -lint "$app/Info.plist"
codesign --verify --strict --verbose=2 "${app%/Contents}"
cmp App/AppIcon.icns "$app/Resources/AppIcon.icns"
cmp Sources/TeBeCoTerm/Resources/schemes.json "$app/Resources/schemes.json"
for notice in LICENSE Notices/*.txt; do
    cmp "$notice" "$app/Resources/Notices/${notice##*/}"
done
