#!/bin/bash
# Build a relocatable app for the current Mac. Set CONFIGURATION=debug for faster iteration.
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ -z "${DEVELOPER_DIR:-}" && -d /Applications/Xcode.app/Contents/Developer ]]; then
    export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer
fi
config=${CONFIGURATION:-release}
xcrun swift build -c "$config" --product TeBeCoTerm --disable-automatic-resolution
bin=$(xcrun swift build -c "$config" --show-bin-path)
# Stage a fresh bundle: notices can be read-only and old resources must not leak into releases.
mkdir -p dist
stage=$(mktemp -d dist/.build-app.XXXXXX)
trap 'rm -rf "$stage"' EXIT
app="$stage/TeBeCoTerm.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources/Notices"
cp "$bin/TeBeCoTerm" "$app/Contents/MacOS/"
cp App/Info.plist "$app/Contents/"
cp App/AppIcon.icns Sources/TeBeCoTerm/Resources/schemes.json "$app/Contents/Resources/"
cp LICENSE Notices/*.txt "$app/Contents/Resources/Notices/"
codesign --force --sign - "$app"
rm -rf dist/TeBeCoTerm.app
mv "$app" dist/TeBeCoTerm.app
printf 'Built %s/dist/TeBeCoTerm.app\n' "$PWD"
