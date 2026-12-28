#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
# Share the exact build directory with the app build, including its self-tests.
source ./build.command
app="$build/SZU Reconnect.app"
version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")"
image="$build/SZU-Reconnect-macOS-$version.dmg"
stage="$build/image"
mount="$build/mounted"
mkdir "$stage" "$mount"
ditto "$app" "$stage/SZU Reconnect.app"
ln -s /Applications "$stage/Applications"
hdiutil create -volname "SZU Reconnect" -srcfolder "$stage" -fs HFS+ -format UDZO "$image"
hdiutil verify "$image"
hdiutil attach -readonly -nobrowse -mountpoint "$mount" "$image"
trap 'hdiutil detach "$mount"' EXIT
test "$(readlink "$mount/Applications")" = /Applications
mounted="$mount/SZU Reconnect.app"
codesign --verify --strict --deep --verbose=2 "$mounted"
for binary in MacOS/SZUReconnect Helpers/SZUReconnectService; do
    file="$mounted/Contents/$binary"
    lipo -verify_arch x86_64 arm64 "$file"
    cmp "$file" "$app/Contents/$binary"
    "$file" --self-test
done
shasum -a 256 "$image"
echo "DMG 已验证：$image"
