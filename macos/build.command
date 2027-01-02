#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
if ! xcrun --find clang >/dev/null 2>&1; then
    echo "请先安装 Xcode Command Line Tools（xcode-select --install）。" >&2
    exit 1
fi
build="$(mktemp -d "$PWD/build.XXXXXXXX")"
app="$build/SZU Reconnect.app"
out="$app/Contents"
mkdir -p "$out/MacOS" "$out/Resources" "$out/Helpers"
cp Info.plist "$out/Info.plist"
cp assets/AppIcon.icns assets/campus-night.png "$out/Resources/"
plutil -lint "$out/Info.plist"
common=(-O2 -Wall -Wextra -Wno-deprecated-declarations -mmacosx-version-min=13.0)
universal=(-arch arm64 -arch x86_64)
xcrun clang "${common[@]}" -UNDEBUG src/srun.c tests/protocol.c -o "$build/tests"
"$build/tests"
xcrun clang "${common[@]}" -fobjc-arc -UNDEBUG tests/state.m -framework Foundation -o "$build/state-tests"
"$build/state-tests"
xcrun clang "${common[@]}" -fobjc-arc -UNDEBUG tests/scenarios.m src/srun.c -framework Foundation -o "$build/scenarios"
"$build/scenarios"
xcrun clang "${common[@]}" "${universal[@]}" -fobjc-arc src/main.m src/network.m src/authorize.m \
    -framework Cocoa -framework CoreWLAN -framework CoreLocation -framework SystemConfiguration -o "$out/MacOS/SZUReconnect"
xcrun clang "${common[@]}" "${universal[@]}" -fobjc-arc -DDAEMON=1 \
    src/daemon.m src/service.m src/network.m src/srun.c \
    -framework Foundation -framework Security -framework CoreFoundation -framework CoreWLAN -framework SystemConfiguration -o "$out/Helpers/SZUReconnectService"
codesign --force --sign - --timestamp=none --identifier io.szunet.reconnect.service "$out/Helpers/SZUReconnectService"
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict --deep --verbose=2 "$app"
for file in "$out/MacOS/SZUReconnect" "$out/Helpers/SZUReconnectService"; do
    lipo "$file" -verify_arch x86_64 arm64
    "$file" --self-test
done
version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$out/Info.plist")"
ditto -c -k --keepParent "$app" "$build/SZU-Reconnect-macOS-$version-local.zip"
echo "构建完成，程序位于 $app"
