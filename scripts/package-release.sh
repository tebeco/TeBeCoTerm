#!/bin/bash
# Prepare a Developer ID distribution. Never fall back to publishing the ad-hoc app.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${DEVELOPER_ID_P12_BASE64:?Missing release environment secret DEVELOPER_ID_P12_BASE64}"
: "${DEVELOPER_ID_P12_PASSWORD:?Missing release environment secret DEVELOPER_ID_P12_PASSWORD}"
: "${ASC_KEY_P8_BASE64:?Missing release environment secret ASC_KEY_P8_BASE64}"
: "${ASC_KEY_ID:?Missing release environment secret ASC_KEY_ID}"
: "${ASC_ISSUER_ID:?Missing release environment secret ASC_ISSUER_ID}"
: "${GITHUB_REF_NAME:?Missing version tag}"
app=dist/TeBeCoTerm.app
[[ "$(lipo -archs "$app/Contents/MacOS/TeBeCoTerm")" == arm64 ]] || { echo 'Expected an arm64 app' >&2; exit 1; }

umask 077
work=$(mktemp -d "${RUNNER_TEMP:?}/tebecoterm-release.XXXXXX")
keychain="$work/signing.keychain-db"
trap 'security delete-keychain "$keychain" >/dev/null 2>&1 || :; rm -rf "$work"' EXIT
printf '%s' "$DEVELOPER_ID_P12_BASE64" | base64 -D > "$work/certificate.p12"
printf '%s' "$ASC_KEY_P8_BASE64" | base64 -D > "$work/AuthKey.p8"
password=$(openssl rand -hex 32)
security create-keychain -p "$password" "$keychain"
security set-keychain-settings -lut 3600 "$keychain"
security unlock-keychain -p "$password" "$keychain"
security import "$work/certificate.p12" -k "$keychain" -P "$DEVELOPER_ID_P12_PASSWORD" -T /usr/bin/codesign
security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$password" "$keychain" >/dev/null
identity=$(security find-identity -v -p codesigning "$keychain" | awk '/"Developer ID Application:/ {print $2}')
[[ "$identity" =~ ^[[:xdigit:]]{40}$ ]] || { echo 'Expected one valid Developer ID Application identity in the p12' >&2; exit 1; }
codesign --force --keychain "$keychain" --sign "$identity" --options runtime --timestamp "$app"
codesign --verify --strict --verbose=2 "$app"

ditto -c -k --sequesterRsrc --keepParent "$app" "$work/submission.zip"
xcrun notarytool submit "$work/submission.zip" --key "$work/AuthKey.p8" --key-id "$ASC_KEY_ID" \
    --issuer "$ASC_ISSUER_ID" --wait --timeout 30m --output-format json > "$work/notary.json"
plutil -p "$work/notary.json"
[[ "$(plutil -extract status raw -o - "$work/notary.json")" == Accepted ]]
xcrun stapler staple "$app"
xcrun stapler validate "$app"
spctl --assess --type execute --verbose=2 "$app"

cd dist
zip="TeBeCoTerm-${GITHUB_REF_NAME}-macOS-arm64.zip"
ditto -c -k --sequesterRsrc --keepParent TeBeCoTerm.app "$zip"
shasum -a 256 "$zip" > "$zip.sha256"
